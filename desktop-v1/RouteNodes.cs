using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pin = G7Pro.RoutingDraft.Pin;
using Link = G7Pro.Extensions.Binding;

namespace G7Pro;

internal sealed partial class MainWindow
{
    // Keep the clipped silhouette of the original connection cards, not ordinary chrome.
    private static ControlTemplate SocketFrame => (ControlTemplate)Templates[nameof(SocketFrame)];
    private bool inspectorOpen;
    private Pin editingSource;
    private void ShowSource(Pin pin)
    {
        wire = null;
        editingSource = pin;
        inspectorOpen = false;
        pendingFocus = "connect-source";
        Rebuild();
    }
    private void PlaceSource(Pin pin)
    {
        if (!visiblePins.Contains(pin)) return;
        var key = NodeKey(pin);
        int n = visiblePins.Select(NodeKey).Distinct().ToList().IndexOf(key);
        sourceOffset = Math.Max(0, n * 86 - 110);
        sourceSelections[key] = pin;
        inspectorOpen = false;
        editingSource = null;
        wire = pin;
        pendingFocus = "pin-" + key;
        Rebuild();
    }
    private static string NodeKey(Pin pin) => pin.Controller is { } pad ? $"@Pad-{pad.Slot}-{pad.Vendor}-{pad.Product}" : pin.Kind == Source.External ?
        pin.Device == Link.XInput ? "@Pad" : pin.Device : "@" + pin.Kind;

    private void SourceInspector(Pin pin)
    {
        var area = Panel(canvas, 934, 112, 624, 601);
        string key = NodeKey(pin);
        StretchPanel(area);
        PitSection(area, "03", "输入节点");
        PitAction(area, "返回", () => { editingSource = null; Rebuild(); }, 498, 17, 101, 39);
        Add(area, Text(PinName(pin) + "  ·  " + PinStatus(pin), 17, strong: true), 25, 83, 569, 61);
        var inputs = visiblePins.Where(p => NodeKey(p) == key).ToArray();
        var button = PitAction(area, "从这里连线", () => PlaceSource(pin), 25, 155, 179, 44, true);
        Identify(button, "connect-source");
        if (inputs.Length > 1)
        {
            var select = PitAction(area, "选择输入  ▾", () => { }, 223, 155, 156);
            select.Click += (_, _) => PinMenu(select, inputs, ShowSource);
        }
        if (pin.IsMatrix)
            PitAction(area, "开发板设置", () => OpenMatrix(), 223, 155, 156);
        PitAction(area, "设备管理", LibraryPanel, 426, 155, 172);
        Add(area, Text("已分配的通道   /   点选可更换输入或移除线路", 15, colors.Muted), 25, 231, 563, 35);
        var stack = new StackPanel();
        var items = Scroller(stack);
        Add(area, items, 25, 280, 572, 252);
        Grow(items);
        foreach (var role in driveRoles)
        {
            bool linked = Work[role] != Source.None && Work[role] != Source.External && NodeKey(new(Work[role])) == key;
            var routes = Work.Hardware.Routes.Where(b => b.Role == role && (b.Device == Link.XInput ? "@Pad" : b.Device) == key);
            foreach (string row in routes.Select(b => b.Input + "   →   " + RoleName(role) + (role == Role.Pedals ? (b.Output == 1 ? " · 油门" : " · 刹车") : role == Role.Steering ? "" : " / 键 " + b.Output))
                .Concat(linked ? [RoleName(role)] : Array.Empty<string>()))
            {
                var go = Action(row + "     ›", () => PickRole(role));
                go.Height = 44; go.Margin = new Thickness(0, 0, 0, 7);
                stack.Children.Add(go);
            }
        }
        if (stack.Children.Count == 0) stack.Children.Add(Text("尚未分配。", 15, colors.Muted));
    }
    private void Presets()
    {
        var dialog = Dialog("常用预设  /  只生成草稿", 615, 463);
        var body = (Canvas)dialog.Content;
        Add(body, Text("只修改所列用途。可继续手动连线；保存前请核对被替换的来源和 LT / RT 辅助线。", 15, colors.Muted), 24, 72, 562, 61);
        void Choice(string name, Source steering, bool controller, int y)
        {
            PitAction(body, name, () =>
            {
                var next = RoutingDraft.Preset(Work, steering, controller);
                Stage(next);
                dialog.Close();
            }, 25, y, 565, 49);
        }
        PitAction(body, "MatrixGyro 开发板转向  /  保留其他通道", () =>
        {
            dialog.Close();
            AssignMatrixSteering();
        }, 25, 142, 565, 49);
        int y = 203;
        bool Has(Source kind) => visiblePins.Any(p => p.Kind == kind);
        if (Has(Source.Pad))
        {
            Choice("普通手柄  /  左摇杆转向  +  扳机和按键", Source.Pad, true, y);
            y += 61;
            if (Has(Source.G7))
            {
                Choice("G7 Pro 专用体感转向  +  XInput 扳机和按键", Source.G7, true, y);
                y += 61;
            }
            if (Has(Source.Phone))
            {
                Choice("手机转向  +  XInput 扳机和按键", Source.Phone, true, y);
                y += 61;
            }
        }
        if (Work.Pedals == Source.External && Has(Source.Phone))
            Choice("手机转向  +  保留独立踏板，去除手柄依赖", Source.Phone, false, y);
        dialog.ShowDialog();
    }
}
