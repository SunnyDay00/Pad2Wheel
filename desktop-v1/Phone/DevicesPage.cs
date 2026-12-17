using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using G7Probe;
using G7Pro.Extensions;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private DeviceMap sampleMap;
    private DeviceMap Map => sampleMap ?? store.Devices;
    private bool phoneSteering => Map.Steering == Source.Phone;
    private bool Locked => engine.Busy || changingHost || clearing || phoneHost != null;
    private string DeviceName(Source source, DeviceMap map = null) => source switch
    {
        Source.G7 => "G7 Pro · 体感",
        Source.Pad => (map ?? Work).PadName,
        Source.Phone => "手机", Source.External => "外设",
        _ => "未分配"
    };
    private static string RoleName(Role role) => role switch
    {
        Role.Steering => "转向", Role.Pedals => "油门 / 刹车", Role.Buttons => "按键", Role.Auxiliary => "换挡与辅助", _ => "仪表盘"
    };
    private static string Capabilities(Source source) => string.Join("  ·  ",
        DeviceMap.Roles.Where(r => DeviceMap.Can(source, r)).Select(RoleName));

    private void SaveMap(DeviceMap next)
    {
        if (Locked) throw new InvalidOperationException("请先在通用体感底座安全停止并关闭配对。");
        if(draft?.Dirty==true) throw new InvalidOperationException("请先保存或放弃设备分配草稿，再修改外设身份或校准。");
        draft=null;
        store.SaveDevices(next);
        pairingOpen = false;
        Rebuild();
    }

    private void AddDevice() => ScanDevices();

    private void ScanDevices(Role? preferred = null)
    {
        if (page != "devices") Navigate("devices");
        var dialog = Dialog("添加设备", 694, 556);
        var body = (Canvas)dialog.Content;
        var status = Text("正在扫描已连接的设备…", 17, strong: true);
        Add(body, status, 25, 77, 476, 33);
        var list = new StackPanel();
        Add(body, Scroller(list), 24, 126, 646, 239);
        var preview = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        var hotplug = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        var rows = new List<(GamepadDevice device, TextBlock hint, Button choose)>();
        var lastBoard = matrix.InputStatus;
        bool lastPhone = phoneHost?.Connected == true;
        Button refresh = null;
        refresh = PitAction(body, "重新扫描", () => _ = Scan(true), 529, 68, 140, 40);
        Identify(refresh, "scan-gamepads");
        // Windows can announce several nodes for a single Bluetooth connection.
        nint DeviceChange(nint handle, int msg, nint wParam, nint lParam, ref bool handled)
        {
            if (msg == 0x0219 && wParam == 7) // WM_DEVICECHANGE / DBT_DEVNODES_CHANGED
            {
                hotplug.Stop();
                hotplug.Start();
            }
            return 0;
        }
        hotplug.Tick += (_, _) =>
        {
            if (!refresh.IsEnabled) return;
            hotplug.Stop();
            _ = Scan();
        };
        preview.Tick += (_, _) =>
        {
            if (lastBoard != matrix.InputStatus || lastPhone != (phoneHost?.Connected == true))
            {
                _ = Scan();
                return;
            }
            foreach (var (device, hint, choose) in rows)
            {
                if (!choose.IsEnabled) continue;
                Pad? input;
                try { input = Pad.ReadSlot((uint)device.Slot); }
                catch (UserIssue) { input = null; }
                if (input is not Pad state)
                {
                    bool saved = Work.SavedPads.Any(device.Matches);
                    choose.IsEnabled = saved;
                    Set(hint, saved ? "已添加 · 离线，仍可配置" : "已断开，连接后请重新扫描", colors.Warm);
                    continue;
                }
                bool pressed = state.Buttons != 0 || state.Throttle > 10 || state.Brake > 10;
                Set(hint, $"XInput {device.Slot + 1}   ·   " + (pressed ? $"收到输入    LT {state.Brake}   RT {state.Throttle}" :
                    "左摇杆 / 扳机 / 按键"), pressed ? colors.Good : colors.Muted);
            }
        };
        (Canvas Row, TextBlock Hint) AddRow(string name, string details, bool active = false)
        {
            var row = new Canvas { Height = 78 };
            list.Children.Add(row);
            var label = Text(name, 17, active ? colors.Accent : colors.Ink, strong: true);
            label.TextWrapping = TextWrapping.NoWrap;
            label.ToolTip = details;
            Add(row, label, 2, 5, 464, 28);
            var hint = Text(details, 14, colors.Muted);
            Add(row, hint, 2, 36, 469, 26);
            Add(row, new Border { Background = colors.Edge }, 2, 71, 618, 1);
            return (row, hint);
        }
        async Task Scan(bool searchBle = false)
        {
            if (!refresh.IsEnabled) return;
            preview.Stop();
            refresh.IsEnabled = false;
            list.Children.Clear();
            rows.Clear();
            status.Text = "正在扫描已连接的设备…";
            try
            {
                await ScanInputs(true, searchBle);
                if (!dialog.IsVisible) return;
                var pads = livePads;
                var hid = liveHid;
                lastBoard = matrix.InputStatus;
                lastPhone = phoneHost?.Connected == true;
                if (matrix.Attached || matrix.Found || MatrixHub.Registered(Work))
                {
                    var (row, _) = AddRow("MatrixGyro · USB / 蓝牙", lastBoard, MatrixHub.Steering(Work));
                    PitAction(row, "管理连接", () => { dialog.Close(); OpenMatrix(); }, 340, 10, 132, 43);
                    var choose = PitAction(row, "分配转向", () =>
                    {
                        dialog.Close();
                        AssignMatrixSteering();
                    }, 481, 10, 139, 43, !MatrixHub.Steering(Work));
                    Identify(choose, "add-matrix");
                }
                var online = GamepadDevice.OnlineSources(Work, pads, g7Receiver, lastPhone);
                foreach (var src in new[] { Source.Phone, Source.G7 }.Where(s => Work.Has(s) || online.HasFlag(s)))
                {
                    var (row, _) = AddRow(DeviceName(src), (online.HasFlag(src) ? "在线" : "已添加 · 离线") + " · " + Capabilities(src));
                    PitAction(row, "分配用途", () => { dialog.Close(); EditDevice(src, preferred: preferred); }, 481, 10, 139, 43);
                }
                foreach (var pad in pads)
                {
                    bool active = pad.Matches(Work.SelectedPad);
                    var (row, hint) = AddRow(pad.Name, $"XInput {pad.Slot + 1}    {pad.Model}", active);
                    string caption = active ? "当前 · 编辑" : Work.SavedPads.Any(pad.Matches) ? "切换到此手柄" : "添加手柄";
                    var choose = PitAction(row, caption, () =>
                    {
                        if (!Work.SavedPads.Any(pad.Matches) && !pad.Matches(GamepadDevice.Detect(pad.Slot))) { _ = Scan(); return; }
                        dialog.Close();
                        EditDevice(Source.Pad, pad, preferred);
                    }, 481, 10, 139, 43, !active);
                    Identify(choose, "gamepad-" + pad.Slot);
                    rows.Add((pad, hint, choose));
                }
                foreach (var saved in Work.SavedPads.Where(p => !pads.Any(p.Matches)))
                {
                    var (row, _) = AddRow(saved.Label, "已添加 · 离线，仍可配置");
                    PitAction(row, "分配用途", () => { dialog.Close(); EditDevice(Source.Pad, saved, preferred); }, 481, 10, 139, 43);
                }
                foreach (var (port, name) in hid)
                {
                    bool saved = Work.Hardware.Ports.Any(p => p.Type == port.Type && p.Address == port.Address);
                    var (row, _) = AddRow(name, "游戏 HID · " + port.Address[..6] + "    保存后到底座读取轴和按键");
                    PitAction(row, saved ? "管理端口" : "登记 HID", () =>
                    {
                        if (saved) { dialog.Close(); PortsPanel(); return; }
                        RegisterPort(port with { Identity = null });
                        dialog.Close();
                    }, 481, 10, 139, 43);
                }
                foreach (var port in Work.Hardware.Ports.Where(p => p.Type != "matrix" && !IsMatrixPort(p) && !hid.Any(x => x.Port.Address == p.Address)))
                {
                    var (row, _) = AddRow(PortName(port), "已添加 · " + (port.Identity == null ? "待识别轴和按键" : port.Identity.Id));
                    PitAction(row, "管理端口", () => { dialog.Close(); PortsPanel(); }, 481, 10, 139, 43);
                }
                int count = list.Children.Count;
                status.Text = count == 0 ? "尚无设备" : $"在线和已添加的设备  ·  {count}" +
                    (pads.Length > 0 ? "    按手柄按键可辨认 XInput 设备" : "");
                if (count == 0)
                    list.Children.Add(Text("手柄请先在 Windows 中连接并唤醒。\n\n开发板可先分配转向，再连接串口或蓝牙。", 16, colors.Muted));
                preview.Start();
            }
            catch (Exception error)
            {
                status.Text = "设备扫描未完成";
                list.Children.Add(Text(Engine.Friendly(error) + " 请重新扫描。", 15, colors.Warm));
            }
            finally { refresh.IsEnabled = true; }
        }
        Add(body, new Border { Background = colors.Edge }, 24, 377, 645, 1);
        Add(body, Text("连接与设置", 16, strong: true), 25, 394, 440, 29);
        Identify(PitAction(body, MatrixHub.Registered(Work) ? "配置开发板转向" : "＋ 添加开发板", () =>
        {
            dialog.Close();
            if (MatrixHub.Registered(Work)) AssignMatrixSteering(); else AddMatrixToDraft();
        }, 25, 432, 208, 43), "register-matrix");
        PitAction(body, "开发板设置", () => { dialog.Close(); OpenMatrix(); }, 243, 432, 208, 43);
        PitAction(body, "手动配置", () => { dialog.Close(); ManualSources(preferred); }, 461, 432, 208, 43);
        PitAction(body, "登记外设   /   游戏 HID、USB 串口、本机桥接", () => { dialog.Close(); PortsPanel(); }, 25, 488, 644, 43);
        dialog.Loaded += (_, _) => _ = Scan(true);
        hook?.AddHook(DeviceChange);
        dialog.Closed += (_, _) =>
        {
            hook?.RemoveHook(DeviceChange);
            hotplug.Stop();
            preview.Stop();
        };
        dialog.ShowDialog();
    }

    private void ManualSources(Role? preferred)
    {
        var dialog = Dialog("手动配置", 590, 280);
        var body = (Canvas)dialog.Content;
        Add(body, Text("可预先分配用途，保存后到底座连接。离线设备仍可编辑。", 15, colors.Muted), 24, 72, 543, 52);
        foreach (var source in new[] { Source.Phone, Source.G7 })
            PitAction(body, DeviceName(source) + (source == Source.Phone ? "  /  转向与仪表" : "  /  专用体感服务"),
                () => { dialog.Close(); EditDevice(source, preferred: preferred); }, 24, source == Source.Phone ? 132 : 195, 542, 46);
        dialog.ShowDialog();
    }

    private void EditDevice(Source device, GamepadDevice pad = null, Role? preferred = null)
    {
        var dialog = Dialog("分配用途  /  " + (pad?.Label ?? DeviceName(device)), 632, 385);
        var body = (Canvas)dialog.Content;
        string info = pad == null ? "可多选或暂不分配。勾选会替换原来源，取消勾选会解除本设备的分配。" :
            "同一时间使用一只手柄。勾选会替换原来源，取消勾选会解除手柄的该项分配。\n按 Windows 槽位和可用型号识别，同型号手柄换位后请重新扫描。";
        Add(body, Text(info, 15), 23, 70, 588, 62);
        Dictionary<Role, CheckBox> choices = [];
        foreach (var role in DeviceMap.Roles.Where(r => DeviceMap.Can(device, r)))
        {
            string name = pad == null ? RoleName(role) : role switch
            {
                Role.Steering => "转向 · 左摇杆", Role.Pedals => "油刹 · RT / LT", _ => "按键 · 14 键"
            };
            var box = new CheckBox { Content = name + "     当前：" + Short(DeviceName(Work[role]), 27),
                IsChecked = Work[role] == device || preferred == role || pad != null && !Work.Has(device) && Work[role] == Source.None,
                Foreground = colors.Ink, FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center };
            Add(body, box, 27, 137 + choices.Count * 49, 579, 40);
            choices.Add(role, box);
        }
        Add(body, Action("取消", dialog.Close), 345, 316, 105, 43);
        var apply = Action("加入草稿", () =>
        {
            var next = pad != null ? Work.SelectPad(pad) : Work.Has(device) ? Work : Work.Add(device);
            foreach (var (role, box) in choices)
            {
                if (box.IsChecked == true && next[role] != device) next = next.Assign(role, device);
                else if (box.IsChecked != true && next[role] == device) next = next.Assign(role, Source.None);
            }
            Stage(next);
            dialog.Close();
        }, true);
        Identify(apply, "apply-device");
        Add(body, apply, 463, 316, 142, 43);
        dialog.ShowDialog();
    }

    private void RemoveDevice(Source device, GamepadDevice pad = null)
    {
        var dialog = Dialog("移除 " + (pad?.Label ?? DeviceName(device)), 500, 236);
        var body = (Canvas)dialog.Content;
        string uses = string.Join("、", DeviceMap.Roles.Where(r => Work[r] == device).Select(RoleName));
        if (device == Source.Pad && Work.Hardware.Triggers)
            uses = (uses.Length > 0 ? uses + "、" : "") + "LT / RT 辅助映射";
        if (pad != null && pad.Slot != Work.ActiveSlot) uses = "";
        Add(body, Text(uses.Length == 0 ? "这只设备未分配用途。确认移除？" : "以下通道会取消分配：" + uses + "。不会替换为其他设备。",16), 24, 75, 450, 70);
        Add(body, Action("取消", dialog.Close), 239, 163, 103, 43);
        Add(body, Action("确认移除", () => { Stage(pad == null ? Work.Remove(device) : Work.ForgetPad(pad.Slot)); dialog.Close(); }, true), 354, 163, 122, 43);
        dialog.ShowDialog();
    }

}
