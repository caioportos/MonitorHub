using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;
using MonitorHub.Core;

namespace MonitorHub.App.Interop;

/// <summary>Atalhos globais e avisos de que o PC ou a tela acordaram.</summary>
public sealed class SystemWatcher : IDisposable
{
    private const int HotkeyMessage = 0x0312, PowerMessage = 0x0218, PowerSettingChange = 0x8013;

    private readonly HwndSource _window;
    private readonly IntPtr _powerRegistration;
    private readonly Dictionary<int, Action> _registered = [];
    private bool _displayOn = true;

    public SystemWatcher()
    {
        _window = new HwndSource(new HwndSourceParameters("MonitorHub.Watcher") { Width = 0, Height = 0, WindowStyle = 0 });
        _window.AddHook(Handle);
        var consoleDisplayState = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
        _powerRegistration = NativeMethods.RegisterPowerSettingNotification(_window.Handle, ref consoleDisplayState, 0);
        SystemEvents.PowerModeChanged += OnPowerMode;
    }

    public event Action? Woke;

    /// <summary>Registra os atalhos e devolve os que o Windows recusou (já usados por outro programa).</summary>
    public IReadOnlyList<Hotkey> Register(IEnumerable<(Hotkey Hotkey, Action Run)> bindings)
    {
        Unregister();
        var refused = new List<Hotkey>();
        var id = 0;
        foreach (var (hotkey, run) in bindings)
        {
            if (hotkey.IsEmpty) continue;
            id++;
            if (NativeMethods.RegisterHotKey(_window.Handle, id, hotkey.Modifiers, hotkey.VirtualKey)) _registered[id] = run;
            else refused.Add(hotkey);
        }
        return refused;
    }

    public void Unregister()
    {
        foreach (var id in _registered.Keys) NativeMethods.UnregisterHotKey(_window.Handle, id);
        _registered.Clear();
    }

    private IntPtr Handle(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == HotkeyMessage)
        {
            if (_registered.TryGetValue(wParam.ToInt32(), out var run)) run();
            handled = true;
        }
        else if (message == PowerMessage && wParam.ToInt32() == PowerSettingChange && lParam != IntPtr.Zero)
        {
            // O estado vem depois do GUID (16 bytes) e do tamanho (4 bytes).
            var on = Marshal.ReadByte(lParam, 20) != 0;
            if (on && !_displayOn) Woke?.Invoke();
            _displayOn = on;
        }
        return IntPtr.Zero;
    }

    private void OnPowerMode(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Woke?.Invoke();
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerMode;
        Unregister();
        if (_powerRegistration != IntPtr.Zero) NativeMethods.UnregisterPowerSettingNotification(_powerRegistration);
        _window.Dispose();
    }
}
