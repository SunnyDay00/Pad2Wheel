using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Pin = G7Pro.RoutingDraft.Pin;
using Link = G7Pro.Extensions.Binding;

namespace G7Pro;

internal sealed partial class MainWindow
{
    // Keep the clipped silhouette of the original connection cards, not ordinary chrome.
    private static readonly ControlTemplate SocketFrame = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
          <Grid>
            <Path Name="Shape" Stretch="Fill" Fill="{TemplateBinding Background}" Stroke="{TemplateBinding BorderBrush}"
                  StrokeThickness="1" Data="M0,0 H94 L100,22 V100 H0 Z"/>
            <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Shape" Property="StrokeThickness" Value="2"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Shape" Property="StrokeThickness" Value="2"/><Setter TargetName="Shape" Property="Stroke" Value="#FF7948"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.48"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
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
        if (Locked) return;
        if (!RoutingDraft.Pins(Work).Contains(pin)) return;
        var key = NodeKey(pin);
        int n = RoutingDraft.Pins(Work).Select(NodeKey).Distinct().ToList().IndexOf(key);
        sourceOffset = Math.Max(0, n * 86 - 110);
        sourceSelections[key] = pin;
        inspectorOpen = false;
        editingSource = null;
        wire = pin;
        pendingFocus = "pin-" + key;
        Rebuild();
    }
    private static string NodeKey(Pin pin) => pin.Kind == Source.External ?
        pin.Device == Link.XInput ? "@Pad" : pin.Device : "@" + pin.Kind;

    private void SourceInspector(Pin pin)
    {
        var area = Panel(canvas, 934, 112, 624, 601);
        string key = NodeKey(pin);
        PitSection(area, "03", "输入节点");
        PitAction(area, "返回", () => { editingSource = null; Rebuild(); }, 498, 17, 101, 39);
        Add(area, Text(PinName(pin), 17, strong: true), 25, 83, 569, 61);
        var inputs = RoutingDraft.Pins(Work).Where(p => NodeKey(p) == key).ToArray();
        var button = PitAction(area, "从这里连线", () => PlaceSource(pin), 25, 155, 179, 44, true);
        Identify(button, "connect-source");
        editControls.Add(button);
        if (inputs.Length > 1)
        {
            var select = PitAction(area, "选择输入  ▾", () => { }, 223, 155, 156);
            select.Click += (_, _) => PinMenu(select, inputs, ShowSource);
            editControls.Add(select);
        }
        var remove = PitAction(area, "设备管理", LibraryPanel, 426, 155, 172);
        editControls.Add(remove);
        Add(area, Text("已分配的通道   /   点选可更换输入或移除线路", 15, colors.Muted), 25, 231, 563, 35);
        var stack = new StackPanel();
        Add(area, Scroller(stack), 25, 280, 572, 252);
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
        var dialog = Dialog("常用预设  /  只生成草稿", 615, 363);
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
        Choice("手柄体感转向  +  XInput 扳机和按键", Source.G7, true, 142);
        Choice("手机转向  +  XInput 扳机和按键", Source.Phone, true, 203);
        if (Work.Pedals == Source.External)
            Choice("手机转向  +  保留独立踏板，去除手柄依赖", Source.Phone, false, 264);
        dialog.ShowDialog();
    }
}
