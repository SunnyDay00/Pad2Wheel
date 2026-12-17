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
        StretchPanel(board);
        int targetX = expanded ? 539 : 470;
        var hint = Text(wire == null ? "从设备右侧圆点拖至通道，或依次点击两端。虚线表示草稿。" :
            "已选：" + Short(PinName(wire), 34) + "   →   请选择高亮的通道", 15, wire == null ? colors.Muted : colors.Accent);
        int gap = targetX - 270;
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
        if (!HasBoard && wire == null)
            Identify(PitAction(board, "＋ 添加开发板", AddMatrixToDraft, 296, 18, 148, 38), "wire-add-matrix");
        var routes = RoutingDraft.Sockets;
        var stack = new StackPanel();
        var scroll = Scroller(stack);
        Add(board, scroll, 18, 77, 302, 413);
        Grow(scroll);
        var gutter = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
        Add(board, gutter, 270, 77, gap, 413);
        Grow(gutter);
        var ghost = new Canvas { IsHitTestVisible = false };
        Identify(ghost, "cable-preview");
        var locations = new Dictionary<string, int>();
        var dropZones = new List<(Button Button, Role Role, int Slot)>();
        var lines = new List<(string Key, Role Role, int Target, bool Changed)>();
        double vertical = 0;
        void Draw(string highlight = null)
        {
            gutter.Children.Clear();
            foreach (var edge in lines.OrderBy(l => l.Key == highlight || highlight == null && l.Role == focusRole))
            {
                if (!locations.TryGetValue(edge.Key, out int center)) continue;
                double start = center - scroll.VerticalOffset;
                double end = edge.Target + vertical * ((edge.Target - 30) / 69.0 + .25) / 6;
                bool lit = highlight != null ? edge.Key == highlight : edge.Role == focusRole;
                var brush = lit ? colors.Accent : edge.Role == Role.Dashboard ? colors.Ready : colors.Muted;
                var curve = Cable(new Point(0, start), new Point(gap, end), brush, edge.Changed);
                curve.Opacity = lit ? 1 : .5;
                gutter.Children.Add(curve);
                foreach (var (x, y) in new[] { (0d, start), ((double)gap - 8, (double)end) })
                    Add(gutter, new System.Windows.Shapes.Ellipse { Fill = brush }, x, y - 4, 8, 8);
            }
        }
        double restoreOffset = sourceOffset;
        scroll.ScrollChanged += (_, _) => { if (scroll.IsLoaded) sourceOffset = scroll.VerticalOffset; Draw(); };
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(restoreOffset);
        foreach (var group in visiblePins.GroupBy(NodeKey))
        {
            var key = group.Key;
            var list = group.ToArray();
            int center = stack.Children.Count * 86 + (list.Length > 1 ? 18 : 34);
            locations.Add(key, center);
            var source = new Canvas { Height = 86 };
            stack.Children.Add(source);
            Pin pin = sourceSelections.TryGetValue(key, out var existing) && list.Contains(existing) ? existing : list[0];
            if (pin.IsMatrix)
                pin = wire?.IsMatrix == true ? wire : Pin.Matrix(MatrixHub.Selected(Work)?.Input ??
                    (MatrixHub.Mount(Work) == null ? MatrixHub.DefaultAxis : MatrixHub.Mixed));
            bool selectedPin = wire == pin;
            string text = Short(key == "@Pad" ? Work.PadName : pin.IsMatrix ? "MatrixGyro 开发板" :
                pin.Kind == Source.External ? pin.Device : PinName(pin), 20);
            var node = PitAction(source, text, () => { }, 0, 0, 277, list.Length > 1 ? 36 : 67);
            Identify(node, "pin-" + key);
            node.Template = SocketFrame;
            node.Background = colors.Recess;
            node.PreviewKeyDown += (_, e) => { if (e.Key == Key.F2) { e.Handled = true; ShowSource(pin); } };

            node.ToolTip = PinName(pin) + " · " + PinStatus(pin) + "  /  点选或拖至目标，F2 编辑";
            AutomationProperties.SetName(node, PinName(pin) + " · " + PinStatus(pin));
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
                    Source.External when pin.IsMatrix => "体感转向",
                    Source.Pad => "左摇杆 · 扳机 · 按键",
                    Source.G7 => "2.4G 体感",
                    Source.Phone => "转向 · 仪表",
                    _ => pin.Input + (pin.Axis ? " · 轴" : " · 键")
                };
                Add(face, Text(PinStatus(pin) + " · " + Short(description, 16), 13, PinOnline(pin) ? colors.Muted : colors.Warm), 42, 33, 190, 24);
            }
            var port = new System.Windows.Shapes.Ellipse { Fill = selectedPin ? colors.Accent : colors.Panel, Stroke = colors.Accent, StrokeThickness = 2.5 };
            Add(face, port, 235, face.Height / 2 - 8, 16, 16);
            Identify(port, "port-" + key);
            port.Cursor = Cursors.Cross;
            node.Content = face;
            node.BorderBrush = selectedPin ? colors.Accent : colors.Edge;
            node.Foreground = selectedPin ? colors.Accent : colors.Ink;

            if (list.Length > 1)
            {
                string portName = pin.IsMatrix ? MatrixHub.AxisName(pin.Input) :
                    pin.Kind == Source.External ? pin.Input + (pin.Axis ? "  轴" : "  键") : "左摇杆、扳机与按键";
                var choose = PitAction(source, PinStatus(pin) + " · " + Short(portName, 16) + "    ▾", () => { }, 0, 36, 277, 34);
                if (pin.IsMatrix) Identify(choose, "wire-matrix-axis");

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
            void Select()
            {
                wire = selectedPin ? null : pin;
                inspectorOpen = false; editingSource = null;
                pendingFocus = "pin-" + key;
                Rebuild();
            }
            node.Click += (_, _) => Select();
            WirePointer(board, ghost, node, port, pin, dropZones, Select, hint);
        }
        foreach (var p in Work.Hardware.Ports.Where(p => p.Identity == null && !IsMatrixPort(p)))
        {
            var pending = Action(PortName(p) + (livePorts.Contains(p) ? " · 在线" : " · 离线") + " · 待识别  ›", PortsPanel);
            pending.Height = 56;
            pending.Margin = new Thickness(0, 0, 14, 12);
            pending.ToolTip = "尚未读取轴和按键。MatrixGyro 请在开发板面板中连接串口。";
            stack.Children.Add(pending);
        }
        if (stack.Children.Count == 0) stack.Children.Add(Text("请先添加设备。离线也可以连线。", 16, colors.Muted));
        var merge = new Canvas { IsHitTestVisible = false };
        if (expanded) { Add(board, merge, 0, 0, 1516, 601); Grow(merge); }
        reflow += extra => { vertical = extra; Draw(); };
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
                // Leave a straight section behind the visible disconnect control.
                int join = targetX + (wire == null ? 404 : 292);
                var stub = Cable(new Point(targetX + 292, y + 30), new Point(join, y + 30), color, changed);
                var curve = Cable(new Point(join, y + 30), new Point(1111, 244), color, changed);
                stub.Opacity = role == focusRole ? 1 : .60;
                merge.Children.Add(stub);
                curve.Opacity = role == focusRole ? 1 : .60;
                merge.Children.Add(curve);
                double weight = (n + .25) / 6;
                reflow += extra =>
                {
                    var joint = new Point(join, y + 30 + weight * extra);
                    stub.Data = Curve(new Point(targetX + 292, joint.Y), joint);
                    curve.Data = Curve(joint, new Point(1111, 244 + .4 * extra));
                };
            }
            foreach (var o in origins) lines.Add((o, role, n * 69 + 30, changed));
            bool compatible = wire == null || wire.Available(Work, role, slot);
            var target = PitAction(board, label, () => SelectTarget(wire, role, slot), targetX, y, 292, 60);
            AnchorY(target, (n + .25) / 6);
            target.Template = SocketFrame;
            target.Background = colors.Recess;
            target.PreviewMouseDoubleClick += (_, e) => { e.Handled = true; PickRole(role); };
            dropZones.Add((target, role, slot));
            target.IsEnabled = compatible;
            if (!compatible) ToolTipService.SetShowOnDisabled(target, true);
            if (origins.Length > 0 && wire == null)
            {
                var multi = bindings.Length > 1;
                string labelText = multi ? "逐键编辑" : role == Role.Pedals && Work.Pedals == Source.Pad ? "断开双扳机" : "断开";
                var unlink = PitAction(board, labelText, () => RemoveCable(role, slot), targetX + 300, y + 12, 94, 36);
                unlink.Background = colors.Panel;
                unlink.ToolTip = multi ? "在详情选择要断开的键" : labelText + "  /  Delete";
                Identify(unlink, "unlink-" + role + "-" + slot);
                AnchorY(unlink, (n + .25) / 6);
                target.PreviewKeyDown += (_, e) => { if (e.Key == Key.Delete) { e.Handled = true; RemoveCable(role, slot); } };
            }

            target.BorderBrush = (wire != null ? compatible : focusRole == role) ? colors.Accent : colors.Edge;
            Identify(target, "target-" + role + "-" + slot);
            var panel = new Canvas { Width = 274, Height = 56 };
            target.Content = panel;
            Add(panel, new System.Windows.Shapes.Ellipse { Fill = origins.Length == 0 ? colors.Panel : colors.Accent, Stroke = compatible ? colors.Accent : colors.Muted, StrokeThickness = 2 }, -15, 21, 14, 14);
            Add(panel, Text(label, 16, role == Role.Dashboard ? colors.Ready : colors.Ink, strong: true), 8, 4, 123, 25);
            var status = Text("", 13, colors.Muted, align: TextAlignment.Right);
            roleStatus.Add((role, status, changed, role == Role.Pedals && draft.Error != null && origins.Length == 0));
            if (beforeEdit != null && routes[n].Changed(beforeEdit, Work)) CueRoute(panel, -21, 15, 26, 26, true);
            Add(panel, status, 133, 6, 128, 23);
            string origin = src == Source.External ? string.Join("   ", bindings.Select(b => b.Device + " / " +
                (b.Device == MatrixHub.Identity.Id ? MatrixHub.AxisName(b.Input) : b.Input) + (b.Reverse ? " 反向" : "") +
                (role is Role.Buttons or Role.Auxiliary ? " → 键 " + b.Output : ""))) :
                src == Source.None ? role == Role.Auxiliary ? AuxiliarySummary(Work) : "未分配" : DeviceName(src) +
                (role == Role.Pedals ? slot == 1 ? " / RT" : " / LT" : "");
            if (src == Source.None) target.Background = colors.Panel;
            if (origin == "") origin = role == Role.Pedals ? "请从左侧拖入一个轴" : "待连线";
            target.ToolTip = compatible ? origin : wire.Supports(Work, role) ? "已分配，请先断开旧线" : "输入与通道不兼容";
            AutomationProperties.SetName(target, label + "：" + origin);
            Add(panel, Text(Short(origin, 23), 13, colors.Muted), 6, 30, 262, 23);
        }
        Draw();
        if (expanded)
        {
            var output = PitAction(board, "虚拟方向盘", ShowOutputs, 1111, 152, 332, 184);
            AnchorY(output, .4);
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
            AnchorY((FrameworkElement)board.Children[board.Children.Count - 1], .4);
            Add(board, new Border { Background = colors.Edge }, targetX + 408, 450, 485, 1);
            Add(board, Text("显示分支  /  不占 vJoy 轴或按键", 15, colors.Ready), targetX + 407, 463, 432, 33);
        }
        Add(board, ghost, 0, 0, ((CutPanel)board.Parent).Width, 601);
        Grow(ghost);
        Add(board, Text("双击来源查看用途。手柄扳机成对分配，外设油门和刹车可分别选择。", 14, colors.Muted), 25, 548, 822, 33);
        Add(board, hint, 25, 514, 822, 34);
        AnchorY(hint);
        AnchorY((FrameworkElement)board.Children[board.Children.Count - 2]);
        if (expanded)
            foreach (FrameworkElement leaf in board.Children.OfType<FrameworkElement>().Where(c => Canvas.GetLeft(c) > 940 && Canvas.GetTop(c) >= 450))
                AnchorY(leaf, 5.25 / 6);
    }

    private void SelectTarget(Pin pin, Role role, int slot)
    {
        if (pin == null) { PickRole(role); return; }
        if (!pin.Available(Work, role, slot)) throw new InvalidOperationException("请选择兼容通道。");
        if (pin.Kind == Source.External && role is Role.Buttons or Role.Auxiliary)
        {
            focusRole = role;
            editingSource = null;
            inspectorOpen = true;
            slotsOffset = 0;
            wire = pin;
            pendingFocus = "slot-" + role + "-1";
            Rebuild();
            return;
        }
        LinkInput(pin, role, slot, fromBoard: true);
    }
    private static StreamGeometry Curve(Point a, Point b)
    {
        var geometry = new StreamGeometry();
        using (var p = geometry.Open())
        {
            p.BeginFigure(a, false, false);
            double offset = (b.X - a.X) * .46;
            p.BezierTo(new Point(a.X + offset, a.Y), new Point(b.X - offset, b.Y), b, true, false);
        }
        geometry.Freeze();
        return geometry;
    }
    private static System.Windows.Shapes.Path Cable(Point a, Point b, Brush color, bool dotted)
    {
        return new System.Windows.Shapes.Path
        {
            Data = Curve(a, b),
            Stroke = color,
            StrokeThickness = 2,
            StrokeDashArray = dotted ? new DoubleCollection { 4, 3 } : null,
            IsHitTestVisible = false
        };
    }
}
