using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private readonly Dictionary<Role, TextBlock> pitLabels = [];
    private TextBlock pitState, sessionCaption;
    private void PitTitle(string number, string name, string caption)
    {
        var pit = Text("PIT", 42, colors.Ink, true, true);
        pit.FontStyle = FontStyles.Italic;
        var code = Text(number, 42, colors.Accent, true, true);
        code.FontStyle = FontStyles.Italic;
        Add(canvas, pit, 42, 28, 76, 56);
        Add(canvas, code, 116, 28, 62, 56);
        Add(canvas, new Border { Background = colors.Edge }, 188, 32, 1, 47);
        Add(canvas, Text(name, 22, strong: true), 210, 23, 555, 33);
        sessionCaption = Text(caption, 15, colors.Muted);
        Add(canvas, sessionCaption, 210, 59, 645, 29);
    }

    private void PitSection(Canvas host, string number, string name)
    {
        Add(host, Text(number, 23, colors.Accent, true, true), 27, 24, 36, 33);
        Add(host, Text(name, 21, strong: true), 65, 23, 324, 34);
    }

    private static ScrollViewer Scroller(FrameworkElement child) => new()
    {
        Content = child,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        CanContentScroll = false
    };

    private Button PitAction(Canvas host, string caption, Action handler, int x, int y, int w, int h = 44, bool primary = false)
    {
        var b = Action(caption, handler, primary);
        b.FontSize = 15;
        Add(host, b, x, y, w, h);
        return b;
    }

    private static FrameworkElement LineIcon(string data, Brush brush) => new System.Windows.Shapes.Path
    {
        Data = Geometry.Parse(data),
        Stroke = brush,
        StrokeThickness = 1.8,
        Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Width = 24,
        Height = 24
    };

    private FrameworkElement Symbol(Role role, Brush brush)
    {
        string data = role switch
        {
            Role.Pedals => "M3 20L6 6H12L9 20Z M14 20L17 3H22L19 20Z M7 9H9 M6 12H8 M5 15H7 M18 7H19 M17 11H18",
            Role.Buttons => "M10 5A2 2 0 1 0 14 5A2 2 0 1 0 10 5 M10 19A2 2 0 1 0 14 19A2 2 0 1 0 10 19 M3 12A2 2 0 1 0 7 12A2 2 0 1 0 3 12 M17 12A2 2 0 1 0 21 12A2 2 0 1 0 17 12",
            Role.Auxiliary => "M5 4V20 M12 4V20 M19 4V12H5 M3 4H7 M10 4H14 M17 4H21",
            Role.Dashboard => "M2 5H22V19H2Z M6 15A6 6 0 0 1 18 15 M12 15L15 11",
            _ => "M22 12A10 10 0 1 1 2 12A10 10 0 1 1 22 12 M10 12H2 M14 12H22 M12 14V22 M14 12A2 2 0 1 1 10 12A2 2 0 1 1 14 12"
        };
        return new Border
        {
            Background = colors.Recess,
            CornerRadius = new CornerRadius(5),
            Child = LineIcon(data, brush)
        };
    }

    private void Home()
    {
        PitTitle("01", "驾驶前检查", "");
        serviceNote = Text("", 16, colors.Muted);
        Add(canvas, serviceNote, 1173, 43, 148, 28);
        homeStart = PitAction(canvas, "启动", StartOrStop, 1335, 32, 223, 47, true);
        var inputs = Panel(canvas, 42, 112, 453, 670);
        PitSection(inputs, "01", "输入来源");
        PitAction(inputs, "查看分配  ›", () => Navigate("devices"), 297, 20, 131, 39);
        pitLabels.Clear();
        var list = new StackPanel();
        foreach (var role in new[] { Role.Steering, Role.Pedals, Role.Buttons, Role.Auxiliary, Role.Dashboard })
        {
            var row = new Canvas { Height = 82 };
            list.Children.Add(row);
            Add(row, new Border { Background = colors.Edge }, 0, 0, 380, 1);
            Add(row, Symbol(role, colors.Ink), 0, 19, 43, 43);
            Add(row, Text(RoleName(role), 17, strong: true), 59, 14, 195, 27);
            string path = Assignment(role);
            var source = Text(Short(path, 29), 14, colors.Muted);
            source.ToolTip = path;
            Add(row, source, 59, 42, 315, 28);
            pitLabels[role] = Text("", 14, colors.Muted, align: TextAlignment.Right);
            Add(row, pitLabels[role], 245, 16, 133, 24);
        }
        Add(inputs, Scroller(list), 26, 81, 402, 332);
        Add(inputs, new Border { Background = colors.Edge }, 26, 420, 400, 1);
        foreach (bool braking in new[] { false, true })
        {
            int x = braking ? 240 : 26;
            string title = braking ? "刹车" : "油门";
            Add(inputs, Text(title + (Map.Pedals == Source.Pad ? (braking ? "  LT" : "  RT") : (braking ? "  Z" : "  Y")), 16, strong: true), x, 446, 87, 25);
            var amount = Text("—", 17, colors.Ink, true, align: TextAlignment.Right);
            Add(inputs, amount, x + 77, 446, 109, 26);
            var leds = new Segments(colors, braking);
            Add(inputs, leds, x, 485, 186, 16);
            if (braking) { brake = amount; brakeBar = leds; } else { throttle = amount; throttleBar = leds; }
        }
        if (Map.UsesPhone) phoneLink = PitAction(inputs, "手机连接", OpenPhonePanel, 26, 535, 191);
        else PitAction(inputs, "＋ 添加设备", () => Navigate("devices"), 26, 535, 191);
        if (Map.Hardware.Ports.Length > 0) PitAction(inputs, "外设连接与校准", ProbePorts, 229, 535, 198);
        if (Map.Steering == Source.G7)
            PitAction(inputs, "60° 手持快速校准", Calibrate, 229, Map.Hardware.Ports.Length > 0 ? 593 : 535, 198);
        Add(inputs, Text(Map.UsesPad ? "需一只 XInput 手柄" : "无需 XInput 手柄", 15, colors.Muted), 26, 607, 198, 34);

        var stage = Panel(canvas, 513, 112, 1045, 670);
        PitSection(stage, "02", "转向检查");
        rangeInfo = Text("", 16, colors.Muted, true, align: TextAlignment.Right);
        deadzoneInfo = Text("", 16, colors.Muted, true, align: TextAlignment.Right);
        limitsInfo = Text("", 14, colors.Muted);
        Add(stage, rangeInfo, 690, 27, 148, 29);
        Add(stage, deadzoneInfo, 847, 27, 165, 29);
        Add(stage, new Border { Background = colors.Edge }, 30, 82, 985, 1);
        gauge = new Gauge(colors) { Range = Current.Range };
        Add(stage, gauge, 342.5, 155, 360, 360);
        angleCaption = Text("", 15, colors.Muted, align: TextAlignment.Center);
        Add(stage, angleCaption, 312.5, 92, 420, 28);
        angle = Text("—", 43, colors.Ink, true, true, TextAlignment.Center);
        angle.TextWrapping = TextWrapping.NoWrap;
        Add(stage, angle, 332.5, 111, 380, 55);
        Add(stage, new Border
        {
            Background = colors.Recess,
            CornerRadius = new CornerRadius(4),
            BorderBrush = colors.Accent,
            BorderThickness = new Thickness(3, 0, 0, 0)
        }, 88, 534, 869, 83);
        pitState = Text("", 17, strong: true);
        Add(stage, pitState, 106, 543, 500, 26);
        liveNote = Text("", 14, colors.Muted);
        Add(stage, liveNote, 106, 572, 532, 42);
        Add(stage, Text($"Ctrl + Alt + {store.Settings.Hotkey}", 14, colors.Muted, true), 657, 564, 128, 27);
        homeCenter = PitAction(stage, "一键回中", () => engine.Request("center"), 797, 552, 139, 46, true);
        Add(stage, limitsInfo, 30, 634, 582, 29);
        Identify(PitAction(stage, "波形与链路诊断  ›", () => { detailsOpen = true; Rebuild(); }, 831, 623, 187, 40), "diagnostics");
        if (trace == null) trace = new Plot(colors, false);
        inputRate = Text("", 23, colors.Ink, true);
        outputRate = Text("", 23, colors.Accent, true);
        if (detailsOpen) PitDiagnostics();
        if (pairingOpen && Map.UsesPhone) PairingPanel();
    }

    private void PitDiagnostics()
    {
        var cover = new Canvas { Background = new SolidColorBrush(Color.FromArgb(180, 0, 0, 0)) };
        Add(canvas, cover, 0, 0, canvas.Width, canvas.Height);
        var panel = Panel(cover, 290, 125, 1020, 570);
        Add(panel, Text("链路诊断   /   最近 5 秒", 23, strong: true), 26, 24, 555);
        PitAction(panel, "返回底座", () => { detailsOpen = false; Rebuild(); }, 839, 18, 151);
        Add(panel, Text("转向角度", 15, colors.Accent), 28, 115, 108);
        Add(panel, Text("输入心跳", 15, colors.Good), 28, 201, 108);
        Add(panel, trace, 124, 81, 864, 164);
        Add(panel, Text("输入处理频率", 15, colors.Muted), 27, 270, 180);
        Add(panel, Text("方向盘实际输出", 15, colors.Muted), 252, 270, 200);
        Add(panel, inputRate, 27, 300, 194, 40);
        Add(panel, outputRate, 252, 300, 196, 40);
        renderStat = Text("", 16, colors.Ready);
        outputStat = Text("", 16, colors.Muted);
        transportStat = Text("", 16, colors.Muted);
        Add(panel, renderStat, 486, 268, 500, 32);
        Add(panel, outputStat, 486, 302, 500, 32);
        Add(panel, transportStat, 486, 336, 500, 32);
        if (!phoneSteering) return;
        phoneSamples = Text("", 16, colors.Ink);
        phoneDelivery = Text("", 16, colors.Ink);
        Add(panel, phoneSamples, 27, 392, 960, 33);
        Add(panel, phoneDelivery, 27, 432, 960, 33);
        Add(panel, Text("跳过为本次累计，不等于网络丢包；重复指一秒内画面沿用旧样本。往返不代表端到端延迟。", 15, colors.Muted), 27, 488, 961, 45);
    }

    private void RefreshPit(Telemetry s, string status, Brush color)
    {
        Set(pitState, status + (s.Live ? "" : "   ·   未输出"), color);
        Set(sessionCaption, s.Game.Length > 0 ? "前台游戏  /  " + (store.Games.FirstOrDefault(g => g.Id == s.Game)?.Name ?? s.Game)
            : "当前没有白名单游戏在前台");
        if (homeStart.Tag is not bool running || running != s.Running)
        {
            homeStart.Tag = s.Running;
            homeStart.Background = s.Running ? colors.Panel : colors.Accent;
            homeStart.Foreground = s.Running ? colors.Ink : colors.SelectedInk;
        }
        foreach (var (role, label) in pitLabels)
        {
            var state = RoutingDraft.State(Map, role, s, showSample && s.MotionReady || phoneHost?.Connected == true, phoneHost?.HasPaired == true);
            Set(label, state.Label, StateBrush(state.Tone));
        }
    }
}
