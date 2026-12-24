using System.Diagnostics;
using System.Text;
using MonitorHub.Core.Zones;
using Forms = System.Windows.Forms;

namespace MonitorHub.Desktop;

/// <summary>Janelas e telas reais. As coordenadas exigem um processo com "PerMonitorV2".</summary>
public sealed class Win32WindowSystem : IWindowSystem, IDisposable
{
    private readonly EdgeStrips _strips = new();

    private static readonly HashSet<string> ShellClasses =
        ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow"];

    /// <summary>Por padrão as janelas do próprio aplicativo são ignoradas.</summary>
    public int IgnoredProcessId { get; init; } = Environment.ProcessId;

    public IReadOnlyList<ScreenInfo> Screens()
    {
        var screens = Forms.Screen.AllScreens
            .OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y)
            .ToList();
        return screens.Select((screen, index) =>
        {
            var area = WorkArea(screen);
            var label = $"Tela {index + 1}: {screen.Bounds.Width}×{screen.Bounds.Height}" +
                        (screen.Primary ? " (principal)" : "");
            var full = screen.Bounds;
            return new ScreenInfo(StableId(screen.DeviceName), label,
                area, screen.Primary)
            {
                Bounds = new PixelRect(full.X, full.Y, full.Width, full.Height),
                Usable = _strips.Undo(area, new PixelRect(full.X, full.Y, full.Width, full.Height)),
            };
        }).ToList();
    }

    /// <summary>Lida direto do Windows: o valor de Forms.Screen pode demorar a acompanhar uma mudança.</summary>
    private static PixelRect WorkArea(Forms.Screen screen)
    {
        var info = new Native.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MonitorInfo>() };
        var center = new Native.Point
        {
            X = screen.Bounds.X + screen.Bounds.Width / 2, Y = screen.Bounds.Y + screen.Bounds.Height / 2,
        };
        var area = screen.WorkingArea;
        return Native.GetMonitorInfo(Native.MonitorFromPoint(center, 2), ref info)
            ? new PixelRect(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top)
            : new PixelRect(area.X, area.Y, area.Width, area.Height);
    }

    public bool Reserve(IReadOnlyList<Reservation> strips) => _strips.Set(strips);

    public void Dispose() => _strips.Dispose();

    /// <summary>"MODELO#instância": o nome \\.\DISPLAYn pode mudar a cada reconexão.</summary>
    private static string StableId(string deviceName)
    {
        var device = new Native.DisplayDevice { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.DisplayDevice>() };
        if (Native.EnumDisplayDevices(deviceName, 0, ref device, 1))
        {
            var parts = device.DeviceId.Split('#');
            if (parts.Length >= 3) return parts[1] + "#" + parts[2];
        }
        return deviceName;
    }

    public IReadOnlyList<WindowInfo> Windows() => All(Describe);

    public IReadOnlyList<WindowInfo> Panels() => All(DescribePanel);

    private static List<WindowInfo> All(Func<nint, WindowInfo?> describe)
    {
        var windows = new List<WindowInfo>();
        Native.EnumWindows((handle, _) =>
        {
            if (describe(handle) is { } window) windows.Add(window);
            return true;
        }, 0);
        return windows;
    }

    public WindowInfo? Describe(nint window) => Describe(window, panel: false);

    public WindowInfo? DescribePanel(nint window) => Describe(window, panel: true);

    private WindowInfo? Describe(nint window, bool panel)
    {
        if (window == 0 || !Native.IsWindow(window) || !Native.IsWindowVisible(window)) return null;
        if (Native.GetAncestor(window, Native.GaRoot) != window) return null;

        // Diálogos, menus, dicas e janelas auxiliares ficam onde o programa os colocou.
        var style = (long)Native.GetWindowLong(window, Native.GwlStyle);
        var extended = (long)Native.GetWindowLong(window, Native.GwlExStyle);
        if ((extended & (Native.WsExToolWindow | Native.WsExNoActivate)) != 0 != panel) return null;
        // Muitos painéis pertencem a uma janela oculta, só para não aparecerem na barra de tarefas.
        var owner = Native.GetWindow(window, Native.GwOwner);
        if (owner != 0 && (extended & Native.WsExAppWindow) == 0 && !(panel && !Native.IsWindowVisible(owner))) return null;
        if (!panel && (style & Native.WsCaption) != Native.WsCaption && (style & Native.WsThickFrame) == 0) return null;
        if (Native.DwmGetWindowAttribute(window, Native.DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return null;

        var title = Text(window);
        if (title.Length == 0 || ShellClasses.Contains(ClassName(window))) return null;

        Native.GetWindowThreadProcessId(window, out var processId);
        if (processId == IgnoredProcessId) return null;
        var (path, appId) = ProcessDetails(processId);

        // Aplicativos da Loja podem aparecer dentro de uma moldura de outro processo.
        if (path is not null && Path.GetFileName(path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            uint inner = 0;
            Native.EnumChildWindows(window, (child, _) =>
            {
                Native.GetWindowThreadProcessId(child, out var id);
                if (id == processId || ClassName(child) != "Windows.UI.Core.CoreWindow") return true;
                inner = id;
                return false;
            }, 0);
            if (inner == 0) return null; // ainda carregando
            (path, appId) = ProcessDetails(inner);
        }

        var name = path is null ? ProcessNameOf(processId) : Path.GetFileNameWithoutExtension(path);
        if (name is null) return null;

        var minimized = Native.IsIconic(window);
        var bounds = VisibleBounds(window);
        return new WindowInfo(window, name, title, path, appId, bounds, minimized, Native.IsZoomed(window));
    }

    public bool Place(nint window, PixelRect target)
    {
        if (!Native.IsWindow(window) || Native.IsHungAppWindow(window)) return true; // sem o que fazer
        if (Native.IsIconic(window) || Native.IsZoomed(window)) Native.ShowWindow(window, Native.SwShowNoActivate);

        // A janela tem bordas invisíveis; compensa para a parte visível preencher a área.
        int left = 0, top = 0, right = 0, bottom = 0;
        if (Native.GetWindowRect(window, out var outer) &&
            Native.DwmGetWindowAttribute(window, Native.DwmwaExtendedFrameBounds, out Native.Rect frame, 16) == 0)
        {
            left = Math.Clamp(frame.Left - outer.Left, 0, 40);
            top = Math.Clamp(frame.Top - outer.Top, 0, 40);
            right = Math.Clamp(outer.Right - frame.Right, 0, 40);
            bottom = Math.Clamp(outer.Bottom - frame.Bottom, 0, 40);
        }

        return Native.SetWindowPos(window, 0, target.X - left, target.Y - top,
            target.Width + left + right, target.Height + top + bottom,
            Native.SwpNoZOrder | Native.SwpNoActivate | Native.SwpNoOwnerZOrder);
    }

    public bool SetTopmost(nint window, bool topmost)
    {
        if (!Native.IsWindow(window) || Native.IsHungAppWindow(window)) return false;
        if (((long)Native.GetWindowLong(window, Native.GwlExStyle) & Native.WsExTopmost) != 0 == topmost) return false;
        return Native.SetWindowPos(window, topmost ? Native.HwndTopmost : Native.HwndNotTopmost, 0, 0, 0, 0,
            Native.SwpNoMove | Native.SwpNoSize | Native.SwpNoActivate | Native.SwpNoOwnerZOrder);
    }

    public void Raise(nint window)
    {
        if (!Native.IsWindow(window) || Native.IsHungAppWindow(window)) return;
        if (((long)Native.GetWindowLong(window, Native.GwlExStyle) & Native.WsExTopmost) != 0) return;
        // Um programa em segundo plano só consegue subir uma janela passando-a pelo "sempre no topo".
        const uint flags = Native.SwpNoMove | Native.SwpNoSize | Native.SwpNoActivate | Native.SwpNoOwnerZOrder;
        Native.SetWindowPos(window, Native.HwndTopmost, 0, 0, 0, 0, flags);
        Native.SetWindowPos(window, Native.HwndNotTopmost, 0, 0, 0, 0, flags);
    }

    public void Launch(EnvironmentApp app)
    {
        ProcessStartInfo start;
        if (!string.IsNullOrEmpty(app.AppId))
        {
            // Aplicativos da Loja não podem ser abertos pelo caminho do executável.
            start = new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + app.AppId);
        }
        else if (app.ExecutablePath is { } path && File.Exists(path))
        {
            start = new ProcessStartInfo(path, app.Arguments) { WorkingDirectory = Path.GetDirectoryName(path)! };
        }
        else
        {
            throw new FileNotFoundException("O programa não foi encontrado.", app.ExecutablePath);
        }
        start.UseShellExecute = true;
        Process.Start(start)?.Dispose();
    }

    public static nint ForegroundWindow() => Native.GetForegroundWindow();

    public static bool ShiftIsDown() => (Native.GetAsyncKeyState(Native.VkShift) & 0x8000) != 0;

    public static PixelPoint Cursor()
    {
        Native.GetCursorPos(out var point);
        return new PixelPoint(point.X, point.Y);
    }

    private static PixelRect VisibleBounds(nint window)
    {
        if (Native.DwmGetWindowAttribute(window, Native.DwmwaExtendedFrameBounds, out Native.Rect rect, 16) != 0)
            Native.GetWindowRect(window, out rect);
        return new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    private static string Text(nint window)
    {
        var text = new StringBuilder(512);
        Native.GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    private static string ClassName(nint window)
    {
        var text = new StringBuilder(256);
        Native.GetClassName(window, text, text.Capacity);
        return text.ToString();
    }

    private static (string? Path, string? AppId) ProcessDetails(uint processId)
    {
        var process = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, processId);
        if (process == 0) return (null, null);
        try
        {
            var path = new StringBuilder(1024);
            var size = (uint)path.Capacity;
            var found = Native.QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString() : null;

            uint length = 512;
            var id = new StringBuilder((int)length);
            var appId = Native.GetApplicationUserModelId(process, ref length, id) == 0 ? id.ToString() : null;
            return (found, appId);
        }
        finally
        {
            Native.CloseHandle(process);
        }
    }

    private static string? ProcessNameOf(uint processId)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // o processo já terminou
        }
    }
}
