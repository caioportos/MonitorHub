using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MonitorHub.App.Interop;
using MonitorHub.Core;
using MonitorHub.Core.Zones;

namespace MonitorHub.App.Views;

/// <summary>
/// Camadas de brilho das telas. Cada uma é uma janela parada, transparente para o mouse,
/// que cobre a tela inteira; só é redesenhada quando o valor muda.
/// </summary>
internal sealed class ScreenDimmer
{
    private static readonly Color Dark = Colors.Black;
    private static readonly Color Amber = Color.FromRgb(0x5A, 0x2C, 0x00);

    private readonly Dictionary<string, (Window Window, PixelRect Area)> _windows = [];
    private readonly DispatcherTimer _onTop = new() { Interval = TimeSpan.FromSeconds(2) };

    public ScreenDimmer()
    {
        // A barra de tarefas e outras janelas "sempre no topo" podem passar à frente; devolve a camada ao topo.
        _onTop.Tick += (_, _) =>
        {
            foreach (var (window, _) in _windows.Values) NativeMethods.KeepOnTop(window);
        };
    }

    public void Apply(IReadOnlyList<ScreenInfo> screens, IReadOnlyDictionary<string, ScreenLayer> layers)
    {
        var wanted = screens
            .Where(s => layers.TryGetValue(s.Id, out var layer) && layer.IsVisible)
            .ToDictionary(s => s.Id);

        foreach (var id in _windows.Keys.Where(id => !wanted.ContainsKey(id)).ToList())
        {
            _windows[id].Window.Close();
            _windows.Remove(id);
        }

        foreach (var (id, screen) in wanted)
        {
            var layer = layers[id];
            var area = screen.Bounds.Width > 0 ? screen.Bounds : screen.WorkArea;
            if (!_windows.TryGetValue(id, out var entry)) entry = (Create(), default);
            entry.Window.Background = new SolidColorBrush(layer.Warm ? Amber : Dark);
            entry.Window.Opacity = ScreenLayer.Opacity(layer.Brightness, layer.Warm);
            if (!entry.Window.IsVisible) entry.Window.Show();
            if (entry.Area != area) NativeMethods.Cover(entry.Window, area);
            NativeMethods.KeepOnTop(entry.Window);
            _windows[id] = (entry.Window, area);
        }

        if (_windows.Count > 0) _onTop.Start();
        else _onTop.Stop();
    }

    /// <summary>Fecha todas as camadas (ao sair).</summary>
    public void Clear()
    {
        _onTop.Stop();
        foreach (var (window, _) in _windows.Values) window.Close();
        _windows.Clear();
    }

    private static Window Create()
    {
        var window = new Window
        {
            Title = "MonitorHub: brilho da tela",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            Focusable = false,
            IsHitTestVisible = false,
        };
        NativeMethods.MakeOverlay(window);
        return window;
    }
}
