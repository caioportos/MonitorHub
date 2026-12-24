using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MonitorHub.Core.Zones;

namespace MonitorHub.App.Views;

/// <summary>
/// Miniatura da tela: arrastar desenha uma área (substituindo as que ela cobrir); o botão direito remove.
/// </summary>
public sealed class ZoneEditor : FrameworkElement
{
    private const int Grid = 24; // divide bem em metades, terços e quartos
    private const double MaxEditorHeight = 300;

    private IReadOnlyList<Zone> _zones = [];
    private IReadOnlyList<(string Name, bool Locked)>? _exclusives; // null: áreas comuns
    private double _aspect = 16.0 / 9;
    private Point? _start;
    private Point _current;

    public ZoneEditor()
    {
        Cursor = Cursors.Cross;
        HorizontalAlignment = HorizontalAlignment.Center;
    }

    public event Action<IReadOnlyList<Zone>>? Changed;
    /// <summary>Áreas exclusivas: o que foi desenhado e o número da que recebeu o botão direito.</summary>
    public event Action<Zone>? Drew;
    public event Action<int>? Removed;

    public void Display(IReadOnlyList<Zone> zones, PixelRect screen) => Display(zones, null, screen);

    public void Display(IReadOnlyList<ExclusiveArea> areas, PixelRect screen) =>
        Display(areas.Select(a => a.Area).ToList(), areas.Select(a => (a.ProcessName, a.Locked)).ToList(), screen);

    private void Display(IReadOnlyList<Zone> zones, IReadOnlyList<(string, bool)>? exclusives, PixelRect screen)
    {
        _zones = zones.ToList();
        _exclusives = exclusives;
        _aspect = (double)screen.Width / Math.Max(1, screen.Height);
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 500 : available.Width;
        var height = Math.Min(MaxEditorHeight, width / _aspect);
        return new Size(height * _aspect, height);
    }

    protected override void OnRender(DrawingContext context)
    {
        var accent = _exclusives is null ? Color.FromRgb(0x4C, 0x9D, 0xFF) : ZoneOverlays.ExclusiveColor;
        context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x17)), null, new Rect(RenderSize));
        var line = new Pen(new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x30)), 1);
        for (var i = 1; i < Grid; i++)
        {
            var x = Math.Round(RenderSize.Width * i / Grid) + 0.5;
            var y = Math.Round(RenderSize.Height * i / Grid) + 0.5;
            context.DrawLine(line, new Point(x, 0), new Point(x, RenderSize.Height));
            context.DrawLine(line, new Point(0, y), new Point(RenderSize.Width, y));
        }

        var fill = new SolidColorBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B));
        var border = new Pen(new SolidColorBrush(accent), 1.5);
        var dashed = new Pen(new SolidColorBrush(accent), 1) { DashStyle = DashStyles.Dash };
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (var i = 0; i < _zones.Count; i++)
        {
            var rect = Scaled(_zones[i]);
            rect.Inflate(-2, -2);
            var free = _exclusives?[i].Locked == false;
            context.DrawRoundedRectangle(free ? null : fill, free ? dashed : border, rect, 5, 5);
            var text = _exclusives is null ? (i + 1).ToString()
                : _exclusives[i].Name.Length > 0 ? _exclusives[i].Name : "Vazia";
            var number = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), _exclusives is null ? 22 : 13, free ? Brushes.Gray : Brushes.White, dpi)
            {
                MaxTextWidth = Math.Max(1, rect.Width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
            };
            context.DrawText(number, new Point(rect.X + (rect.Width - number.Width) / 2,
                rect.Y + (rect.Height - number.Height) / 2));
        }

        if (_start is { } start && Drawn(start, _current) is { } preview)
            context.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), border,
                Scaled(preview), 5, 5);
    }

    private Rect Scaled(Zone zone) => new(zone.X * RenderSize.Width, zone.Y * RenderSize.Height,
        zone.Width * RenderSize.Width, zone.Height * RenderSize.Height);

    /// <summary>A área alinhada à grade entre os dois pontos; null se for pequena demais.</summary>
    private Zone? Drawn(Point a, Point b)
    {
        int Line(double position, double size) => (int)Math.Clamp(Math.Round(position / size * Grid), 0, Grid);
        var (left, right) = (Line(Math.Min(a.X, b.X), RenderSize.Width), Line(Math.Max(a.X, b.X), RenderSize.Width));
        var (top, bottom) = (Line(Math.Min(a.Y, b.Y), RenderSize.Height), Line(Math.Max(a.Y, b.Y), RenderSize.Height));
        var least = _exclusives is null ? 3 : 2;
        if (right - left < least || bottom - top < least) return null;
        return new Zone((double)left / Grid, (double)top / Grid, (double)(right - left) / Grid, (double)(bottom - top) / Grid);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _start = _current = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_start is null) return;
        _current = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_start is not { } start) return;
        _start = null;
        ReleaseMouseCapture();
        InvalidateVisual();
        if (Drawn(start, e.GetPosition(this)) is not { } zone) return;
        if (_exclusives is not null)
        {
            Drew?.Invoke(zone);
            return;
        }

        var kept = _zones.Where(other => !ZoneMath.Overlaps(other, zone)).Append(zone)
            .OrderBy(z => z.X).ThenBy(z => z.Y).ToList();
        if (kept.Count <= ZoneMath.MaxZones) Changed?.Invoke(kept);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _start = null;
        InvalidateVisual();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        var point = e.GetPosition(this);
        var hit = _zones.Where(z => Scaled(z).Contains(point)).MinBy(z => z.Width * z.Height);
        e.Handled = true;
        if (_exclusives is not null)
        {
            // Entre áreas no mesmo lugar, a bloqueada é a que está em uso.
            var index = Enumerable.Range(0, _zones.Count).Where(i => Scaled(_zones[i]).Contains(point))
                .OrderByDescending(i => _exclusives[i].Locked).Cast<int?>().FirstOrDefault();
            if (index is { } chosen) Removed?.Invoke(chosen);
            return;
        }
        if (hit is not null && _zones.Count > 1) Changed?.Invoke(_zones.Where(z => !ReferenceEquals(z, hit)).ToList());
    }
}
