using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G7Pro.Extensions;
using Pin = G7Pro.RoutingDraft.Pin;

namespace G7Pro;

// Synthetic desktop only. No session, service, host, ports, hotkeys, game files or driver probes.
internal static partial class Verification
{
    internal static int PitPreview(string parent)
    {
        string folder = Path.Combine(Path.GetFullPath(parent), "PIT-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var demo = new Profiles(Path.Combine(folder, "synthetic"));
            var device = new Port("pipe", "demo", new Descriptor(1, "Pedals", [new("gas", 0, 1023), new("brake", 0, 1023)], []));
            demo.SaveDevices(DeviceMap.Empty.Add(Source.Phone).Register([device]));
            var window = new MainWindow(demo, forVerification: true);
            window.ExerciseBoard((name, root) =>
            {
                var bitmap = new RenderTargetBitmap(1600, 900, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Open(Path.Combine(folder, name + ".png"), FileMode.CreateNew);
                encoder.Save(file);
            });
            File.WriteAllText(Path.Combine(folder, "PASS.txt"), "Synthetic WPF / no real devices. Click-to-connect, cancel and layout only; not a physical input or drag test.");
            return 0;
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(Path.Combine(folder, "FAILED.txt"), ex.ToString()); } catch { }
            return 1;
        }
    }
}

internal sealed partial class MainWindow
{
    internal void ExerciseBoard(Action<string, FrameworkElement> capture)
    {
        if (!verifying) throw new InvalidOperationException();
        void Check(bool pass, string reason)
        {
            if (!pass) throw new InvalidOperationException(reason);
        }
        void Layout()
        {
            var root = (FrameworkElement)Content;
            root.Measure(new Size(1600, 900));
            root.Arrange(new Rect(0, 0, 1600, 900));
            root.UpdateLayout();
        }
        void Shot(string name)
        {
            Layout();
            capture(name, (FrameworkElement)Content);
        }
        void Press(string id)
        {
            Layout();
            if (FindById(canvas, id) is not Button b || !b.IsEnabled) throw new InvalidOperationException("Disabled or missing: " + id);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        VerifyPage("devices", new Telemetry("未启动"));
        Press("graph");
        Shot("01-registered");
        Press("pin-@Phone");
        Press("target-Steering-0");
        Press("pin-@Phone");
        Press("target-Dashboard-0");
        Press("pin-Pedals");
        Press("target-Pedals-1");
        Check(draft.Error != null && !Work.Valid, "missing pedal must block commit");
        Shot("02-incomplete");
        PlaceSource(new Pin(Source.External, "Pedals", "brake", true));
        Press("target-Pedals-2");
        Check(Work.Valid && !Work.UsesPad && Work.Steering == Source.Phone && Work.Dashboard == Source.Phone, "wrong draft");
        Shot("03-wired");
        var configured = Work;
        Press("target-Pedals-1");
        Check(inspectorOpen, "edit in diagram");
        Shot("03b-details");
        Press("roles");
        Check(ReferenceEquals(configured, Work) && !Map.UsesPhone, "draft isolation");
        Shot("04-roles");
        Press("graph");
        Press("undo");
        Check(draft.Error != null, "undo missing");
        Press("reset");
        Check(!draft.Dirty && Work == Map, "cancel missing");
        store.SaveDevices(configured);
        var preview = new Telemetry("预览", 3, true, false, true, Recenter: true, MotionReady: true, Preview: 18.4);
        VerifyPage("home", preview);
        Check(gauge.Angle == 18.4 && homeCenter.IsEnabled && !preview.Live, "wrong preview");
        Shot("05-home");
        Press("diagnostics");
        Shot("06-diagnostics");
        VerifyPage("home", preview with { Preview = null, Fresh = false, MotionReady = false, ExternalIssue = "踏板中断" });
        Check(!homeCenter.IsEnabled && angle.Text == "—", "lost source not gated");
        Shot("07-paused");
    }
}
