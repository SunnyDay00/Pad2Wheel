using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;
using G7Pro.Extensions;
using Pin = G7Pro.RoutingDraft.Pin;
using Link = G7Pro.Extensions.Binding;

namespace G7Pro;

internal sealed partial class MainWindow
{
    // One node per physical source, with an input picker for devices that supply several axes.
    // Edges are in the gutter only; never cross controls. No external drag payloads accepted.
    private void DrawBoard()
    {
        bool expanded = !inspectorOpen && editingSource == null;
        var board = Panel(canvas, 42, 112, expanded ? 1516 : 872, 601);
        int targetX = expanded ? 539 : 470;
        int gap = targetX - 306;
        board.Background = Brushes.Transparent;
        PitSection(board, "01", "设备 / 输入端");
        Add(board, Text("02", 23, colors.Accent, true, true), targetX, 24, 35, 33);
        Add(board, Text("功能通道", 21, strong: true), targetX + 39, 23, 225, 34);
        if (expanded)
        {
            Add(board, Text("03", 23, colors.Accent, true, true), 1111, 24, 36, 33);
            Add(board, Text("虚拟输出", 21, strong: true), 1150, 23, 206, 34);
        }
        var cancel = PitAction(board, "取消连线", () => { wire = null; Rebuild(); }, 303, 18, 128, 38);
        cancel.Visibility = wire == null ? Visibility.Hidden : Visibility.Visible;
        var routes = RoutingDraft.Sockets;
        var stack = new StackPanel();
        var scroll = Scroller(stack);
        Add(board, scroll, 18, 77, 302, 413);
        var gutter = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
        Add(board, gutter, 306, 77, gap, 426);
        var ghost = new Canvas { IsHitTestVisible = false };
        var locations = new Dictionary<string, int>();
        var dropZones = new List<(Button Button, Role Role, int Slot)>();
        var lines = new List<(string Key, Role Role, int Target, bool Changed)>();
        void Draw(string highlight = null)
        {
            gutter.Children.Clear();
            foreach (var edge in lines.OrderBy(l => l.Key == highlight || highlight == null && l.Role == focusRole))
            {
                if (!locations.TryGetValue(edge.Key, out int center)) continue;
                double start = center - scroll.VerticalOffset;
                int end = edge.Target;
                bool lit = highlight != null ? edge.Key == highlight : edge.Role == focusRole;
                var brush = lit ? colors.Accent : edge.Role == Role.Dashboard ? colors.Ready : colors.Muted;
                var curve = Cable(new Point(0, start), new Point(gap, end), brush, edge.Changed);
                curve.Opacity = lit ? 1 : .5;
                gutter.Children.Add(curve);
                foreach (var (x, y) in new[] { (0d, start), ((double)gap - 8, (double)end) })
                    Add(gutter, new System.Windows.Shapes.Ellipse { Fill = brush }, x, y - 4, 8, 8);
            }
        }
        scroll.ScrollChanged += (_, _) => { if (scroll.IsLoaded) sourceOffset = scroll.VerticalOffset; Draw(); };
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(sourceOffset);
        var pins = RoutingDraft.Pins(Work).ToArray();
        foreach (var group in pins.GroupBy(NodeKey))
        {
            var key = group.Key;
            var list = group.ToArray();
            int center = stack.Children.Count * 86 + 36;
            locations.Add(key, center);
            var source = new Canvas { Height = 86 };
            stack.Children.Add(source);
            Pin pin = sourceSelections.TryGetValue(key, out var existing) && list.Contains(existing) ? existing : list[0];
            bool selectedPin = wire == pin;
            string text = pin.Kind == Source.External ? Short(pin.Device == Link.XInput ? "XInput 手柄" : pin.Device, 20) : DeviceName(pin.Kind);
            var node = PitAction(source, text, () => { }, 0, 0, 277, list.Length > 1 ? 36 : 67);
            Identify(node, "pin-" + key);
            node.Template = SocketFrame;
            node.Background = colors.Recess;
            node.PreviewKeyDown += (_, e) => { if (e.Key == Key.F2) { e.Handled = true; ShowSource(pin); } };
            node.PreviewMouseDoubleClick += (_, e) => { e.Handled = true; ShowSource(pin); };
            node.ToolTip = "点选或拖至目标，F2 编辑  /  " + PinName(pin);
            AutomationProperties.SetName(node, PinName(pin));
            var face = new Canvas { Width = 258, Height = list.Length > 1 ? 32 : 62 };
            var icon = key switch
            {
                "@Phone" => "M7 2H17Q19 2 19 4V20Q19 22 17 22H7Q5 22 5 20V4Q5 2 7 2 M11 18H13",
                "@G7" or "@Pad" => "M9 6H15Q20 4 21 12L22 17Q22 21 18 19L15 16H9L6 19Q2 21 2 17L3 12Q4 4 9 6 M6 11H10 M8 9V13 M15 12H15.5 M17 10H18",
                _ => "M12 21V3L9 6M12 3L15 6M12 17L6 12V9M12 14L18 10V7M5 9H7M17 7H19"
            };
            Add(face, LineIcon(icon, selectedPin ? colors.Accent : colors.Ink), 7, (face.Height - 23) / 2, 23, 23);
            Add(face, Text(text, 16, selectedPin ? colors.Accent : colors.Ink, strong: true), 42, list.Length > 1 ? 4 : 6, 188, 25);
            if (list.Length == 1)
            {
                string description = pin.Kind switch
                {
                    Source.Pad => "扳机 · 按键",
                    Source.G7 => "2.4G 体感",
                    Source.Phone => "转向 · 仪表",
                    _ => pin.Input + (pin.Axis ? " · 轴" : " · 键")
                };
                Add(face, Text(Short(description, 19), 13, colors.Muted), 42, 33, 190, 24);
            }
            Add(face, new System.Windows.Shapes.Ellipse { Fill = selectedPin ? colors.Accent : colors.Muted }, 238, face.Height / 2 - 4, 8, 8);
            node.Content = face;
            node.BorderBrush = selectedPin ? colors.Accent : colors.Edge;
            node.Foreground = selectedPin ? colors.Accent : colors.Ink;
            editControls.Add(node);
            if (list.Length > 1)
            {
                string port = pin.Kind == Source.External ? pin.Input + (pin.Axis ? "  轴" : "  键") : "扳机与按键";
                var choose = PitAction(source, Short(port, 20) + "    ▾", () => { }, 0, 36, 277, 34);
                editControls.Add(choose);
                choose.Click += (_, _) => PinMenu(choose, list, p =>
                {
                    sourceSelections[key] = p;
                    inspectorOpen = false; editingSource = null;
                    wire = p;
                    pendingFocus = "pin-" + key;
                    Rebuild();
                });
            }

            source.MouseEnter += (_, _) => Draw(key);
            source.MouseLeave += (_, _) => Draw();
            node.Click += (_, _) =>
            {
                wire = selectedPin ? null : pin;
                inspectorOpen = false; editingSource = null;
                pendingFocus = "pin-" + key;
                Rebuild();
            };
            // Enter/Space and simple click follow the same path as a completed local drag.
            Point? origin = null;
            bool dragging = false;
            node.PreviewMouseLeftButtonDown += (_, e) => origin = e.GetPosition(board);
            node.PreviewMouseMove += (_, e) =>
            {
                if (origin is not Point p || e.LeftButton != MouseButtonState.Pressed || !node.IsMouseCaptured) return;
                var here = e.GetPosition(board);
                if (!dragging && (here - p).Length < 8) return;
                dragging = true;
                ghost.Children.Clear();
                ghost.Children.Add(Cable(new Point(296, 77 + center - scroll.VerticalOffset), here, colors.Accent, true));
                foreach (var target in dropZones)
                    target.Button.BorderBrush = pin.Supports(Work, target.Role) ? colors.Accent : colors.Edge;
            };
            void ClearDrag()
            {
                origin = null; dragging = false; ghost.Children.Clear();
                foreach (var z in dropZones)
                    z.Button.BorderBrush = (wire != null ? wire.Supports(Work, z.Role) : focusRole == z.Role) ? colors.Accent : colors.Edge;
            }
            node.LostMouseCapture += (_, _) => ClearDrag();
            node.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (!dragging) return;
                e.Handled = true;
                var end = e.GetPosition(board);
                var zone = dropZones.FirstOrDefault(z => new Rect(Canvas.GetLeft(z.Button), Canvas.GetTop(z.Button),
                    z.Button.Width, z.Button.Height).Contains(end));
                ClearDrag();
                node.ReleaseMouseCapture();
                if (zone.Button == null || !pin.Supports(Work, zone.Role)) return;
                try { SelectTarget(pin, zone.Role, zone.Slot); }
                catch (Exception ex) { Banner(ex.Message); }
            };
        }
        if (locations.Count == 0) stack.Children.Add(Text("请先添加设备。\n外设需在底座确认身份。", 16, colors.Muted));
        foreach (var p in Work.Hardware.Ports.Where(p => p.Identity == null))
            stack.Children.Add(Text(PortName(p) + "  ·  待底座识别", 15, colors.Warm));
        var merge = new Canvas { IsHitTestVisible = false };
        if (expanded) Add(board, merge, 0, 0, 1516, 601);
        for (int n = 0; n < routes.Length; n++)
        {
            var (role, slot, label) = routes[n];
            int y = 77 + n * 69;
            var src = Work[role];
            bool changed = routes[n].Changed(draft.Original, Work);
            var bindings = routes[n].Bindings(Work).ToArray();
            string[] origins = routes[n].Origins(Work);
            if (expanded && routes[n].IsOutput && origins.Length != 0)
            {
                var color = role == focusRole ? colors.Accent : colors.Muted;
                var curve = Cable(new Point(targetX + 292, y + 30), new Point(1111, 244), color, changed);
                curve.Opacity = role == focusRole ? 1 : .60;
                merge.Children.Add(curve);
                Add(merge, new System.Windows.Shapes.Ellipse { Fill = color }, targetX + 291, y + 26, 8, 8);
            }
            foreach (var o in origins) lines.Add((o, role, n * 69 + 30, changed));
            bool compatible = wire == null || wire.Supports(Work, role);
            var target = PitAction(board, label, () => SelectTarget(wire, role, slot), targetX, y, 292, 60);
            target.Template = SocketFrame;
            target.Background = colors.Recess;
            target.PreviewMouseDoubleClick += (_, e) => { e.Handled = true; PickRole(role); };
            dropZones.Add((target, role, slot));
            target.IsEnabled = compatible;

            target.BorderBrush = (wire != null ? compatible : focusRole == role) ? colors.Accent : colors.Edge;
            Identify(target, "target-" + role + "-" + slot);
            var panel = new Canvas { Width = 274, Height = 56 };
            target.Content = panel;
            Add(panel, Text(label, 16, role == Role.Dashboard ? colors.Ready : colors.Ink, strong: true), 6, 4, 145, 25);
            var status = Text("", 13, colors.Muted, align: TextAlignment.Right);
            roleStatus.Add((role, status));
            Add(panel, status, 133, 6, 128, 23);
            string origin = src == Source.External ? string.Join("   ", bindings.Select(b => b.Device + " / " + b.Input + (b.Reverse ? " 反向" : "") +
                (role is Role.Buttons or Role.Auxiliary ? " → 键 " + b.Output : ""))) :
                src == Source.None ? role == Role.Auxiliary ? "沿用主按键" : "未分配" : DeviceName(src) +
                (role == Role.Pedals ? slot == 1 ? " / RT" : " / LT" : "");
            if (src == Source.None) target.Background = colors.Panel;
            if (origin == "") origin = "待连线";
            target.ToolTip = origin;
            AutomationProperties.SetName(target, label + "：" + origin);
            Add(panel, Text((changed ? "草稿 · " : "") + Short(origin, 23), 13, changed ? colors.Warm : colors.Muted), 6, 30, 262, 23);
        }
        Draw();
        if (expanded)
        {
            var output = PitAction(board, "虚拟方向盘", ShowOutputs, 1111, 152, 332, 184);
            output.Template = SocketFrame;
            output.Background = colors.Recess;
            output.BorderBrush = colors.Edge;
            var face = new Canvas { Width = 315, Height = 177 };
            output.Content = face;
            AutomationProperties.SetName(output, "打开生效中的 vJoy 轴键");
            Add(face, new Viewbox { Child = new WheelIcon(colors.Accent) { Width = 21, Height = 21 } }, 135, 18, 45, 45);
            Add(face, Text("虚拟方向盘", 21, strong: true, align: TextAlignment.Center), 0, 72, 315, 32);
            Add(face, Text("vJoy  /  设备 1", 17, colors.Ready, align: TextAlignment.Center), 0, 107, 315, 27);
            Add(face, Text("查看生效中的轴键  ›", 14, colors.Muted, align: TextAlignment.Center), 0, 140, 315, 27);
            Add(board, Text(draft.Error != null ? "踏板未接齐，不能保存。" :
                Work.CanStart ? "只显示分配关系，不代表正在输出。" : "缺少转向，暂不能启动。",
                15, Work.CanStart ? colors.Muted : colors.Warm, align: TextAlignment.Center), 1084, 357, 384, 52);
            Add(board, new Border { Background = colors.Edge }, targetX + 308, 450, 588, 1);
            Add(board, Text("显示分支  /  不占 vJoy 轴或按键", 15, colors.Ready), targetX + 307, 463, 536, 33);
        }
        Add(board, ghost, 0, 0, board.Width, 601);
        Add(board, Text("双击来源查看用途。手柄扳机成对分配，外设油门和刹车可分别选择。", 14, colors.Muted), 25, 548, 822, 33);
        Add(board, Text(wire == null ? "点击两端或拖动来源到通道。点通道编辑；虚线为草稿。" :
            "选中：" + Short(PinName(wire), 34) + "  →  选择亮起的通道", 15, wire == null ? colors.Muted : colors.Accent), 25, 514, 822, 34);
    }

    private void SelectTarget(Pin pin, Role role, int slot)
    {
        if (pin == null) { PickRole(role); return; }
        inspectorOpen = false; editingSource = null;
        if (Locked || !pin.Supports(Work, role)) throw new InvalidOperationException("请先停止运行，选择兼容通道。");
        if (pin.Kind == Source.External && role is Role.Buttons or Role.Auxiliary)
        {
            focusRole = role;
            inspectorOpen = true;
            slotsOffset = 0;
            wire = pin;
            pendingFocus = "slot-" + role + "-1";
            Rebuild();
            return;
        }
        LinkInput(pin, role, slot);
    }
    private static System.Windows.Shapes.Path Cable(Point a, Point b, Brush color, bool dotted)
    {
        var geometry = new StreamGeometry();
        using (var p = geometry.Open())
        {
            p.BeginFigure(a, false, false);
            double offset = (b.X - a.X) * .46;
            p.BezierTo(new Point(a.X + offset, a.Y), new Point(b.X - offset, b.Y), b, true, false);
        }
        geometry.Freeze();
        return new System.Windows.Shapes.Path
        {
            Data = geometry,
            Stroke = color,
            StrokeThickness = 2,
            StrokeDashArray = dotted ? new DoubleCollection { 4, 3 } : null,
            IsHitTestVisible = false
        };
    }
}
