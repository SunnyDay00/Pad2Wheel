using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private bool phoneSteering, changingHost;
    private PhoneHost phoneHost;
    private LanAdapter selectedLan;
    private TextBlock rawValues, deviceState, phoneStatus, steeringValue, pedalValue, buttonValue, dashValue;
    private Button phoneMode, padMode, phoneOpen, phoneClose, refreshLan, centerPhone;
    private ComboBox lanPicker;
    private Gauge deviceGauge;
    private TextBlock deviceOutput;
    private Button details;
    private bool expanded;
    private Canvas pairingDetails, simpleGuide;
    private Border qrArea;
    private TextBlock qrPending;
    private Image codeImage;
    private TextBlock pairCode;
    private string pairingError;

    internal static BitmapImage MakeCode(string url)
    {
        using var generator = new QRCodeGenerator();
        using var matrix = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        using var qr = new PngByteQRCode(matrix);
        using var stream = new MemoryStream(qr.GetGraphic(8));
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void Devices()
    {
        TitleAt("设备与通道", "转向与仪表分开选择  /  油门、刹车和按键仍由同一只 XInput 手柄提供");
        var preset = Panel(canvas, 25, 102, 1335, 106, true);
        padMode = Action("G7 Pro 全套", () => SwitchSource(false), !phoneSteering);
        phoneMode = Action("手机转向 + 手柄", () => SwitchSource(true), phoneSteering);
        Add(preset, padMode, 24, 27, 192, 50);
        Add(preset, phoneMode, 228, 27, 214, 50);
        deviceState = Text("", 16, colors.Muted);
        Add(preset, deviceState, 473, 20, 815, 72);

        // Three physical inputs converge into one wheel; the phone display is not a fourth input.
        var flow = Panel(canvas, 25, 226, 1335, 290);
        TextBlock Row(int y, string label, string source)
        {
            var strip = Panel(flow, 23, y, 695, 72, darkInset: true);
            Add(strip, Text(label, 16, colors.Muted), 18, 23, 129);
            Add(strip, Text(source, 18, strong: true), 153, 21, 226);
            var preview = Text("", 16, colors.Ready, align: TextAlignment.Right);
            Add(strip, preview, 372, 22, 300, 40);
            return preview;
        }
        steeringValue = Row(22, "转向", phoneSteering ? "手机陀螺仪" : "G7 Pro · 2.4G");
        pedalValue = Row(108, "油门 / 刹车", "手柄扳机  RT / LT");
        buttonValue = Row(194, "按键", "手柄按键");
        Add(flow, new Border { Background = colors.Edge }, 757, 58, 2, 173);
        foreach (int y in new[] {58, 144, 230})
            Add(flow, new Border { Background = colors.Edge }, 718, y, 40, 2);
        Add(flow, new Border { Background = colors.Accent }, 758, 144, 46, 2);
        Add(flow, Text("›", 37, colors.Accent), 796, 113, 32, 56);
        deviceGauge = new Gauge(colors) { Range = Current.Range };
        Add(flow, deviceGauge, 823, 24, 232, 232);
        Add(flow, Text("虚拟方向盘", 24, strong: true), 1064, 61, 240);
        Add(flow, Text("vJoy  /  设备 1", 15, colors.Muted), 1065, 105, 240);
        deviceOutput = Text("", 16, colors.Good);
        Add(flow, deviceOutput, 1065, 142, 255, 50);
        centerPhone = Action("一键回中", () => engine.Request("center"), true);
        Add(flow, centerPhone, 1065, 207, 181, 42);

        var pairing = Panel(canvas, 25, 535, 1335, 382, true);
        Add(pairing, Text(phoneSteering ? "手机转向与仪表" : "手机仪表盘  /  可选", 23, strong:true), 24, 20, 337);
        dashValue = Text("", 17, colors.Ready, strong: true);
        Add(pairing, dashValue, 374, 24, 500, 36);
        phoneStatus = Text("", 16, colors.Muted);
        Add(pairing, phoneStatus, 25, 75, 705, 58);
        phoneOpen = Action(phoneSteering ? "扫码连接手机" : "扫码开启仪表盘", async () => await StartPhone(), true);
        Add(pairing, phoneOpen, 24, 137, 215, 50);
        var copy = Action("复制配对链接", () => { if (phoneHost != null) Clipboard.SetText(phoneHost.Link); });
        copy.IsEnabled = phoneHost != null;
        Add(pairing, copy, 252, 137, 181, 50);
        phoneClose = Action("关闭配对", async () => await StopPhoneAndRefresh());
        Add(pairing, phoneClose, 446, 137, 150, 50);
        details = Action(expanded ? "收起网络设置" : "网络与证书", () =>
        {
            expanded = !expanded;
            pairingDetails.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            simpleGuide.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
            details.Content = expanded ? "收起网络设置" : "网络与证书";
        });
        Add(pairing, details, 610, 137, 191, 50);
        simpleGuide = new Canvas { Visibility = expanded ? Visibility.Collapsed : Visibility.Visible };
        Add(pairing, simpleGuide, 24, 207, 800, 156);
        Add(simpleGuide, Text(phoneSteering ? "手机固定在转盘上，屏幕朝自己，关闭自动旋转。" : "不使用手机？保留 G7 Pro 全套，照常启动和校准。", 17, strong:true), 0, 3, 806, 36);
        Add(simpleGuide, Text(phoneSteering ? "电脑可以插网线。手机连同一路由器的 Wi-Fi，扫码后允许运动权限，再点左下「启动」。摆正静止半秒，松开扳机和按键，点「回中」。" : "需要仪表盘时，先启动 G7 Pro，再回来扫码。手机只显示状态并支持回中，不替代手柄转向。", 16, colors.Muted), 0, 45, 803, 63);
        Add(simpleGuide, Text("证书告警请先核对指纹。防火墙仅允许专用网络。连接失败请查看「网络与证书」。", 14, colors.Warm), 0, 115, 806, 40);
        pairingDetails = new Canvas { Visibility = expanded ? Visibility.Visible : Visibility.Collapsed };
        Add(pairing, pairingDetails, 24, 204, 828, 166);
        LanAdapter[] choices = [];
        try { if (!verifying) choices = LanAdapter.Discover(); }
        catch (Exception error) { pairingError = Engine.Friendly(error); }
        selectedLan = phoneHost?.Adapter ?? choices.FirstOrDefault(n => n == selectedLan) ?? choices.FirstOrDefault();
        if (phoneHost != null && !choices.Contains(selectedLan)) choices = [selectedLan, ..choices];
        lanPicker = new ComboBox { ItemsSource = choices, SelectedItem = selectedLan, FontSize = 16,
            VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(9, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(lanPicker, "局域网地址");
        lanPicker.SelectionChanged += (_, _) => { if (phoneHost == null) selectedLan = lanPicker.SelectedItem as LanAdapter; };
        Add(pairingDetails, lanPicker, 0, 0, 620, 40);
        refreshLan = Action("刷新网卡", () => { pairingError = null; Rebuild(); });
        Add(pairingDetails, refreshLan, 632, 0, 145, 40);
        Add(pairingDetails, Text(phoneHost == null ? "选择真实 Wi-Fi 或有线网卡，再扫码。切换前请安全停止并关闭配对。" :
            "证书 SHA-256   " + phoneHost.Fingerprint[..32] + "   " + phoneHost.Fingerprint[32..], 15, colors.Muted), 0, 49, 817, 50);
        Add(pairingDetails, Text("首次连接可能显示自签告警，请核对地址与指纹再继续，无需安装根证书。只允许专用网络防火墙；连不上请检查路由器客户端隔离、网卡与端口 38671。", 14, colors.Warm), 0, 103, 815, 59);
        rawValues = Text("", 13, colors.Ready, digits: true);
        Add(pairingDetails, rawValues, 0, 79, 807, 24);
        codeImage = new Image { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(codeImage, BitmapScalingMode.NearestNeighbor);
        if (phoneHost != null) codeImage.Source = MakeCode(phoneHost.Link);
        qrPending = Text("开启配对后\n在这里扫码", 19, colors.Muted, align: TextAlignment.Center);
        qrPending.VerticalAlignment = VerticalAlignment.Center;
        qrArea = new Border { Background = colors.Recess, Child = phoneHost == null ? qrPending : codeImage };
        Add(pairing, qrArea, 955, 21, 250, 250);
        Add(pairing, Text(phoneHost?.Origin ?? "仅限同一局域网", 16, colors.Muted, align: TextAlignment.Center), 867, 281, 426, 33);
        pairCode = Text("", 17, colors.Accent, strong: true, align: TextAlignment.Center);
        Add(pairing, pairCode, 864, 320, 430, 47);
    }

    private static string ButtonNames(uint flags)
    {
        string[] names = ["A", "B", "X", "Y", "LB", "RB", "菜单", "视图", "LS", "RS", "↑", "↓", "←", "→"];
        return string.Join(" · ", names.Where((_, i) => (flags & (1u << i)) != 0));
    }

    private void SwitchSource(bool usePhone)
    {
        if (engine.Busy || changingHost || phoneHost != null) return;
        phoneSteering = usePhone;
        pairingError = null;
        Rebuild();
    }

    private async Task StartPhone()
    {
        if (selectedLan == null || phoneHost != null || changingHost || clearing) return;
        if (!phoneSteering && !engine.Busy) { Banner("请先启动 G7 Pro 体感，再来开启独立仪表盘。"); return; }
        changingHost = true;
        pairingError = null;
        var next = new PhoneHost(selectedLan, phoneSteering, () => engine.State, () => engine.Request("center"));
        try
        {
            if (!LanAdapter.Discover().Contains(selectedLan)) throw new InvalidOperationException("网卡已变化，请刷新后重新选择。");
            await Task.Run(next.StartAsync);
            phoneHost = next;
        }
        catch (Exception e)
        {
            try { await next.StopAsync(); } catch { }
            pairingError = "启动失败，请检查地址和端口 " + PhoneHost.Port + "。 " + Engine.Friendly(e);
        }
        finally { changingHost = false; Rebuild(); }
    }

    private async Task StopPhoneAndRefresh()
    {
        if (changingHost || phoneHost == null || (phoneSteering && engine.Busy)) return;
        try { await StopPhone(); }
        catch (Exception error) { pairingError = "关闭失败：" + Engine.Friendly(error); }
        Rebuild();
    }

    private async Task StopPhone()
    {
        if (phoneHost == null) return;
        changingHost = true;
        var old = phoneHost;
        phoneHost = null;
        try { await old.StopAsync(); }
        finally { changingHost = false; }
    }

    private void RefreshDevices(Telemetry view)
    {
        if (page != "devices" || phoneOpen == null) return;
        bool paired = phoneHost?.Connected == true;
        bool active = phoneHost != null;
        bool ready = !changingHost && !clearing;
        padMode.IsEnabled = phoneMode.IsEnabled = ready && !engine.Busy && !active;
        lanPicker.IsEnabled = refreshLan.IsEnabled = ready && !active;
        phoneOpen.IsEnabled = ready && !active && selectedLan != null;
        phoneClose.IsEnabled = ready && active && !(phoneSteering && engine.Busy);
        centerPhone.IsEnabled = view.Fresh && view.Stage >= 3;
        Set(deviceState, view.Running ? view.Live ? "正在输出  /  切换来源前请先安全停止。" : view.Message : view.Message != "体感服务未启动。" && view.Message != "体感服务已停止。" ?
            view.Message : phoneSteering ? "开启转向配对 → 手机扫码 → 左下启动 → 回中" : "默认手柄模式，无需联网。启动后可选手机作为独立仪表盘。");
        var game = store.Games.FirstOrDefault(g => g.Id == view.Game) ?? Current;
        if (deviceGauge.Angle != view.Angle || deviceGauge.Range != game.Range)
        {
            deviceGauge.Angle = view.Angle;
            deviceGauge.Range = game.Range;
            deviceGauge.InvalidateVisual();
        }
        var (state, color) = WheelStatus(view);
        Set(deviceOutput, "● " + state, color);
        bool hasPad = view.Fresh || view.PadReady;
        bool hasMotion = view.Fresh || view.MotionReady;
        string padStatus = view.Ambiguous ? "多个手柄  ·  已暂停" : view.Running ? "等待手柄" : "未启动";
        Set(steeringValue, hasMotion ? view.Stage == 4 ? $"{view.Angle:+0.0;-0.0;0.0}°   ·   {view.InputRate:F0} Hz" :
            $"已连接  ·  {view.InputRate:F0} Hz" : view.Running ? "等待转向数据" : "未启动");
        Set(pedalValue, hasPad ? $"油门 {view.Throttle / 255.0:P0}   ·   刹车 {view.Brake / 255.0:P0}" : padStatus);
        Set(buttonValue, hasPad ? view.Buttons == 0 ? "已连接  ·  未按下" : "按下  " + ButtonNames(view.Buttons) : padStatus);
        if (expanded)
        {
            var data = phoneHost?.Input.Diagnostic;
            Set(rawValues, data is { } f ? $"#{f.Sequence}   ω (°/s)  {f.Gyro.X:F1}  {f.Gyro.Y:F1}  {f.Gyro.Z:F1}    a (m/s²)  {f.Gravity.X:F1}  {f.Gravity.Y:F1}  {f.Gravity.Z:F1}" : "");
        }
        Set(dashValue, paired ? phoneHost.Ping < 0 ? "建立连接…" : $"已连接  ·  往返 {phoneHost.Ping} ms" : active ? "等待手机" : "未开启");
        if (active && paired && qrArea.Child != qrPending)
        {
            qrPending.Text = "✓  已连接\n仪表数据同步中";
            qrArea.Child = qrPending;
        }
        else if (active && !paired && qrArea.Child != codeImage) qrArea.Child = codeImage;
        Set(phoneStatus, changingHost ? "正在切换连接…" : pairingError ?? (paired ? phoneSteering ? "已配对  /  断开后需重新回中" : "独立仪表盘已连接  /  手柄继续负责转向" :
            active ? phoneHost.HasPaired ? "手机已断开，请重新扫码。" : "等待手机  /  扫码或在浏览器输入右侧地址和配对码" : selectedLan == null ? "未发现可用的局域网实体网卡，请连接 Wi-Fi 或网线后刷新。" : "未开启  /  无网络监听"));
        Set(pairCode, !active || paired ? "" : phoneHost.PinAvailable ? $"手输配对码    {phoneHost.PairCode}" : "请使用二维码重新连接");
    }
}
