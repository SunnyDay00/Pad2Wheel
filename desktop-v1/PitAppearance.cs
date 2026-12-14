using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private TextBox hotkeyField;

    private void ApplyAppearance(PitPalette choice)
    {
        if (choice == colors.Palette) return;
        var pendingHotkey = page == "settings" ? hotkeyField?.Text : null;
        // Appearance is local to the visual tree. Never route, restart hardware,
        // save the device draft or change a game profile on a color change.
        store.Save(store.Settings with { Light = choice.Light, Livery = choice.Id });
        Rebuild();
        if (pendingHotkey != null) hotkeyField.Text = pendingHotkey;
    }

    private void ChooseAppearance()
    {
        var menu = Dialog("外观", 750, 182);
        if (verifying && IsVisible) menu.Owner = this;
        var body = (Canvas)menu.Content;
        Add(body, Text(colors.Palette.Label, 14, colors.Muted, align: TextAlignment.Right), 339, 19, 335, 27);
        PitPalette selection = null;
        AppearanceOptions(body, 69, option => { selection = option; menu.Close(); });
        menu.ShowDialog();
        if (selection != null) ApplyAppearance(selection);
    }

    // Three paint finishes by two lighting conditions. Both entry points reuse
    // the exact same selector and state. Each tile previews its own actual tokens.
    private void AppearanceOptions(Canvas host, int top, Action<PitPalette> apply)
    {
        foreach (bool light in new[] { false, true })
        {
            int y = top + (light ? 48 : 0);
            Add(host, Text(light ? "浅色" : "深色", 15, colors.Muted), 25, y + 9, 51, 25);
            int x = 86;
            foreach (var option in PitPalette.Choices.Where(p => p.Light == light))
            {
                bool active = option == colors.Palette;
                var ink = active ? colors.Ink : colors.Muted;
                var signal = Colorset.Brush(option.Accent);
                var item = Action(option.Label, () => apply(option), tip: option.Label);
                item.Background = active ? colors.Recess : colors.Panel;
                item.BorderBrush = active ? colors.Accent : colors.Edge;
                item.Foreground = ink;
                Identify(item, "theme-" + option.Key);
                AutomationProperties.SetName(item, option.Label + (active ? "  已选" : ""));
                var face = new Canvas { Width = 189, Height = 36 };
                Add(face, new Border
                {
                    Background = Colorset.Brush(option.Recess),
                    BorderBrush = colors.Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3)
                }, 2, 5, 40, 26);
                Add(face, new PathIcon(signal, "M0 13L7 1H12L5 13Z M8 13L15 1H20L13 13Z M16 13L23 1H28L21 13Z"), 8, 11, 30, 15);
                Add(face, Text(option.Name, 15, ink, strong: true), 49, 7, 106, 25);
                if (active)
                    Add(face, new System.Windows.Shapes.Path
                    {
                        Data = Geometry.Parse("M1 7L6 12L16 1"), Stroke = colors.Accent,
                        StrokeThickness = 2.4, StrokeLineJoin = PenLineJoin.Round
                    }, 162, 11, 20, 17);
                item.Content = face;
                Add(host, item, x, y, 205, 40);
                x += 217;
            }
        }
    }
}
