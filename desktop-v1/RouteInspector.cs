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
    private string PinName(Pin p) => p.IsMatrix ? "MatrixGyro · " + MatrixHub.AxisName(p.Input) : p.Controller != null ? p.Controller.Label :
        p.Kind != Source.External ? DeviceName(p.Kind) :
        (p.Device == Link.XInput ? "XInput" : p.Device) + " / " + p.Input + (p.Axis ? " · 轴" : " · 键");

    private void AddMatrixToDraft()
    {
        if (page != "devices") Navigate("devices");
        sourceOffset = 0;
        focusRole = Role.Steering;
        pendingFocus = draft.Diagram ? "pin-MatrixGyro" : "source-matrix";
        Stage(MatrixHub.Register(Work));
        historyCue = "已添加 MatrixGyro，可选择转向并保存";
    }

    private void AssignMatrixSteering()
    {
        if (page != "devices") Navigate("devices");
        sourceOffset = 0;
        if (MatrixHub.Steering(Work)) { PickRole(Role.Steering); return; }
        var prior = MatrixHub.Selected(draft.Original)?.Input;
        var input = MatrixHub.Mount(Work) != null ? MatrixHub.Mixed :
            prior is "X" or "Y" or "Z" ? prior : MatrixHub.DefaultAxis;
        LinkInput(Pin.Matrix(input), Role.Steering, 0);
    }

    private void LinkInput(Pin pin, Role role, int output, bool fromBoard = false, bool? matrixReverse = null)
    {
        var next = draft.Connect(pin, role, output);
        if (pin.IsMatrix && matrixReverse.HasValue) next = MatrixHub.Steer(next, pin.Input, matrixReverse);
        string[] replacements = pin.IsMatrix && MatrixHub.Steering(Work) ? [] : RoutingDraft.Replaced(Work, next);
        if (pin.Controller != null && Work.UsesPad && Work.SelectedPad != next.SelectedPad)
            replacements = ["全部手柄通道将切换至 " + next.PadName, ..replacements];
        if (replacements.Length > 0)
        {
            if (verifying && !IsVisible) throw new InvalidOperationException("静态验收不应覆盖已有线路。");
            var review = Dialog("确认替换来源", 628, 389);
            var box = (Canvas)review.Content;
            Add(box, Text("以下现有分配将被替换，仅加入草稿，保存前不影响输出。", 16), 24, 74, 572, 44);
            var effects = new StackPanel();
            foreach (var item in replacements)
            {
                var change = Text(item, 15, colors.Warm);
                change.Margin = new Thickness(0, 3, 0, 8);
                effects.Children.Add(change);
            }
            Add(box, Scroller(effects), 24, 123, 577, 174);
            Identify(PitAction(box, "取消", review.Close, 308, 318, 123, 43), "cancel-replace");
            Identify(PitAction(box, "替换到草稿", () => review.DialogResult = true, 445, 318, 157, 43, true), "confirm-replace");
            if (verifying) { review.Owner = this; review.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            if (review.ShowDialog() != true) return;
        }
        // Keep an open channel inspector in place during a drag; only the
        // selected role changes. Source inspection hands off to the destination.
        if (fromBoard && editingSource != null) { inspectorOpen = true; editingSource = null; }
        if (focusRole != role) slotsOffset = 0;
        focusRole = role;
        pendingFocus = draft.Diagram ? "target-" + role + "-" + (role == Role.Pedals ? output : 0) : "role-" + role;
        Stage(next);
        if (pin.IsMatrix && draft.Dirty) historyCue = $"开发板 {MatrixHub.AxisName(pin.Input)} → vJoy X，请保存分配";
    }

    private void Inspector()
    {
        bool compact = draft.Diagram;
        int w = compact ? 624 : 1017;
        var area = Panel(canvas, 1558 - w, 112, w, 601);
        var role = focusRole;
        StretchPanel(area);
        PitSection(area, compact ? "03" : "02", RoleName(role));
        if (compact) PitAction(area, "返回总览", () => { inspectorOpen = false; wire = null; Rebuild(); }, w - 274, 17, 117, 38);
        var remove = PitAction(area, "取消分配", () =>
        {
            if (role == Role.Pedals && Work.Hardware.Triggers &&
                MessageBox.Show(this, "移除踏板也会断开 LT / RT 的辅助绑定。只改草稿，继续？", "取消分配",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Stage(Work.Assign(role, Source.None));
        }, w - 147, 17, 123, 38);
        remove.IsEnabled = Work[role] != Source.None;
        Add(area, new Border { Background = colors.Edge }, 25, 71, w - 50, 1);
        var host = new Canvas();
        Add(area, host, 0, 76, w, 482);
        Grow(host);
        int x = 24;
        var sources = visiblePins.Where(p => p.Kind != Source.External && p.Supports(Work, role)).GroupBy(p => p.Kind).ToArray();
        bool steering = role == Role.Steering;
        bool matrixAssigned = role == Role.Steering && MatrixHub.Steering(Work);
        int width = Math.Min(215, (w - 36) / Math.Max(1, sources.Length + (steering ? 1 : 0)) - 12);
        Button Choice(string title, Action choose, bool active)
        {
            var btn = PitAction(host, (active ? "✓  " : "") + title, choose, x, 7, width, 42);
            if (active)
            {
                btn.Background = colors.Recess;
                btn.Foreground = btn.BorderBrush = colors.Accent;
            }
            x += width + 12;
            return btn;
        }
        if (steering)
        {
            var btn = Choice(HasBoard ? "开发板转向" : "＋ 开发板转向", AssignMatrixSteering, matrixAssigned);
            btn.ToolTip = "MatrixGyro · 只设置转向，保留油刹和按键。离线也可分配。";
            Identify(btn, "source-matrix");
            Identify(PitAction(host, "开发板设置", () => OpenMatrix(), w - 166, 59, 142, 40), "matrix-connection");
        }
        foreach (var group in sources)
        {
            var src = group.Key;
            var first = group.First();
            bool multiple = group.Count() > 1;
            string title = src == Source.Pad ? role == Role.Steering ? "手柄左摇杆" : "游戏手柄" : DeviceName(src);
            if (multiple) title += "  ▾";
            else if (!PinOnline(first)) title += " · 离线";
            void Select(Pin input) => LinkInput(input, role, role == Role.Pedals ? 1 : 0);
            var btn = Choice(title, () => { }, Work[role] == src);
            if (width < 150) btn.FontSize = 13;
            btn.Click += (_, _) =>
            {
                try { if (multiple) PinMenu(btn, group, Select); else Select(first); }
                catch (Exception error) { Banner(error.Message); }
            };
            Identify(btn, "source-" + src);
            btn.ToolTip = string.Join("\n", group.Select(p => PinName(p) + " · " + PinStatus(p)));
        }
        if (role == Role.Dashboard)
        {
            Add(host, Text(sources.Length > 0 ? "仪表盘可显示驾驶状态并手动回中，不占用 vJoy 轴或键。" :
                "尚未添加仪表。可通过「添加设备 → 手动配置」设置配对。", 16, colors.Muted), 25, 91, w - 50, 80);
            PitAction(host, "＋  添加设备", () => ScanDevices(role), 25, 178, 159, 42);
            return;
        }
        bool keys = role is Role.Buttons or Role.Auxiliary;
        bool pedals = role == Role.Pedals;
        string note = role switch
        {
            Role.Steering when HasBoard => "MatrixGyro · " + BoardStatus,
            Role.Steering => "点「＋ 开发板转向」直接分配，保留油刹和按键。",
            Role.Pedals => "两项可选不同外设。松开应为 0%，数值相反时勾反向。",
            _ => "辅助优先于手柄同号键；轴转按键需按下 % 高于释放 %。"
        };
        var candidates = visiblePins.Where(p => p.Kind == Source.External && p.Supports(Work, role)).ToArray();
        if (x == 24) Add(host, Text(candidates.Length > 0 ? "在下方选择设备与输入" : "尚未添加适用的输入",
            16, colors.Muted), 24, 17, w - 48, 30);
        Add(host, Text(note, 15, colors.Muted), 24, 67, w - (steering ? 205 : 48), 49);
        int extra = 0;
        if (steering && HasBoard)
        {
            extra = 61;
            var selected = MatrixHub.Selected(Work);
            Add(host, Text("开发板输入轴", 15, strong: true), 24, 124, 111, 28);
            int left = compact ? 131 : 144;
            bool learned = MatrixHub.Mount(Work) != null;
            var mix = Option(learned ? "三轴合成" : "学习转轴", () =>
            {
                if (learned) LinkInput(Pin.Mixed, Role.Steering, 0);
                else LearnMount();
            }, selected?.Input == MatrixHub.Mixed);
            Identify(mix, "matrix-axis-mixed");
            Add(host, mix, left, 114, 100, 41);
            left += 109;
            foreach (var axis in Pin.MatrixAxes)
            {
                bool active = selected?.Input == axis.Input;
                var pick = Option(axis.Input + " 轴", () => LinkInput(axis, Role.Steering, 0), active);
                pick.FontSize = 15;
                Identify(pick, "matrix-axis-" + axis.Input);
                Add(host, pick, left, 114, compact ? 60 : 74, 41);
                left += compact ? 67 : 84;
            }
            Add(host, Text(compact ? "→  vJoy X" : "→  vJoy X · 转向", 15, colors.Muted), left + 8, 124, w - left - 31, 28);
        }
        if (candidates.Length == 0 && Work[role] != Source.External)
        {
            string assigned = Work[role] switch
            {
                Source.Phone => "手机体感 → X 轴",
                Source.G7 => "G7 Pro 体感 → X 轴",
                Source.Pad when role == Role.Steering => "手柄左摇杆 → X 轴",
                Source.Pad when pedals => "手柄 RT → Y 轴     /     手柄 LT → Z 轴",
                Source.Pad => "手柄按键 → vJoy 键 1–14（同号辅助优先）",
                _ => role == Role.Auxiliary ? AuxiliarySummary(Work) : "当前未分配"
            };
            if (Offline(role)) assigned += "  ·  已离线";
            var path = Panel(host, 24, 127, w - 48, 147, darkInset: true);
            AnchorY((FrameworkElement)path.Parent, .25);
            Add(path, Symbol(role, colors.Accent), 24, 46, 54, 54);
            Add(path, Text("当前分配", 14, colors.Muted), 96, 38, w - 179, 24);
            Add(path, Text(assigned, 19, colors.Ink, strong: true), 96, 70, w - 178, 51);
            var help = Text(role == Role.Auxiliary ? "使用 LT / RT 换挡，需先登记手柄并使用外设踏板。" :
                "选择输入后，点「保存分配」核对并生效。", 15, colors.Muted);
            Add(host, help, 24, 314, w - 239, 72);
            PitAction(host, "＋  添加设备", () => ScanDevices(role), w - 186, 303, 159, 42);
            Lower(host, 300, .5);
            return;
        }
        Add(host, Text("用途 / 输出", 14, colors.Muted), 25, 121 + extra, 112, 27);
        Add(host, Text("选择设备与输入", 14, colors.Muted), 144, 121 + extra, 250, 27);
        int shift = compact ? 0 : 230;
        Add(host, Text("反向", 14, colors.Muted), w - 193 - shift, 121 + extra, 45, 27);
        if (!compact) Add(host, Text("vJoy 输出", 14, colors.Muted), w - 143, 121 + extra, 110, 27);
        var stack = new StackPanel();
        var scroll = Scroller(stack);
        Add(host, scroll, 21, 151 + extra, w - 42, 275 - extra);
        Grow(scroll);
        double offset = slotsOffset;
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(offset);
        scroll.ScrollChanged += (_, e) => { if (e.VerticalChange != 0 && scroll.IsLoaded) slotsOffset = e.VerticalOffset; };
        foreach (int target in role == Role.Steering ? new[] { 0 } : Enumerable.Range(1, keys ? 14 : 2))
        {
            var binding = Work.Hardware.Routes.FirstOrDefault(b => b.Role == role && b.Output == target);
            var row = new Canvas { Height = keys ? 64 : 98 };
            stack.Children.Add(row);
            string caption = role == Role.Steering ? "转向 → vJoy X" : pedals ? (target == 1 ? "油门 → Y" : "刹车 → Z") : "按键 " + target;
            int y = keys ? 9 : 21;
            Add(row, Text(compact ? caption : caption.Split(" → ")[0], 16, strong: true), 4, y + 9, 109, 27);
            if (!compact)
            {
                Add(row, new Border { Background = colors.Muted }, w - 315, y + 21, 124, 1);
                Add(row, Text("›", 23, colors.Muted), w - 195, y + 3, 30, 37);
                string endpoint = role == Role.Steering ? "vJoy X" : pedals ? (target == 1 ? "Y 轴" : "Z 轴") : "键 " + target;
                var port = Text(endpoint, 19, colors.Ink, strong: true, align: TextAlignment.Center);
                port.VerticalAlignment = VerticalAlignment.Center;
                Add(row, new Border { Background = colors.Recess, Child = port, CornerRadius = new CornerRadius(4) }, w - 181, y, 98, 42);
            }
            bool linking = wire is { Kind: Source.External } && wire.Supports(Work, role);
            var pin = binding == null ? null : candidates.FirstOrDefault(p => p.Device == binding.Device && p.Input == binding.Input);
            var input = PitAction(row, linking ? "连接 " + Short(PinName(wire), compact ? 14 : 29) :
                binding == null ? "选择输入   ▾" : pin == null ? Short(binding.Device, 18) + " · 暂不可用" :
                Short(PinName(pin), compact ? 16 : 50) + (pin.IsMatrix || PinOnline(pin) ? "" : " · 离线") + "  ▾",
                () => { }, 120, y, w - 351 - shift, 43, linking);
            Identify(input, "slot-" + role + "-" + target);
            input.IsEnabled = linking ? wire.Available(Work, role, target) : candidates.Length > 0;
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
                var rev = new CheckBox { Template = ChecklistFrame, BorderBrush = colors.Muted, Foreground = colors.Accent, Background = colors.Recess, IsChecked = binding.Reverse, IsEnabled = pin?.Axis == true && pin.Device != Link.XInput, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(rev, caption + "反向");
                rev.Click += (_, _) => { pendingFocus = "slot-" + role + "-" + target; Stage(draft.Replace(binding with { Reverse = rev.IsChecked == true })); };
                Add(row, rev, w - 207 - shift, y + 13, 24, 23);
                if (pin?.Axis == true && !pedals)
                    PitAction(row, keys ? "阈值" : "行程", () => AxisOptions(binding), w - 176 - shift, y, 63, 42);
                var drop = PitAction(row, "×", () => Stage(draft.Unwire(role, target)), w - 108 - shift, y, 40, 42);
                drop.ToolTip = "移除" + caption + "分配";
                AutomationProperties.SetName(drop, "移除" + caption);
            }
            Add(row, new Border { Background = colors.Edge }, 2, row.Height - 1, w - 69, 1);
        }
        Add(host, Text(role == Role.Auxiliary ? "外设踏板可释放手柄 LT / RT 用作换挡。取消额外分配后沿用主按键。" :
            "修改先进入草稿，点「保存分配」核对后生效。", 14, colors.Muted), 24, 434, w - 48, 47);
        Lower(host, 434);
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
        AttachStyles(popup, colors);
        popup.Background = colors.Panel;
        popup.Foreground = colors.Ink;
        popup.BorderBrush = colors.Edge;
        foreach (var group in items.GroupBy(p => p.Device))
        {
            var parent = new MenuItem { Header = group.Key == Link.XInput ? "XInput 手柄" : group.Key.Replace("_", "__") };
            bool nested = items.Select(x => x.Device).Distinct().Count() > 1;
            if (nested) popup.Items.Add(parent);
            foreach (var pin in group)
            {
                var entry = new MenuItem { Header = PinName(pin).Replace("_", "__") + "  ·  " + PinStatus(pin), FontSize = 15, Padding = new Thickness(10, 6, 10, 6) };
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
