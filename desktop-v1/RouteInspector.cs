using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using G7Pro.Extensions;
using Pin = G7Pro.RoutingDraft.Pin;
using Link = G7Pro.Extensions.Binding;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private static string PinName(Pin p) => p.Kind != Source.External ? DeviceName(p.Kind) :
        (p.Device == Link.XInput ? "XInput" : p.Device) + " / " + p.Input + (p.Axis ? " · 轴" : " · 键");

    private void LinkInput(Pin pin, Role role, int output)
    {
        var next = draft.Connect(pin, role, output);
        var replacements = RoutingDraft.Replaced(Work, next);
        if (replacements.Length > 0)
        {
            if (verifying) throw new InvalidOperationException("不能在模拟模式下确认覆盖。");
            string details = string.Join("\n", replacements.Take(5)) + (replacements.Length > 5 ? $"\n另有 {replacements.Length - 5} 项变更" : "");
            if (MessageBox.Show(this, details + "\n\n将这些替换加入草稿？确认保存前不影响生效配置。",
                "核对替换", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        focusRole = role;
        pendingFocus = draft.Diagram ? "target-" + role + "-" + (role == Role.Pedals ? output : 0) : "role-" + role;
        Stage(next);
    }

    private void Inspector()
    {
        bool compact = draft.Diagram;
        int w = compact ? 624 : 1017;
        var area = Panel(canvas, 1558 - w, 112, w, 601);
        var role = focusRole;
        PitSection(area, compact ? "03" : "02", RoleName(role));
        if (compact) PitAction(area, "返回总览", () => { inspectorOpen = false; wire = null; Rebuild(); }, w - 274, 17, 117, 38);
        var remove = PitAction(area, "取消分配", () => Stage(Work.Assign(role, Source.None)), w - 147, 17, 123, 38);
        remove.IsEnabled = Work[role] != Source.None && !Locked;
        Add(area, new Border { Background = colors.Edge }, 25, 71, w - 50, 1);
        var host = new Canvas();
        Add(area, host, 0, 76, w, 482);
        editControls.Add(host);
        int x = 24;
        foreach (var src in DeviceMap.Supported.Where(d => DeviceMap.Can(d, role)))
        {
            var btn = PitAction(host, DeviceName(src) + (Work.Has(src) ? "" : " · 未添加"), () =>
                LinkInput(new Pin(src), role, role == Role.Pedals ? 1 : 0), x, 7, 170, 42, Work[role] == src);
            btn.IsEnabled = Work.Has(src) && Work[role] != src;
            if (!Work.Has(src))
            {
                btn.ToolTip = "先用右上角「添加设备」登记来源。";
                ToolTipService.SetShowOnDisabled(btn, true);
            }
            x += 182;
        }
        if (role == Role.Dashboard)
        {
            Add(host, Text("手机在底座配对，可显示仪表状态并手动回中。\n不占用 vJoy 轴或键，不替代转向来源。", 16, colors.Muted), 25, 91, w - 50, 109);
            return;
        }
        bool keys = role is Role.Buttons or Role.Auxiliary;
        bool pedals = role == Role.Pedals;
        string note = role switch
        {
            Role.Steering => "外设使用绝对轴。总行程 90–2160°，采集行程在底座。",
            Role.Pedals => "两项可选不同外设。松开应为 0%，数值相反时勾反向。",
            _ => "辅助优先于手柄同号键；轴转按键需按下 % 高于释放 %。"
        };
        var candidates = RoutingDraft.Pins(Work).Where(p => p.Kind == Source.External && p.Supports(Work, role)).ToArray();
        Add(host, Text("自定义外设", 16, Work[role] == Source.External ? colors.Accent : colors.Muted, strong: true), x, 16, w - x - 15, 28);
        Add(host, Text(note, 15, colors.Muted), 24, 67, w - 48, 49);
        if (candidates.Length == 0)
        {
            string assigned = Work[role] switch
            {
                Source.Phone => "手机体感 → X 轴",
                Source.G7 => "G7 Pro 体感 → X 轴",
                Source.Pad when pedals => "手柄 RT → Y 轴     /     手柄 LT → Z 轴",
                Source.Pad => "手柄按键 → vJoy 键 1–14（同号辅助优先）",
                _ => role == Role.Auxiliary ? "当前沿用主按键" : "当前未分配"
            };
            Add(host, Text(assigned, 19, colors.Ink, strong: true), 24, 123, w - 48, 56);
            Add(host, Text("还没有可用的外设输入。\n\n先添加设备并保存，再在底座连接、确认外设身份。" +
                (role == Role.Auxiliary ? "\n使用 LT / RT 需先添加手柄并将踏板分配给外设。" : ""), 16, colors.Muted), 24, 201, w - 48, 174);
            return;
        }
        Add(host, Text("用途 / 输出", 14, colors.Muted), 25, 121, 112, 27);
        Add(host, Text("选择设备与输入", 14, colors.Muted), 144, 121, 250, 27);
        int shift = compact ? 0 : 230;
        Add(host, Text("反向", 14, colors.Muted), w - 193 - shift, 121, 45, 27);
        if (!compact) Add(host, Text("vJoy 输出", 14, colors.Muted), w - 143, 121, 110, 27);
        var stack = new StackPanel();
        var scroll = Scroller(stack);
        Add(host, scroll, 21, 151, w - 42, 275);
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(slotsOffset);
        scroll.ScrollChanged += (_, e) => { if (e.VerticalChange != 0 && scroll.IsLoaded) slotsOffset = e.VerticalOffset; };
        foreach (int target in role == Role.Steering ? new[] { 0 } : Enumerable.Range(1, keys ? 14 : 2))
        {
            var binding = Work.Hardware.Routes.FirstOrDefault(b => b.Role == role && b.Output == target);
            var row = new Canvas { Height = keys ? 64 : 98 };
            stack.Children.Add(row);
            string caption = role == Role.Steering ? "转向 → X" : pedals ? (target == 1 ? "油门 → Y" : "刹车 → Z") : "按键 " + target;
            int y = keys ? 9 : 21;
            Add(row, Text(compact ? caption : caption.Split(" → ")[0], 16, strong: true), 4, y + 9, 109, 27);
            if (!compact)
            {
                Add(row, new Border { Background = colors.Muted }, w - 315, y + 21, 124, 1);
                Add(row, Text("›", 23, colors.Muted), w - 195, y + 3, 30, 37);
                string endpoint = role == Role.Steering ? "X 轴" : pedals ? (target == 1 ? "Y 轴" : "Z 轴") : "键 " + target;
                var port = Text(endpoint, 19, colors.Ink, strong: true, align: TextAlignment.Center);
                port.VerticalAlignment = VerticalAlignment.Center;
                Add(row, new Border { Background = colors.Recess, Child = port, CornerRadius = new CornerRadius(4) }, w - 181, y, 98, 42);
            }
            bool linking = wire is { Kind: Source.External } && wire.Supports(Work, role);
            var input = PitAction(row, linking ? "连接 " + Short(PinName(wire), compact ? 14 : 29) :
                binding == null ? "选择输入   ▾" : Short(PinName(candidates.First(p => p.Device == binding.Device && p.Input == binding.Input)), compact ? 16 : 50) + "  ▾",
                () => { }, 120, y, w - 351 - shift, 43, linking);
            Identify(input, "slot-" + role + "-" + target);
            input.ToolTip = binding == null ? "选择设备和输入" : binding.Device + " / " + binding.Input;
            input.Click += (_, _) =>
            {
                if (linking)
                {
                    try { LinkInput(wire, role, target); }
                    catch (Exception ex) { Banner(ex.Message); }
                }
                else PinMenu(input, candidates, p => LinkInput(p, role, target));
            };
            if (binding != null)
            {
                var pin = candidates.First(p => p.Device == binding.Device && p.Input == binding.Input);
                var rev = new CheckBox { IsChecked = binding.Reverse, IsEnabled = pin.Axis && pin.Device != Link.XInput, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(rev, caption + "反向");
                rev.Click += (_, _) => { pendingFocus = "slot-" + role + "-" + target; Stage(draft.Replace(binding with { Reverse = rev.IsChecked == true })); };
                Add(row, rev, w - 207 - shift, y + 13, 24, 23);
                if (pin.Axis && !pedals)
                    PitAction(row, keys ? "阈值" : "行程", () => AxisOptions(binding), w - 176 - shift, y, 63, 42);
                var drop = PitAction(row, "×", () => Stage(draft.Unwire(role, target)), w - 108 - shift, y, 40, 42);
                AutomationProperties.SetName(drop, "移除" + caption);
            }
            Add(row, new Border { Background = colors.Edge }, 2, row.Height - 1, w - 69, 1);
        }
        Add(host, Text(role == Role.Auxiliary ? "外设踏板可释放手柄 LT / RT 用作换挡。取消额外分配后沿用主按键。" :
            "修改先进入草稿，点「保存分配」核对后生效。", 14, colors.Muted), 24, 434, w - 48, 47);
    }
    private void PinMenu(Button anchor, IEnumerable<Pin> items, Action<Pin> select)
    {
        var popup = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            MaxHeight = 396,
            MaxWidth = 680
        };
        foreach (var group in items.GroupBy(p => p.Device))
        {
            var parent = new MenuItem { Header = group.Key == Link.XInput ? "XInput 手柄" : group.Key.Replace("_", "__") };
            bool nested = items.Select(x => x.Device).Distinct().Count() > 1;
            if (nested) popup.Items.Add(parent);
            foreach (var pin in group)
            {
                var entry = new MenuItem { Header = PinName(pin).Replace("_", "__"), FontSize = 15, Padding = new Thickness(10, 6, 10, 6) };
                entry.Click += (_, _) => { try { select(pin); } catch (Exception ex) { Banner(ex.Message); } };
                if (nested) parent.Items.Add(entry); else popup.Items.Add(entry);
            }
        }
        popup.IsOpen = true;
    }

    private void AxisOptions(Link b)
    {
        bool turn = b.Role == Role.Steering;
        var dialog = Dialog(turn ? "转向总行程" : "轴转按键阈值", 502, 271);
        var body = (Canvas)dialog.Content;
        Add(body, Text(b.Device + " / " + b.Input, 15, colors.Muted), 23, 65, 455, 38);
        var high = Input(turn ? b.Degrees.ToString() : (b.Press * 100).ToString("0.##", CultureInfo.InvariantCulture), "总行程或按下百分比", 6);
        var low = Input((b.Release * 100).ToString("0.##", CultureInfo.InvariantCulture), "释放百分比", 6);
        Add(body, Text(turn ? "总行程 °" : "按下 %", 15), 23, 113, 85);
        Add(body, high, 114, 105, 97, 40);
        if (!turn) { Add(body, Text("释放 %", 15), 246, 113, 79); Add(body, low, 333, 105, 122, 40); }
        Add(body, Text(turn ? "90 至 2160 度" : "0–100%，按下阈值必须高于释放阈值。", 14, colors.Muted), 23, 158, 452, 32);
        PitAction(body, "加入草稿", () =>
        {
            double Read(TextBox box) => double.TryParse(box.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent) ?
                percent / 100 : throw new InvalidOperationException("请输入有效的百分比。");
            var next = turn ? b with { Degrees = int.TryParse(high.Text, out int value) ? value : 0 } : b with { Press = Read(high), Release = Read(low) };
            Stage(draft.Replace(next)); dialog.Close();
        }, 322, 205, 153, 43, true);
        dialog.ShowDialog();
    }
}
