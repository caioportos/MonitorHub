using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonitorHub.App.Interop;
using MonitorHub.Core.Zones;

namespace MonitorHub.App.Views;

/// <summary>Desenha as áreas sobre cada tela, sem receber cliques nem foco.</summary>
internal sealed class ZoneOverlays
{
    public static readonly Color ExclusiveColor = Color.FromRgb(0xFF, 0x9F, 0x43);

    private readonly Dictionary<string, (Window Window, string Drawn)> _windows = [];

    public void Show(IReadOnlyList<ScreenInfo> screens, WindowSettings settings, PixelPoint? pointer)
    {
        var locked = settings.LockedAreas(screens);
        foreach (var screen in screens)
        {
            var exclusives = locked.Where(a => a.Screen == screen).Select(a => (a.Area.ProcessName, a.Rect)).ToList();
            var zones = settings.ZonesFor(screen);
            var hover = pointer is { } point && screen.WorkArea.Contains(point)
                ? ZoneMath.Hit(zones, screen.WorkArea, point)
                : -1;
            var state = $"{screen.WorkArea}|{settings.Gap}|{hover}|{string.Join(';', zones)}|{string.Join(';', exclusives)}";

            if (!_windows.TryGetValue(screen.Id, out var entry)) entry = (Create(), "");
            if (entry.Drawn != state) entry.Window.Content = Draw(screen, zones, settings.Gap, hover, exclusives);
            _windows[screen.Id] = (entry.Window, state);
            if (entry.Window.IsVisible) continue;
            entry.Window.Show();
            NativeMethods.Cover(entry.Window, screen.Full);
        }
    }

    public void Hide()
    {
        foreach (var (window, _) in _windows.Values) window.Hide();
    }

    /// <summary>Fecha as janelas; usado quando as telas mudam e ao sair.</summary>
    public void Clear()
    {
        foreach (var (window, _) in _windows.Values) window.Close();
        _windows.Clear();
    }

    private static Window Create()
    {
        var window = new Window
        {
            Title = "MonitorHub: áreas",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            Focusable = false,
        };
        NativeMethods.MakeOverlay(window);
        return window;
    }

    /// <summary>O desenho é feito em pixels da tela e ajustado à janela, qualquer que seja a escala.</summary>
    internal static FrameworkElement Draw(ScreenInfo screen, IReadOnlyList<Zone> zones, int gap, int hover,
        IReadOnlyList<(string Name, PixelRect Rect)> exclusives)
    {
        var area = screen.Full;
        var canvas = new Canvas { Width = area.Width, Height = area.Height };
        for (var i = 0; i < zones.Count; i++)
        {
            // Uma área comum mostra só a parte que as exclusivas deixam livre, onde a janela vai ficar.
            var whole = ZoneMath.ToPixels(zones[i], screen.WorkArea, gap);
            if (FreeSpace.Trim(whole, exclusives.Select(e => e.Rect)) is not { } rect) continue;
            Box(rect, (i + 1).ToString(), 72, i == hover ? 6 : 3, Color.FromRgb(0x4C, 0x9D, 0xFF),
                i == hover ? Color.FromArgb(0x80, 0x4C, 0x9D, 0xFF) : Color.FromArgb(0x45, 0x1F, 0x1F, 0x23));
        }
        foreach (var (name, rect) in exclusives)
            Box(rect, name.Length > 0 ? "Só " + name : "Reservada", 32, 3, ExclusiveColor, Color.FromArgb(0x60, 0x3A, 0x24, 0x0C));
        return new Viewbox { Stretch = Stretch.Fill, Child = canvas };

        void Box(PixelRect rect, string text, double size, double line, Color border, Color fill)
        {
            var box = new Border
            {
                Width = Math.Max(1, rect.Width - 12),
                Height = Math.Max(1, rect.Height - 12),
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(line),
                BorderBrush = new SolidColorBrush(border),
                Background = new SolidColorBrush(fill),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = size,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Canvas.SetLeft(box, rect.X - area.X + 6);
            Canvas.SetTop(box, rect.Y - area.Y + 6);
            canvas.Children.Add(box);
        }
    }
}
