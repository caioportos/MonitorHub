using System.Windows.Threading;
using MonitorHub.App.Views;
using MonitorHub.Core.Zones;
using MonitorHub.Desktop;

namespace MonitorHub.App;

/// <summary>Enquanto uma janela é arrastada com Shift, mostra as áreas e destaca a que está sob o ponteiro.</summary>
internal sealed class DragSnap
{
    private readonly ZoneEngine _engine;
    private readonly Win32WindowSystem _windows;
    private readonly Func<WindowSettings> _settings;
    private readonly ZoneOverlays _overlays;
    private readonly Action<TimeSpan, Action> _schedule;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private IReadOnlyList<ScreenInfo> _screens = [];
    private nint _window;
    private bool _resizing;
    private bool _snapping;

    public DragSnap(ZoneEngine engine, Win32WindowSystem windows, Func<WindowSettings> settings,
        ZoneOverlays overlays, Action<TimeSpan, Action> schedule)
    {
        (_engine, _windows, _settings, _overlays, _schedule) = (engine, windows, settings, overlays, schedule);
        _timer.Tick += (_, _) => Track();
    }

    public void Started(nint window)
    {
        if (_windows.Describe(window) is not { } info) return;
        _window = window;
        _resizing = IsResize(info, Win32WindowSystem.Cursor());
        _snapping = false;
        _screens = _windows.Screens();
        _timer.Start();
        Track();
    }

    public void Ended(nint window)
    {
        var snap = window == _window && _snapping;
        var cursor = Win32WindowSystem.Cursor();
        _timer.Stop();
        _overlays.Hide();
        _window = 0;
        // Espera o encaixe do próprio Windows terminar, para a nossa posição prevalecer.
        _schedule(TimeSpan.FromMilliseconds(80), () => _engine.MoveEnded(window, snap, cursor));
    }

    private void Track()
    {
        _snapping = !_resizing && _settings().SnapOnDrag && Win32WindowSystem.ShiftIsDown();
        if (_snapping) _overlays.Show(_screens, _settings(), Win32WindowSystem.Cursor());
        else _overlays.Hide();
    }

    /// <summary>Redimensionar começa com o ponteiro na borda; mover, na barra de título.</summary>
    private static bool IsResize(WindowInfo window, PixelPoint cursor)
    {
        if (window.Maximized) return false;
        var bounds = window.Bounds;
        return cursor.X < bounds.X + 8 || cursor.X > bounds.Right - 8 ||
               cursor.Y > bounds.Bottom - 8 || cursor.Y < bounds.Y + 4;
    }
}
