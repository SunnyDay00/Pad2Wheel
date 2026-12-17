using System.Windows;
using System.Windows.Controls;
using G7Pro.Extensions;
using Link = G7Pro.Extensions.Binding;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private (Port Port,string Label)[] liveHid = [];
    private bool scanned, scanFailed, manualScan, blePaused;
    private Task<string> deviceQuery = Task.FromResult<string>(null);
    private Button scanAction;
    private string scanMessage;
    private long messageUntil, nextRecovery;

    private void AddScanAction(int x, int width)
    {
        scanAction = PitAction(canvas, "扫描设备", () => _ = ScanInputs(true, true), x, 34, width, 41);
        Identify(scanAction, "scan-devices");
    }

    private string ScanCaption(string fallback) => manualScan ? "正在扫描设备…" :
        scanFailed ? "扫描失败，请重新扫描" : Environment.TickCount64 < messageUntil ? scanMessage : fallback;

    private bool PortOnline(string id) => livePorts.Any(p => p.Identity?.Id == id);

    private (string Label, string Tone) DeviceSummary(Telemetry view)
    {
        if (verifying) return ("未启动","");
        if (scanFailed) return ("扫描失败","warn");
        if (!scanned) return ("扫描中","");
        bool assigned = false, missing = false, waiting = false;
        foreach (var role in driveRoles)
        {
            if (Map[role] == Source.None) continue;
            assigned = true;
            var state = RoleConnection(Map, role, view);
            missing |= state.Label == "离线";
            waiting |= state.Tone != "good";
        }
        if (!assigned) return ("未分配","");
        if (missing) return ("有设备离线","warn");
        return waiting ? ("等待就绪","warn") : ("设备在线","good");
    }

    private (string Label, string Tone) RoleConnection(DeviceMap map, Role role, Telemetry view)
    {
        bool paired = phoneHost?.Connected == true;
        var state = RoutingDraft.State(map, role, view, showSample && view.MotionReady || paired, phoneHost?.HasPaired == true);
        if (verifying || map[role] == Source.None) return state;
        if (map[role] == Source.Phone) return paired ? ("在线", "good") : ("离线", "warn");
        if (role == Role.Steering && MatrixHub.Steering(map))
        {
            if (matrix.State.Ready) return ("在线", "good");
            if (matrix.Attached) return ("等待数据", "warn");
            if (matrix.Usb.Busy) return ("连接中", "");
            if (matrix.Found) return ("待连接", "warn");
            return !scanned || matrix.Ble.SearchStatus == "正在检测蓝牙" ? ("扫描中", "") : ("离线", "warn");
        }
        if (scanFailed) return ("扫描失败", "warn");
        if (!scanned) return ("扫描中", "");
        var sources = GamepadDevice.OnlineSources(map, livePads, g7Receiver, paired);
        bool present = map[role] == Source.External ?
            map.Hardware.Routes.Where(r => r.Role == role)
                .All(r => r.Device == Link.XInput ? sources.HasFlag(Source.Pad) : PortOnline(r.Device)) :
            sources.HasFlag(map[role]);
        if (!present) return ("离线", "warn");
        if (map[role] == Source.Pad && map.SelectedPad == null && livePads.Length > 1) return ("需选择手柄", "warn");
        if (view.Running && !view.Fresh && ReferenceEquals(map, Map) && state.Tone == "warn") return state;
        return ("在线", "good");
    }

    // All entry points share the same inventory. A manual scan also retries
    // a saved transport, but never registers, remaps, or starts an output.
    private async Task ScanInputs(bool detailed, bool manual)
    {
        if (manualScan) { await deviceQuery; return; }
        if (manual) manualScan = true;
        try
        {
            if (!deviceQuery.IsCompleted) await deviceQuery;
            if (closing) return;
            deviceQuery = QueryInputs(detailed, manual);
            var problem = await deviceQuery;
            if (problem != null)
            {
                scanMessage = "设备连接失败  ·  " + problem;
                messageUntil = Environment.TickCount64 + 6500;
                return;
            }
            if (manual)
            {
                var map = page == "devices" ? Work : Map;
                var items = new List<string>();
                if (MatrixHub.Registered(map) || matrix.Found || matrix.Attached)
                    items.Add("开发板 " + (matrix.State.Ready ? "在线" : matrix.InputStatus));
                if (map.UsesPad || livePads.Length > 0)
                    items.Add("手柄 " + (GamepadDevice.OnlineSources(map, livePads, g7Receiver, false).HasFlag(Source.Pad)
                        ? "在线" : livePads.Length > 0 ? "槽位变化，请选用" : "离线"));
                if (map.UsesPhone) items.Add(phoneHost?.Connected == true ? "手机在线" : "手机离线");
                if (livePorts.Any(p => !IsMatrixPort(p))) items.Add("外设在线");
                scanMessage = items.Count == 0 ? "扫描完成，未发现在线设备" : "扫描完成  ·  " + string.Join("  /  ",items);
                messageUntil = Environment.TickCount64 + 6500;
            }
        }
        finally { if (manual) manualScan = false; }
    }

    private async Task<string> QueryInputs(bool detailed, bool manual)
    {
        try
        {
            matrix.RefreshPorts();
            var inventory = RefreshControllers(detailed);
            try
            {
                await RestoreMatrix(manual);
                if (!matrix.Attached && !matrix.Usb.Busy && matrix.UsbCandidates.Length == 0 &&
                    (manual || Environment.TickCount64 >= nextBoardScan && (page=="devices" || MatrixHub.Steering(Map))))
                {
                    nextBoardScan = Environment.TickCount64 + 15000;
                    await matrix.Ble.Scan();
                    var address = matrix.Ble.Seen;
                    if (!closing && !verifying && (!boardDialog || manual) && !matrix.Attached && !matrix.Usb.Busy &&
                        !engine.State.Live && !clearing && !changingHost && (manual || !blePaused) && MatrixHub.Selected(Map) is { } binding)
                    {
                        var match = address.Where(a => MatrixBle.Key(a) == store.Settings.MatrixBleKey).ToArray();
                        if (match.Length == 1 || manual && address.Length == 1 && store.Settings.MatrixBleKey == null)
                            await ConnectBle(match.Length == 1 ? match[0] : address[0], MatrixHub.PreviewIndex(binding.Input), binding.Reverse);
                    }
                }
            }
            finally { await inventory; }
            return null;
        }
        catch (Exception e)
        {
            Diagnostics.Write("Device scan", e);
            return e.Message;
        }
    }

    private void RefreshDeviceDiscovery(Telemetry view)
    {
        if (verifying || !IsLoaded || closing || page is not ("home" or "devices")) return;
        long now = Environment.TickCount64;
        if (scanAction != null)
        {
            scanAction.IsEnabled = !manualScan && !clearing;
            scanAction.Content = manualScan ? "正在扫描…" : "扫描设备";
        }
        if (!boardDialog && IsEnabled && !readingPads && deviceQuery.IsCompleted && now >= nextPadScan)
            _ = ScanInputs(false,false);
        if (view.Running && !view.Live && matrix.State.Ready && MatrixHub.Steering(Map) &&
            view.ExternalIssue?.StartsWith("MatrixGyro",StringComparison.Ordinal)==true && now>=nextRecovery)
        {
            nextRecovery = now + 1500;
            engine.Request("retry-external");
        }
    }
}
