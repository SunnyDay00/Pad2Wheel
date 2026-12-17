using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Input;
using G7Pro.Extensions;
using Pin = G7Pro.RoutingDraft.Pin;
using Link = G7Pro.Extensions.Binding;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private RoutingDraft draft;
    private DeviceMap Work => draft?.Value ?? Map;
    private Role focusRole = Role.Steering;
    private Pin wire;
    private readonly Dictionary<string, Pin> sourceSelections = [];
    private readonly List<(Role role, TextBlock label, bool changed, bool incomplete)> roleStatus = [];
    private readonly List<FrameworkElement> routeCues = [];
    private DeviceMap beforeEdit;
    private string historyCue;

    // One low-cost compositor fade on the changed sockets, never on a card,
    // frame, live value or hit target. There is no timer or delayed action.
    private void CueRoute(Canvas host, double x, double y, double width, double height, bool round)
    {
        if (!IsActive || !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) return;
        var mark = new Border
        {
            BorderBrush = colors.Accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(round ? width / 2 : 2),
            IsHitTestVisible = false, Opacity = 0
        };
        Add(host, mark, x, y, width, height);
        routeCues.Add(mark);
        mark.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(.92, 0, TimeSpan.FromMilliseconds(310))
        {
            FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop
        });
    }

    private void StopCues()
    {
        foreach (var mark in routeCues) mark.BeginAnimation(OpacityProperty, null);
        routeCues.Clear();
    }

    private void DrawEdit(DeviceMap before, string history = null)
    {
        beforeEdit = before;
        try { Rebuild(); }
        finally { beforeEdit = null; }
        historyCue = history;
        RefreshDevices(Snapshot);
    }
    private double sourceOffset, slotsOffset;
    private Button saveDraft;
    private bool inDiagram;
    private string pendingFocus;
    private TextBlock draftNote;
    private readonly Role[] driveRoles = [Role.Steering, Role.Pedals, Role.Buttons, Role.Auxiliary, Role.Dashboard];
    private GamepadDevice[] livePads = [];
    private HashSet<Port> livePorts = [];
    private bool g7Receiver, readingPads, portsChanged;
    private long nextPadScan, nextBoardScan;
    private (Source Online, bool Board, bool Ready, string BoardLabel) shownSources;
    private Pin[] visiblePins = [];
    private bool HasBoard => visiblePins.Any(p => p.IsMatrix);
    private string BoardStatus => shownSources.BoardLabel;

    private bool PinOnline(Pin pin)
    {
        if (pin.IsMatrix) return shownSources.Board || matrix.Ble.WindowsLinked;
        if (pin.Controller != null) return livePads.Any(pin.Controller.Matches);
        if (pin.Kind != Source.External) return shownSources.Online.HasFlag(pin.Kind);
        if (pin.Device == Link.XInput) return shownSources.Online.HasFlag(Source.Pad);
        return verifying || livePorts.Any(p => p.Identity?.Id == pin.Device);
    }

    private string PinStatus(Pin pin) => pin.IsMatrix ? BoardStatus : PinOnline(pin) ? "在线" : "离线";

    private (Source Online, bool Board, bool Ready, string BoardLabel) CurrentSources()
    {
        // The standalone layout fixtures supply their own synthetic inventory.
        if (verifying) return (Work.Devices, MatrixHub.Registered(Work), MatrixHub.Registered(Work), "在线");
        var board = matrix.State;
        var online = GamepadDevice.OnlineSources(Work, livePads, g7Receiver, phoneHost?.Connected == true);
        return (online, board.Connected, board.Ready, matrix.InputStatus);
    }

    private async Task RefreshControllers(bool detailed)
    {
        readingPads = true;
        try
        {
            var registered = Map.Hardware.Ports.Union(Work.Hardware.Ports).ToArray();
            var detected = await Task.Run(async () =>
            {
                var (pads, hid) = detailed ? await GamepadDiscovery.ScanAsync() :
                    (GamepadDevice.Scan(GamepadDevice.Detect), liveHid);
                bool receiver = pads.Any(p => p.Vendor == 0x045e && p.Product == 0x02ff) && WindowsPorts.G7ReceiverPresent();
                return (pads, receiver, ports: WindowsPorts.Present(registered), hid);
            });
            portsChanged |= !livePorts.SetEquals(detected.ports) || livePads.Length != detected.pads.Length ||
                detected.pads.Any(p => !livePads.Any(p.Matches));
            if (!detailed)
                for (int i = 0; i < detected.pads.Length; i++)
                    detected.pads[i] = livePads.FirstOrDefault(detected.pads[i].Matches) ?? detected.pads[i];
            else portsChanged |= !livePads.SequenceEqual(detected.pads);
            (livePads, g7Receiver, livePorts, liveHid) = detected;
            scanned = true;
            scanFailed = false;
        }
        catch (Exception error)
        {
            scanFailed = true;
            Diagnostics.Write("Cannot refresh controller availability", error);
        }
        finally
        {
            nextPadScan = Environment.TickCount64 + 1200;
            readingPads = false;
        }
    }

    private bool Offline(Role role) => RoleConnection(Work, role, Snapshot).Label == "离线";

    private void Stage(DeviceMap next)
    {

        var before = Work;
        draft.Stage(next);
        editingSource = null;
        wire = null;
        DrawEdit(before);
    }

    private bool LeaveDraft()
    {
        if (draft?.Dirty == true && MessageBox.Show(this, "设备与通道有尚未保存的分配。放弃草稿并离开？", "Pad2Wheel",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
        draft = null;
        inspectorOpen = false;
        wire = editingSource = null;
        return true;
    }

    private void ReviewDraft()
    {
        var pending = draft;
        if (Locked) { Banner("保存前请在底座停止并关闭配对。"); return; }
        if (pending.Error != null) { Banner(pending.Error); return; }
        var popup = Dialog("保存分配  /  核对变化", 760, 536);
        var body = (Canvas)popup.Content;
        Add(body, Text("仅更新本软件的设备分配。不会修改驱动、游戏文件或自动连接设备。", 16), 24, 73, 710, 45);
        var items = new StackPanel();
        foreach (var source in DeviceMap.Supported.Where(d => pending.Original.Has(d) != pending.Value.Has(d)))
        {
            var map = pending.Value.Has(source) ? pending.Value : pending.Original;
            if (source != Source.Pad || map.SelectedPad == null)
                items.Children.Add(Text((pending.Value.Has(source) ? "添加  " : "移除  ") + DeviceName(source, map), 16));
        }
        foreach (var port in pending.Value.Hardware.Ports.Except(pending.Original.Hardware.Ports))
            items.Children.Add(Text(port.Mount != null ? "保存 MatrixGyro 转轴方向" :
                "登记  " + PortName(port) + (port.Type == "matrix" ? "" : "，保存后请到底座确认身份。"), 16));
        foreach (var port in pending.Original.Hardware.Ports.Except(pending.Value.Hardware.Ports))
            if (port.Type != "matrix" || !MatrixHub.Registered(pending.Value))
                items.Children.Add(Text("移除  " + PortName(port), 16));
        foreach (var change in RoutingDraft.Changes(pending.Original, pending.Value))
        {
            var t = Text(change, 15);
            t.Margin = new Thickness(0, 4, 0, 6);
            items.Children.Add(t);
        }
        if (items.Children.Count == 0) items.Children.Add(Text("仅更新设备库，当前输出分配不变。", 16, colors.Muted));
        Add(body, Scroller(items), 24, 130, 702, 310);
        Identify(PitAction(body, "返回编辑", popup.Close, 441, 464, 135), "back-review");
        Identify(PitAction(body, "确认保存", () =>
        {
            pending.Commit(store, Locked);
            popup.Close();
            draft = null;
            inspectorOpen = false;
            wire = editingSource = null;
            Rebuild();
        }, 588, 464, 143, 44, true), "confirm-save");
        if (verifying && IsVisible) { popup.Owner = this; popup.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        popup.ShowDialog();
    }

    private void Devices()
    {
        if (draft != null && !draft.Dirty && !ReferenceEquals(draft.Original, Map)) draft = null;
        draft ??= new RoutingDraft(Map) { Diagram = inDiagram };
        shownSources = CurrentSources();
        visiblePins = RoutingDraft.Pins(Work, shownSources.Online, shownSources.Board || matrix.Found, livePads).ToArray();
        portsChanged = false;
        if (wire != null && !visiblePins.Contains(wire)) wire = null;
        if (editingSource != null && !visiblePins.Contains(editingSource)) editingSource = null;
        roleStatus.Clear();
        historyCue = null;
        PitTitle("02", "设备与通道", "在线和已添加的设备都可分配，离线也能保存。");
        sessionCaption.Width = 372;
        AddScanAction(602, 137);
        PitAction(canvas, "常用预设  ▾", Presets, 757, 34, 136, 41);
        var toggle = PitAction(canvas, "", SwitchView, 914, 34, 198, 41);
        Identify(toggle, draft.Diagram ? "roles" : "graph");
        toggle.ToolTip = draft.Diagram ? "切换到按用途编辑" : "切换到连线编辑";
        AutomationProperties.SetName(toggle, (string)toggle.ToolTip);
        toggle.Background = colors.Recess;
        toggle.BorderBrush = colors.Edge;
        var mode = new Canvas { Width = 183, Height = 35 };
        toggle.Content = mode;
        Add(mode, Text("连线编辑", 15, draft.Diagram ? colors.Ink : colors.Muted, strong: true), 18, 6, 94, 24);
        Add(mode, SwitchTrack(draft.Diagram), 120, 7, 44, 22);
        Identify(PitAction(canvas, "设备库", LibraryPanel, 1140, 34, 173, 41), "device-library");
        Identify(PitAction(canvas, "＋  添加设备", AddDevice, 1330, 31, 228, 47, true), "add-device");
        if (draft.Diagram) DrawBoard();
        else RoleRail();
        if (draft.Diagram && editingSource != null) SourceInspector(editingSource);
        else if (!draft.Diagram || inspectorOpen) Inspector();
        var bar = Panel(canvas, 42, 730, 1516, 72);
        AnchorY((FrameworkElement)bar.Parent);
        draftNote = Text("", 15, colors.Muted);
        draftNote.TextWrapping = TextWrapping.NoWrap;
        Add(bar, draftNote, 24, 24, 932, 28);
        var reset = PitAction(bar, "放弃草稿", () => History(0), 965, 15, 118, 42);
        reset.Background = reset.BorderBrush = Brushes.Transparent;
        var undo = PitAction(bar, "撤销", () => History(-1), 1104, 15, 94, 42);
        var redo = PitAction(bar, "重做", () => History(1), 1207, 15, 94, 42);
        saveDraft = PitAction(bar, "保存分配", ReviewDraft, 1324, 13, 170, 46, true);
        Identify(undo, "undo"); Identify(redo, "redo"); Identify(reset, "reset"); Identify(saveDraft, "save");
        undo.ToolTip = "撤销上一步  Ctrl+Z"; redo.ToolTip = "重做  Ctrl+Y";
        reset.IsEnabled = draft.CanUndo || draft.CanRedo;
        undo.IsEnabled = draft.CanUndo;
        redo.IsEnabled = draft.CanRedo;
        saveDraft.IsEnabled = draft.Dirty && draft.Error == null && !Locked;
        var id = pendingFocus;
        pendingFocus = null;
        if (id != null && !verifying)
        {
            var current = canvas;
            Dispatcher.InvokeAsync(() =>
            {
                if (current == canvas && FindById(current, id) is FrameworkElement element) element.Focus();
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void SwitchView()
    {
        inDiagram = draft.Diagram = !draft.Diagram;
        ClearSelection(draft.Diagram ? "roles" : "graph");
    }

    private void History(int step)
    {
        if (step < 0 && !draft.CanUndo || step > 0 && !draft.CanRedo) return;
        var before = Work;
        if (step < 0) draft.Undo();
        else if (step > 0) draft.Redo();
        else draft.Reset();
        // Keep the role inspector open; undo should not move the entire graph.
        wire = editingSource = null;
        pendingFocus = step < 0 && draft.CanUndo ? "undo" : step > 0 && draft.CanRedo ? "redo" :
            draft.CanRedo ? "redo" : draft.CanUndo ? "undo" : draft.Diagram ? "roles" : "graph";
        DrawEdit(before, step < 0 ? "已撤销" : step > 0 ? "已重做" : "已放弃草稿");
    }
    private void ClearSelection(string id)
    {
        inspectorOpen = false;
        wire = editingSource = null;
        pendingFocus = id;
        Rebuild();
    }
    private void PitKeyDown(object sender, KeyEventArgs e)
    {
        if (page != "devices" || draft == null) return;
        if (cancelPointer != null)
        {
            if (e.Key == Key.Escape) { e.Handled = true; CancelPointer(); }
            return;
        }
        if (e.Key == Key.Escape && (wire != null || inspectorOpen || editingSource != null))
        {
            e.Handled = true;
            ClearSelection("roles");
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Z or Key.Y)
        {
            e.Handled = true;
            History(e.Key == Key.Z ? -1 : 1);
        }
    }

    private static void Identify(FrameworkElement e, string id) => AutomationProperties.SetAutomationId(e, id);
    private static FrameworkElement FindById(DependencyObject root, string id)
    {
        if (root is FrameworkElement f && AutomationProperties.GetAutomationId(f) == id) return f;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindById(VisualTreeHelper.GetChild(root, i), id) is { } result) return result;
        return null;
    }

    private void LibraryPanel()
    {
        var dialog = Dialog("设备库  /  在线和已添加的设备", 678, 496);
        var body = (Canvas)dialog.Content;
        var list = new StackPanel();
        Add(body, Scroller(list), 24, 71, 634, 285);
        Canvas Row(string title, string subtitle)
        {
            var row = new Canvas { Height = 66 };
            list.Children.Add(row);
            var name = Text(title, 17, strong: true);
            name.TextWrapping = TextWrapping.NoWrap;
            name.ToolTip = name.Text;
            Add(row, name, 2, 1, 390, 28);
            Add(row, Text(subtitle, 14, colors.Muted), 2, 29, 394, 26);
            return row;
        }
        if (HasBoard)
        {
            var row = Row("MatrixGyro · 开发板", BoardStatus + (MatrixHub.Selected(Work) is { } selected ? $"  ·  {MatrixHub.AxisName(selected.Input)}转向" : "  ·  未分配"));
            PitAction(row, "转向", () => { dialog.Close(); AssignMatrixSteering(); }, 398, 6, 97, 40);
            PitAction(row, "连接", () => { dialog.Close(); OpenMatrix(); }, 505, 6, 97, 40);
        }
        foreach (var pin in visiblePins.Where(p => p.Kind != Source.External))
        {
            var src = pin.Kind;
            var pad = src == Source.Pad ? pin.Controller ?? Work.SelectedPad : null;
            bool saved = pad == null ? Work.Has(src) : Work.SavedPads.Any(pad.Matches);
            var row = Row(PinName(pin), PinStatus(pin) + "  ·  " + (pin.Controller == null ? Capabilities(src) : saved ? "已添加 · 未选用" : "可添加"));
            PitAction(row, !saved ? "添加" : pin.Controller == null ? "编辑" : "选用",
                () => { dialog.Close(); EditDevice(src, pad); }, 398, 6, 97, 40);
            if (saved) PitAction(row, "移除", () => { dialog.Close(); RemoveDevice(src, pad); }, 505, 6, 97, 40);
        }
        foreach (var port in Work.Hardware.Ports.Where(p => p.Type != "matrix" && !IsMatrixPort(p)))
        {
            string details = port.Identity == null ? "待识别轴和按键" : port.Identity.Id;
            var row = Row(PortName(port), (livePorts.Contains(port) ? "在线" : "离线") + "  ·  " + details);
            PitAction(row, "管理端口", () => { dialog.Close(); PortsPanel(); }, 398, 6, 204, 40);
        }
        if (list.Children.Count == 0) list.Children.Add(Text("还没有添加设备。", 16, colors.Muted));
        PitAction(body, "添加设备", () => { dialog.Close(); AddDevice(); }, 25, 372, 162);
        PitAction(body, HasBoard ? "配置开发板转向" : "添加开发板", () =>
        {
            dialog.Close();
            if (HasBoard) AssignMatrixSteering(); else AddMatrixToDraft();
        }, 195, 372, 219);
        PitAction(body, "管理外设端口", () => { dialog.Close(); PortsPanel(); }, 422, 372, 230);
        Add(body, Text("已添加的设备离线时仍可配置。保存分配后，连接设备再启动。", 14, colors.Muted), 26, 440, 624, 41);
        dialog.ShowDialog();
    }

    private void PickRole(Role role)
    {
        if (focusRole != role) slotsOffset = 0;
        focusRole = role;
        wire = editingSource = null;
        inspectorOpen = draft.Diagram;
        pendingFocus = draft.Diagram ? "target-" + role + "-" + (role == Role.Pedals ? 1 : 0) : "role-" + role;
        Rebuild();
    }

    private void RoleRail()
    {
        var rail = Panel(canvas, 42, 112, 480, 601);
        PitSection(rail, "01", "驾驶输入");
        StretchPanel(rail);
        var output = PitAction(rail, "vJoy 轴键  ›", ShowOutputs, 324, 18, 128, 39);
        output.Background = output.BorderBrush = Brushes.Transparent;
        output.ToolTip = "查看生效中的 3 轴与 14 键";
        int y = 77;
        int rowIndex = 0;
        foreach (var role in driveRoles)
        {
            if (role == Role.Dashboard)
            {
                Add(rail, new Border { Background = colors.Edge }, 27, y + 5, 424, 1);
                Add(rail, Text("显示设备   /   不占用轴或按键", 15, colors.Muted), 29, y + 18, 383, 30);
                foreach (var leaf in rail.Children.OfType<FrameworkElement>().TakeLast(2)) AnchorY(leaf, .78);
                y += 54;
            }
            bool active = focusRole == role;
            var row = PitAction(rail, RoleName(role), () => PickRole(role), 16, y, 448, 78);
            AnchorY(row, (rowIndex++ + .4) / 5);
            row.Padding = new Thickness(0);
            Identify(row, "role-" + role);
            row.BorderBrush = active ? colors.Accent : Brushes.Transparent;
            row.Background = active ? colors.Recess : colors.Panel;
            AutomationProperties.SetName(row, RoleName(role) + "：" + Description(role));
            var content = new Canvas { Width = 444, Height = 75 };
            row.Content = content;
            Add(content, Symbol(role, active ? colors.Accent : colors.Muted), 14, 14, 47, 47);
            Add(content, Text(RoleName(role), 18, strong: true), 77, 11, 224, 29);
            var sub = Text(Short(Description(role), 27), 14, colors.Muted);
            sub.ToolTip = Description(role);
            Add(content, sub, 77, 41, 321, 26);
            var badge = Text("", 14, colors.Muted, align: TextAlignment.Right);
            bool Affected(DeviceMap prior) => RoutingDraft.Sockets.Any(s => s.Role == role && s.Changed(prior, Work));
            roleStatus.Add((role, badge, Affected(draft.Original), role == Role.Pedals && draft.Error != null));
            if (beforeEdit != null && Affected(beforeEdit)) CueRoute(content, 8, 12, 59, 51, false);
            Add(content, badge, 247, 14, 151, 26);
            Add(content, Text("›", 24, active ? colors.Accent : colors.Muted), 413, 20, 19, 34);
            y += 84;
        }
    }
    private string Description(Role role)
    {
        if (role == Role.Steering && MatrixHub.Selected(Work) is { } axis)
            return $"MatrixGyro · {MatrixHub.AxisName(axis.Input)} → vJoy X";
        if (Work[role] == Source.None) return role == Role.Auxiliary ? AuxiliarySummary(Work) : role == Role.Steering ? "请选择来源" : "未分配";
        string src = Work[role] == Source.External ? string.Join(" + ", Work.Hardware.Routes.Where(r => r.Role == role)
            .Select(b => b.Device == Link.XInput ? "手柄扳机" : b.Device).Distinct()) : DeviceName(Work[role]);
        return role switch { Role.Steering => src + "  →  X", Role.Pedals => src + "  →  Y / Z", _ => src };
    }

    private Brush StateBrush(string tone) => tone switch { "warn" => colors.Warm, "bad" => colors.Bad, "good" => colors.Good, _ => colors.Muted };

    private void RefreshDevices(Telemetry view)
    {
        if (page != "devices" || draft == null) return;
        if (!verifying && IsEnabled && cancelPointer == null)
        {
            if (portsChanged || shownSources != CurrentSources()) { Rebuild(); return; }
        }
        Set(sessionCaption, ScanCaption("在线和已添加的设备都可分配，离线也能保存。"));
        bool stale = !ReferenceEquals(draft.Original, Map);
        saveDraft.IsEnabled = draft.Dirty && !stale && draft.Error == null && !Locked;
        foreach (var (role, label, changed, incomplete) in roleStatus)
        {
            var state = RoleConnection(Work, role, view);
            if (changed && state.Label.Length <= 4) state = ("草稿 · " + state.Label, "warn");
            if (incomplete) state = (draft.Diagram ? "待连线" : "分配不完整", "bad");
            Set(label, state.Label, StateBrush(state.Tone));
        }
        string note = stale ? "底座配置已变更，请放弃旧草稿后重新分配。" :
            Locked ? "可编辑草稿。保存前请在底座停止并关闭配对，返回这里继续。" :
            wire != null ? "已选  " + PinName(wire) + "   →   选择高亮的兼容通道。再点来源或取消可退出。" :
            draft.Error ?? (store.InvalidDevices ? "原设备配置无效，未启用。请重新分配并确认保存。" :
            (MatrixHub.Steering(Work) ? "MatrixGyro · " + BoardStatus + "   /   " : "") +
            (Work.UsesPad ? "手柄  " + Work.PadName + (shownSources.Online.HasFlag(Source.Pad) ? "" : " · 离线") : "无需 XInput 手柄") +
            (Work.CanStart ? "" : "   ·   尚未指定转向"));
        Set(draftNote, (historyCue == null ? "" : historyCue + "   ·   ") + (draft.Dirty ? "●  草稿未保存" : "当前生效") + "   /   " + note,
            draft.Error != null || store.InvalidDevices ? colors.Bad : Locked || draft.Dirty ? colors.Warm : colors.Muted);
    }
}
