using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Shapes;

namespace G7Pro;

// Uniform horizontal grid, elastic vertical tracks. Always measured against the same
// client rectangle, independent of the selected page or previous DPI.
internal sealed class PitViewport : Decorator
{
    private readonly Viewbox fit = new() { Stretch = Stretch.Uniform };
    private double extra = -1;
    private Canvas page;
    private Action<double> resize;
    internal PitViewport() { Child = fit; ClipToBounds = true; }

    internal void Present(Canvas next, Action<double> layout)
    {
        page = next;
        resize = layout;
        extra = -1;
        fit.Child = next;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size size)
    {
        if (page == null || !double.IsFinite(size.Width + size.Height) || size.Width < 1)
            return base.MeasureOverride(size);
        double stretch = PitMetrics.Extra(size.Width, size.Height);
        if (Math.Abs(stretch - extra) > .001)
        {
            extra = stretch;
            page.Height = 824 + stretch;
            resize?.Invoke(stretch);
        }
        fit.Measure(size);
        return size;
    }
}

internal sealed partial class MainWindow
{
    private static readonly ResourceDictionary Templates = new()
    {
        Source = new Uri("pack://application:,,,/Pad2Wheel;component/PitControls.xaml", UriKind.Absolute)
    };
    private Action<double> reflow;
    private void StretchPanel(Canvas c, double factor = 1)
    {
        var box = (CutPanel)c.Parent;
        double height = box.Height;
        reflow += extra => box.Height = height + extra * factor;
    }
    private void AnchorY(FrameworkElement element, double factor = 1)
    {
        double top = Canvas.GetTop(element);
        reflow += extra => Canvas.SetTop(element, top + extra * factor);
    }
    private void Lower(Canvas c, double top, double factor = 1)
    {
        foreach (FrameworkElement element in c.Children)
            if (Canvas.GetTop(element) >= top) AnchorY(element, factor);
    }
    private void Grow(FrameworkElement element, double factor = 1)
    {
        double height = element.Height;
        reflow += extra => element.Height = height + extra * factor;
    }
    private static void AttachStyles(FrameworkElement node, Colorset palette)
    {
        var scroll = new Style(typeof(ScrollBar));
        scroll.Setters.Add(new Setter(Control.TemplateProperty, RailTemplate));
        scroll.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        scroll.Setters.Add(new Setter(ForegroundProperty, palette.Muted));
        var vertical = new Trigger { Property = ScrollBar.OrientationProperty, Value = Orientation.Vertical };
        vertical.Setters.Add(new Setter(WidthProperty, 12d));
        scroll.Triggers.Add(vertical);
        var horizontal = new Trigger { Property = ScrollBar.OrientationProperty, Value = Orientation.Horizontal };
        horizontal.Setters.Add(new Setter(HeightProperty, 12d));
        scroll.Triggers.Add(horizontal);
        scroll.Triggers.Add(new Trigger
        {
            Property = IsMouseOverProperty, Value = true,
            Setters = { new Setter(ForegroundProperty, palette.Accent) }
        });
        node.Resources[typeof(ScrollBar)] = scroll;
        node.Resources["PitAccent"] = palette.Accent;
        var check = new Style(typeof(CheckBox));
        check.Setters.Add(new Setter(Control.TemplateProperty, ChecklistFrame));
        check.Setters.Add(new Setter(BackgroundProperty, palette.Recess));
        check.Setters.Add(new Setter(BorderBrushProperty, palette.Muted));
        node.Resources[typeof(CheckBox)] = check;
        // The default Windows ScrollViewer applies a theme style to its internal
        // bars. Provide our own template so theme-specific styles cannot leak in.
        var viewer = new Style(typeof(ScrollViewer));
        viewer.Setters.Add(new Setter(Control.TemplateProperty, ViewerTemplate));
        node.Resources[typeof(ScrollViewer)] = viewer;
    }

