using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace MonitorHub.App.Interop;

internal static class NativeMethods
{
    private const int ExtendedStyle = -20;
    private const int Transparent = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;
    private const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, DoNotActivate = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLong(IntPtr window, int index, IntPtr value);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] public static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
    [DllImport("user32.dll")] public static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Permite que a execução já aberta traga a própria janela para a frente.</summary>
    public static void AllowAnyForeground() => AllowSetForegroundWindow(-1);

    public static void RoundCorners(Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var round = 2;
        _ = DwmSetWindowAttribute(handle, 33, ref round, sizeof(int)); // ignorado no Windows 10
    }

    /// <summary>A barra na tela não pode roubar o foco nem interceptar o mouse.</summary>
    public static void MakeOverlay(Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var style = GetWindowLong(handle, ExtendedStyle).ToInt64() | Transparent | ToolWindow | NoActivate;
        SetWindowLong(handle, ExtendedStyle, new IntPtr(style));
    }

    /// <summary>Recoloca a janela acima das outras "sempre no topo", sem ativá-la.</summary>
    public static void KeepOnTop(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero) SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, NoSize | NoMove | DoNotActivate);
    }

    /// <summary>Faz a janela cobrir um retângulo em pixels reais.</summary>
    public static void Cover(Window window, MonitorHub.Core.Zones.PixelRect area)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        // Duas passagens: ao mudar de tela, o WPF ajusta o tamanho à nova escala.
        for (var pass = 0; pass < 2; pass++)
            SetWindowPos(handle, IntPtr.Zero, area.X, area.Y, area.Width, area.Height, NoZOrder | DoNotActivate);
    }

    /// <summary>Posiciona em pixels reais, o que funciona com telas de escalas diferentes.</summary>
    public static void Place(Window window, Forms.Screen screen, Func<System.Drawing.Rectangle, int, int, (int X, int Y)> position)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        // Duas passagens: ao mudar de tela, a escala pode alterar o tamanho da janela.
        for (var pass = 0; pass < 2; pass++)
        {
            window.UpdateLayout();
            if (!GetWindowRect(handle, out var rect)) return;
            var (x, y) = position(screen.WorkingArea, rect.Right - rect.Left, rect.Bottom - rect.Top);
            SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, NoSize | NoZOrder | DoNotActivate);
        }
    }
}
