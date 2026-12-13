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
    private readonly List<(Role role, TextBlock label)> roleStatus = [];
    private double sourceOffset, slotsOffset;
    private readonly List<FrameworkElement> editControls = [];
    private bool inDiagram;
    private string pendingFocus;
    private TextBlock draftNote;
    private readonly Role[] driveRoles = [Role.Steering, Role.Pedals, Role.Buttons, Role.Auxiliary, Role.Dashboard];

    private void Stage(DeviceMap next)
    {
        if (Locked) throw new InvalidOperationException("请先在底座安全停止并关闭配对。");
        draft.Stage(next);
        editingSource = null;
        wire = null;
        Rebuild();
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
        if (pending.Error != null) { Banner(pending.Error); return; }
        var popup = Dialog("保存分配  /  核对变化", 760, 536);
        var body = (Canvas)popup.Content;
        Add(body, Text("仅更新本软件的设备分配。不会修改驱动、游戏文件或自动连接设备。", 16), 24, 73, 710, 45);
        var items = new StackPanel();
        foreach (var source in DeviceMap.Supported.Where(d => pending.Original.Has(d) != pending.Value.Has(d)))
            items.Children.Add(Text((pending.Value.Has(source) ? "添加  " : "移除  ") + DeviceName(source), 16));
        foreach (var port in pending.Value.Hardware.Ports.Except(pending.Original.Hardware.Ports))
            items.Children.Add(Text("登记  " + PortName(port) + "，保存后请到底座确认身份。", 16));
        foreach (var port in pending.Original.Hardware.Ports.Except(pending.Value.Hardware.Ports))
            items.Children.Add(Text("移除  " + PortName(port), 16));
        foreach (var change in RoutingDraft.Changes(pending.Original, pending.Value))
        {
            var t = Text(change, 15);
            t.Margin = new Thickness(0, 4, 0, 6);
            items.Children.Add(t);
        }
        if (items.Children.Count == 0) items.Children.Add(Text("仅更新设备库，当前输出分配不变。", 16, colors.Muted));
        Add(body, Scroller(items), 24, 130, 702, 310);
        PitAction(body, "返回编辑", popup.Close, 441, 464, 135);
        PitAction(body, "确认保存", () =>
        {
            pending.Commit(store, Locked);
            popup.Close();
            draft = null;
            inspectorOpen = false;
            wire = editingSource = null;
            Rebuild();
        }, 588, 464, 143, 44, true);
        popup.ShowDialog();
    }

    private void Devices()
    {
        draft ??= new RoutingDraft(Map) { Diagram = inDiagram };
        editControls.Clear(); roleStatus.Clear();
        PitTitle("02", "设备与通道", "在这里分配来源，连接和校准在底座。");
        sessionCaption.Width = 380;
        editControls.Add(PitAction(canvas, "常用预设  ▾", Presets, 606, 31, 147, 46));
        void Switch(bool diagram)
        {
            inDiagram = draft.Diagram = diagram;
            inspectorOpen = false; editingSource = null;
            wire = null;
            pendingFocus = diagram ? "graph" : "roles";
            Rebuild();
        }
        Button Tab(string text, bool diagram, int x)
        {
            var btn = PitAction(canvas, text, () => Switch(diagram), x, 31, 167, 46);
            btn.Foreground = draft.Diagram == diagram ? colors.Accent : colors.Muted;
            btn.BorderBrush = draft.Diagram == diagram ? colors.Accent : colors.Edge;
            Identify(btn, diagram ? "graph" : "roles");
            return btn;
        }
        Tab("按用途编辑", false, 782);
        Tab("连线编辑", true, 951);
        var lib = PitAction(canvas, "设备库   " + (DeviceMap.Supported.Count(Work.Has) + Work.Hardware.Ports.Length), LibraryPanel, 1147, 31, 180, 46);
        var add = PitAction(canvas, "＋  添加设备", AddDevice, 1340, 31, 218, 46, true);
        editControls.AddRange([lib, add]);
        PitAction(canvas, "生效中的三轴与 14 键", ShowOutputs, 1306, 728, 252, 38);
        if (draft.Diagram) DrawBoard();
        else RoleRail();
        if (draft.Diagram && editingSource != null) SourceInspector(editingSource);
        else if (!draft.Diagram || inspectorOpen) Inspector();
        draftNote = Text("", 15, colors.Muted);
        Add(canvas, draftNote, 42, 731, 792, 72);
        var undo = PitAction(canvas, "撤销上一步", () => { draft.Undo(); wire = editingSource = null; inspectorOpen = false; Rebuild(); }, 867, 746, 137);
        var reset = PitAction(canvas, "放弃草稿", () => { draft.Reset(); wire = editingSource = null; inspectorOpen = false; Rebuild(); }, 1016, 746, 121);
        var save = PitAction(canvas, "保存分配", ReviewDraft, 1149, 746, 143, 44, true);
        Identify(undo, "undo"); Identify(reset, "reset"); Identify(save, "save");
        undo.IsEnabled = reset.IsEnabled = draft.Dirty;
        save.IsEnabled = draft.Dirty && draft.Error == null && !Locked;
        PitAction(canvas, "返回底座   ›", () => Navigate("home"), 1306, 772, 252, 38);
        if (draft.Diagram)
        {
            canvas.Background = Brushes.Transparent;
            canvas.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && (wire != null || inspectorOpen || editingSource != null))
                {
                    e.Handled = true; wire = editingSource = null; inspectorOpen = false; pendingFocus = "graph"; Rebuild();
                }
            };
        }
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
        var dialog = Dialog("设备库  /  已添加的来源", 612, 424);
        var body = (Canvas)dialog.Content;
        int y = 72;
        foreach (var src in DeviceMap.Supported.Where(Work.Has))
        {
            Add(body, Text(DeviceName(src), 17, strong: true), 26, y, 405, 28);
            Add(body, Text(Capabilities(src), 14, colors.Muted), 26, y + 28, 405, 25);
            PitAction(body, "移除", () => { dialog.Close(); RemoveDevice(src); }, 457, y, 127);
            y += 68;
        }
        PitAction(body, "串口、HID 与本机桥接  /  " + Work.Hardware.Ports.Length + " 台  ›",
            () => { dialog.Close(); PortsPanel(); }, 26, 288, 558);
        Add(body, Text("这里不连接硬件。先保存登记，再到底座读取外设身份。", 15, colors.Muted), 26, 352, 556, 52);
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
        Add(rail, Text("vJoy 设备 1", 15, colors.Muted), 342, 27, 125, 30);
        int y = 71;
        foreach (var role in driveRoles)
        {
            if (role == Role.Dashboard)
            {
                Add(rail, new Border { Background = colors.Edge }, 27, y + 5, 424, 1);
                Add(rail, Text("显示设备   /   不占用轴或按键", 15, colors.Muted), 29, y + 18, 383, 30);
                y += 54;
            }
            bool active = focusRole == role;
            var row = PitAction(rail, RoleName(role), () => PickRole(role), 16, y, 448, 78);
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
            roleStatus.Add((role, badge));
            Add(content, badge, 247, 14, 151, 26);
            Add(content, Text("›", 24, active ? colors.Accent : colors.Muted), 413, 20, 19, 34);
            y += 84;
        }
    }
    private string Description(Role role)
    {
        if (Work[role] == Source.None) return role == Role.Auxiliary ? "沿用主按键" : role == Role.Steering ? "请选择来源" : "未分配";
        string src = Work[role] == Source.External ? string.Join(" + ", Work.Hardware.Routes.Where(r => r.Role == role)
            .Select(b => b.Device == Link.XInput ? "手柄扳机" : b.Device).Distinct()) : DeviceName(Work[role]);
        return role switch { Role.Steering => src + "  →  X", Role.Pedals => src + "  →  Y / Z", _ => src };
    }

    private Brush StateBrush(string tone) => tone switch { "warn" => colors.Warm, "bad" => colors.Bad, "good" => colors.Good, _ => colors.Muted };

    private void RefreshDevices(Telemetry view)
    {
        if (page != "devices" || draft == null) return;
        foreach (var b in editControls) if (b.IsEnabled == Locked) b.IsEnabled = !Locked;
        foreach (var (role, label) in roleStatus)
        {
            var state = RoutingDraft.State(Work, role, view, phoneHost?.Connected == true, phoneHost?.HasPaired == true);
            if (role == Role.Pedals && draft.Error != null) state = ("分配不完整", "bad");
            Set(label, state.Label, StateBrush(state.Tone));
        }
        string note = Locked ? "分配已锁定。请在底座安全停止并关闭配对后再修改。" :
            wire != null ? "已选  " + PinName(wire) + "   →   选择高亮的兼容通道。再点来源或取消可退出。" :
            draft.Error ?? (store.InvalidDevices ? "原设备配置无效，未启用。请重新分配并确认保存。" :
            (Work.UsesPad ? "需一只 XInput 手柄" : "无需 XInput 手柄") + (Work.CanStart ? "" : "   ·   尚未指定转向"));
        Set(draftNote, (draft.Dirty ? "● 未保存草稿   /   尚未生效" : "当前生效的分配") + "\n" + note,
            draft.Error != null || store.InvalidDevices ? colors.Bad : Locked || draft.Dirty ? colors.Warm : colors.Muted);
    }
}