    private static ControlTemplate ViewerTemplate => (ControlTemplate)Templates[nameof(ViewerTemplate)];
    private static ControlTemplate RailTemplate => (ControlTemplate)Templates[nameof(RailTemplate)];

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int key, ref int value, int bytes);

    private static void ApplyFrame(Window window, bool light)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        int corner = window.WindowState == WindowState.Maximized ? 1 : 2;
        int dark = light ? 0 : 1;
        _ = DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));
        _ = DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
    }

    private readonly Dictionary<string, (Button tab, Border line)> navItems = [];
    private Button maximize;
    private TextBlock brand;
    private StackPanel identity;
    private void SyncChrome()
    {
        foreach (var (key, value) in navItems)
        {
            bool active = key == "games" ? store.Games.Any(g => g.Id == page) : key == page;
            value.tab.Foreground = active ? colors.Ink : colors.Muted;
            value.line.BorderBrush = active ? colors.Accent : Brushes.Transparent;
            if (key == "devices") value.tab.Content = draft?.Dirty == true ? "设备与通道 ·" : "设备与通道";
        }
        if (maximize == null) return;
        bool restore = WindowState == WindowState.Maximized;
        maximize.Content = CaptionIcon(restore ? "M3 6H13V16H3Z M6 4V2H17V13H15" : "M2 2H16V16H2Z", 14);
        AutomationProperties.SetName(maximize, restore ? "还原" : "最大化");
        maximize.ToolTip = restore ? "还原" : "最大化";
        ApplyFrame(this, colors.Light);
    }
    private static Path CaptionIcon(string geometry, int size)
    {
        var icon = new Path
        {
            Data = Geometry.Parse(geometry),
            Stretch = Stretch.Uniform,
            Width = size,
            Height = size,
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        };
        icon.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return icon;
    }
    private void HeaderWidth(double width)
    {
        if (brand == null) return;
        brand.Text = width < 1110 ? "P2W" : "PAD2WHEEL";
        // Balance the 368-DIP control rail when there is room; compress the
        // reserved drag area before shrinking the four navigation targets.
        identity.Width = PitMetrics.BrandWidth(width);
        foreach (var item in navItems.Values) { item.tab.Width = width < 1110 ? 124 : 146; item.tab.FontSize = width < 1110 ? 15 : 17; }
    }
    private Button CaptionButton(string key, string text, string geometry, Action click, bool theme = false)
    {
        var button = Action(text, click, chrome: true, tip: text);
        Identify(button, key);
        button.Content = CaptionIcon(geometry, theme ? 19 : 14);
        button.Width = theme ? 43 : 50;
        button.Height = theme ? 40 : 50;
        button.Margin = theme ? new Thickness(2, 0, 13, 0) : new Thickness(0);
        var palette = colors;
        button.Foreground = palette.Ink;
        button.BorderBrush = theme ? palette.Edge : Brushes.Transparent;
        button.Background = theme ? palette.Recess : Brushes.Transparent;
        button.MouseEnter += (_, _) => { button.Background = key == "close" ? Colorset.Brush("#C42B35") : palette.Edge; button.Foreground = key == "close" ? Brushes.White : palette.Ink; };
        button.MouseLeave += (_, _) => { button.Background = theme ? palette.Recess : Brushes.Transparent; button.Foreground = palette.Ink; };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    private Button MinimizeButton(Window window) =>
        CaptionButton("minimize", "最小化", "M2 10H16", () => window.WindowState = WindowState.Minimized);

    private Button CloseButton(Window window) =>
        CaptionButton("close", window == this ? "安全退出" : "关闭", "M2 2L16 16 M2 16L16 2", window.Close);

    private void DialogHeader(Window host, Canvas body, double scale)
    {
        const double height = 52;
        WindowChrome.SetWindowChrome(host, new WindowChrome
        {
            CaptionHeight = height * scale, ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(1), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0)
        });
        Add(body, new Border { Background = colors.Recess, BorderBrush = colors.Edge,
            BorderThickness = new Thickness(0, 0, 0, 1) }, 0, 0, body.Width, height);
        Add(body, new Image { Source = host.Icon }, 18, 13, 26, 26);
        var title = Text(host.Title, 19, strong: true);
        title.TextWrapping = TextWrapping.NoWrap;
        Add(body, title, 55, 12, body.Width - 165, 30);
        Add(body, MinimizeButton(host), body.Width - 100, 0, 50, 50);
        Add(body, CloseButton(host), body.Width - 50, 0, 50, 50);
    }

    private Border Header()
    {
        navItems.Clear();
        var header = new DockPanel { Background = colors.Panel };
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(controls, Dock.Right);
        header.Children.Add(controls);
        outputState = Text("", 13, colors.Muted);
        outputState.VerticalAlignment = VerticalAlignment.Center;
        outputState.TextWrapping = TextWrapping.NoWrap;
        outputState.Width = 160;
        controls.Children.Add(outputState);
        controls.Children.Add(CaptionButton("theme", "外观  /  " + colors.Palette.Label,
            "M7 3C8 7 14 7 15 3L21 6L19 11L16.5 10V20H5.5V10L3 11L1 6Z", ChooseAppearance, true));
        controls.Children.Add(MinimizeButton(this));
        maximize = CaptionButton("maximize", "最大化", "M2 2H16V16H2Z", ToggleSize);
        controls.Children.Add(maximize);
        controls.Children.Add(CloseButton(this));

        var branding = identity = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(23, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        branding.Children.Add(new PathIcon(colors.Accent, "M0 15L9 2H16L7 15Z M10 15L19 2H26L17 15Z M20 15L29 2H36L27 15Z")
        { Width = 34, Height = 16, Margin = new Thickness(0, 0, 10, 0) });
        brand = Text("PAD2WHEEL", 23, digits: true, strong: true);
        brand.FontStyle = FontStyles.Italic;
        brand.TextWrapping = TextWrapping.NoWrap;
        branding.Children.Add(brand);
        DockPanel.SetDock(branding, Dock.Left);
        header.Children.Add(branding);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (caption, key) in new[] { ("通用体感底座", "home"), ("设备与通道", "devices"), ("游戏配置", "games"), ("全局设置与安全", "settings") })
        {
            var tab = Action(caption, () =>
            {
                var id = key == "games" ? store.Games.Any(g => g.Id == page) ? page : selected : key;
                if (page != id) Navigate(id);
            }, chrome: true);
            Identify(tab, "nav-" + key);
            tab.Height = 56;
            var line = new Border { Child = tab, BorderThickness = new Thickness(0, 3, 0, 3), BorderBrush = Brushes.Transparent };
            var indicator = new Border { Child = line, BorderThickness = new Thickness(0, 0, 0, 3) };
            navItems.Add(key, (tab, indicator));
            tabs.Children.Add(indicator);
        }
        navigation = new Border { HorizontalAlignment = HorizontalAlignment.Center, Child = new Viewbox { Child = tabs, StretchDirection = StretchDirection.DownOnly } };
        WindowChrome.SetIsHitTestVisibleInChrome(navigation, true);
        header.Children.Add(navigation);
        HeaderWidth(ActualWidth > 0 ? ActualWidth : Width);
        return new Border { BorderBrush = colors.Edge, BorderThickness = new Thickness(0, 0, 0, 1), Child = header };
    }

    private void Present()
    {
        if (shell == null)
        {
            shell = new Grid { ClipToBounds = true, SnapsToDevicePixels = true };
            shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
            shell.RowDefinitions.Add(new RowDefinition());
            workspace = new PitViewport();
            Grid.SetRow(workspace, 1);
            shell.Children.Add(workspace);
            Content = shell;
            shell.SizeChanged += (_, e) => HeaderWidth(e.NewSize.Width);
        }
        if (titleBar == null || !Equals(titleBar.Tag, colors.Palette))
        {
            if (titleBar != null) shell.Children.Remove(titleBar);
            AttachStyles(this, colors);
            shell.Background = colors.Canvas;
            titleBar = Header();
            titleBar.Tag = colors.Palette;
            shell.Children.Add(titleBar);
        }
        SyncChrome();
        workspace.Present(canvas, reflow);
    }
    private static ControlTemplate AdjustTemplate => (ControlTemplate)Templates[nameof(AdjustTemplate)];
}
