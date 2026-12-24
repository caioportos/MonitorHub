using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using MonitorHub.App.Interop;
using MonitorHub.App.Views;
using MonitorHub.Core;
using MonitorHub.Core.Zones;
using MonitorHub.Desktop;

namespace MonitorHub.App;

public partial class App : Application
{
    private readonly ConfigStore _store = ConfigStore.Default();
    private readonly ZoneOverlays _overlays = new();
    private readonly Win32WindowSystem _windows = new();
    private ScreenDimmer? _dimmer;
    private DispatcherTimer? _saveSoon;
    private Mutex? _singleInstance;
    private EventWaitHandle? _openRequest; // sinalizado por uma segunda execução
    private RegisteredWaitHandle? _openWait;
    private AppConfig _config = null!;
    private ZoneEngine _engine = null!;
    private WinEventWatcher? _windowEvents;
    private TrayIcon? _tray;
    private SystemWatcher? _watcher;
    private FlyoutWindow? _flyout;
    private OsdWindow _osd = null!;
    private HubWindow? _hub;
    private bool _capturingHotkey;
    private int _preview;
    private int _displayChange;

    private void Save() => _store.Save(_config);

    /// <summary>Executa uma vez, depois de um intervalo, na thread da interface.</summary>
    private static void Schedule(TimeSpan delay, Action action)
    {
        var timer = new DispatcherTimer { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write("unhandled: " + args.Exception);
            args.Handled = true;
        };

        // --snapshot <pasta>: gera imagens das janelas, sem conectar nem gravar nada.
        if (e.Args is ["--snapshot", var folder])
        {
            Snapshot(folder);
            Shutdown();
            return;
        }

        // "--background" é usado ao iniciar com o Windows: só o ícone, sem abrir a janela.
        var background = e.Args.Contains(StartupEntry.BackgroundArgument);
        _singleInstance = new Mutex(true, "MonitorHub.SingleInstance", out var first);
        _openRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "MonitorHub.Open");
        if (!first)
        {
            // Já está rodando: pede à primeira execução que mostre a janela.
            if (!background)
            {
                NativeMethods.AllowAnyForeground();
                _openRequest.Set();
            }
            Shutdown();
            return;
        }

        // Três números: com quatro, o registro confundiria a versão com um IP e a esconderia.
        Log.Write("start " + typeof(App).Assembly.GetName().Version?.ToString(3) +
                  (background ? " (with Windows)" : " (opened by the user)"));
        _config = _store.Load();
        if (_config.StartWithWindows is null)
        {
            _config.StartWithWindows = StartupEntry.IsRegistered;
            Save();
        }
        StartupEntry.Apply(_config.StartWithWindows.Value);
        _osd = new OsdWindow { Seconds = _config.OsdSeconds };
        _flyout = new FlyoutWindow(_config, Save, _windows.Screens);
        _dimmer = new ScreenDimmer();
        _saveSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveSoon.Tick += (_, _) =>
        {
            _saveSoon.Stop();
            Save();
        };
        _tray = new TrayIcon();
        _watcher = new SystemWatcher();

        _tray.BuildMenu(_config);
        _tray.Clicked += _flyout.Toggle;
        _tray.ProfileChosen += ApplyProfile;
        _tray.PageChosen += OpenHub;
        _tray.LogChosen += OpenLog;
        _tray.ExitChosen += Shutdown;
        _tray.EnvironmentChosen += ActivateEnvironment;
        _tray.ToggleFixedChosen += ToggleFixedApps;
        _tray.ToggleExclusivesChosen += ToggleExclusives;
        _flyout.SettingsRequested += () => OpenHub(HubPage.Areas);
        _flyout.ProfileChosen += ApplyProfile;
        _flyout.ProfilesChanged += () =>
        {
            _tray.BuildMenu(_config);
            _hub?.RefreshProfiles();
        };
        _flyout.EnvironmentChosen += ActivateEnvironment;
        _flyout.ZonesRequested += () => OpenHub(HubPage.Areas);
        _flyout.ToggleFixedRequested += ToggleFixedApps;
        _flyout.ToggleExclusivesRequested += ToggleExclusives;
        _flyout.ScreenLayersChanged += OnScreenLayersChanged;
        ApplyScreenLayers();

        StartZones();

        _watcher.Woke += () => Schedule(TimeSpan.FromSeconds(4), _engine.Reapply);
        RegisterHotkeys();

        _openWait = ThreadPool.RegisterWaitForSingleObject(_openRequest,
            (_, _) => Dispatcher.BeginInvoke(() => OpenHub(HubPage.Areas)), null, Timeout.Infinite, false);
        if (!background) OpenHub(HubPage.Areas);
    }

    private void StartZones()
    {
        _engine = new ZoneEngine(_windows, () => _config.Windows, Schedule);
        _engine.Problem += message => _tray!.Notify(message);
        var drag = new DragSnap(_engine, _windows, () => _config.Windows, _overlays, Schedule);

        _windowEvents = new WinEventWatcher();
        _windowEvents.Appeared += _engine.WindowAppeared;
        _windowEvents.Disappeared += _engine.WindowDisappeared;
        _windowEvents.Restored += _engine.WindowRestored;
        _windowEvents.Changed += _engine.WindowChanged;
        _windowEvents.MoveStarted += _engine.MoveStarted;
        _windowEvents.MoveStarted += drag.Started;
        _windowEvents.MoveEnded += drag.Ended;

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Schedule(TimeSpan.FromSeconds(1), _engine.Reapply);
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        var change = ++_displayChange;
        _overlays.Clear();
        _engine.ReleaseStrips(); // foram medidas para a disposição anterior das telas
        ApplyScreenLayers();
        Schedule(TimeSpan.FromSeconds(2), () =>
        {
            if (change != _displayChange) return; // o Windows avisa várias vezes: vale a última
            _engine.Reapply();
            ApplyScreenLayers(); // as telas podem levar um tempo para assumir a posição final
            _flyout?.RefreshScreenLayers();
            _hub?.Reload();
        });
    });

    private void ApplyScreenLayers() => _dimmer?.Apply(_windows.Screens(), _config.ScreenLayers);

    /// <summary>Brilho ou tom de uma tela mudou em uma das janelas.</summary>
    private void OnScreenLayersChanged()
    {
        ApplyScreenLayers();
        _flyout?.RefreshScreenLayers();
        _hub?.RefreshScreenLayers();
        _saveSoon!.Stop();
        _saveSoon.Start(); // o controle desliza: grava uma vez só, quando parar
    }

    /// <summary>Muda o brilho da tela onde está o mouse.</summary>
    private void StepBrightness(int delta)
    {
        var pointer = Win32WindowSystem.Cursor();
        var screens = _windows.Screens();
        var screen = screens.FirstOrDefault(s => (s.Bounds.Width > 0 ? s.Bounds : s.WorkArea).Contains(pointer))
                     ?? screens.FirstOrDefault(s => s.Primary);
        if (screen is null) return;
        var layer = _config.Layer(screen.Id);
        layer.Brightness = ScreenLayer.Clamp(layer.Brightness + delta);
        OnScreenLayersChanged();
        _osd.ShowValue($"Brilho · {screen.Label.Split(':')[0]}", layer.Brightness);
    }

    private void OnHotkey(HotkeyAction action)
    {
        var window = Win32WindowSystem.ForegroundWindow();
        switch (action)
        {
            case HotkeyAction.BrightnessUp: StepBrightness(_config.Step); break;
            case HotkeyAction.BrightnessDown: StepBrightness(-_config.Step); break;
            case HotkeyAction.Profile1: ApplyProfile(0); break;
            case HotkeyAction.Profile2: ApplyProfile(1); break;
            case HotkeyAction.Profile3: ApplyProfile(2); break;
            case HotkeyAction.ZonePrevious: _engine.CycleZone(window, -1); break;
            case HotkeyAction.ZoneNext: _engine.CycleZone(window, 1); break;
            case HotkeyAction.Zone1: _engine.SendToZone(window, 0); break;
            case HotkeyAction.Zone2: _engine.SendToZone(window, 1); break;
            case HotkeyAction.Zone3: _engine.SendToZone(window, 2); break;
            case HotkeyAction.Zone4: _engine.SendToZone(window, 3); break;
            case HotkeyAction.ToggleFixedApps: ToggleFixedApps(); break;
            case HotkeyAction.ToggleExclusives: ToggleExclusives(); break;
        }
    }

    private void ApplyProfile(int index)
    {
        if (index < 0 || index >= _config.Profiles.Count) return;
        var profile = _config.Profiles[index];
        _osd.ShowMessage(profile.ScreenBrightness.Count == 0
            ? $"Perfil {profile.Name} ainda vazio: use Guardar atual na aba Brilho"
            : "Perfil " + profile.Name);
        if (_config.ApplyScreens(profile)) OnScreenLayersChanged();
    }

    private void ActivateEnvironment(WorkEnvironment environment)
    {
        if (environment.Profile >= 0) ApplyProfile(environment.Profile);
        _osd.ShowMessage("Ambiente " + environment.Name);
        if (environment.Exclusives is { } areas)
        {
            _config.Windows.UseExclusives(areas);
            OnWindowsChanged();
            _hub?.Reload();
        }
        _engine.Activate(environment);
    }

    private void ToggleFixedApps()
    {
        _config.Windows.FixedAppsEnabled = !_config.Windows.FixedAppsEnabled;
        OnWindowsChanged();
        _hub?.Reload();
        _osd.ShowMessage(_config.Windows.FixedAppsEnabled ? "Apps fixos ligados" : "Apps fixos pausados");
    }

    private void ToggleExclusives()
    {
        var windows = _config.Windows;
        if (!windows.Exclusives.Any(a => a.Locked))
        {
            _osd.ShowMessage("Nenhuma área exclusiva bloqueada");
            return;
        }
        windows.ExclusivesEnabled = !windows.ExclusivesEnabled;
        OnWindowsChanged();
        _hub?.Reload();
        _osd.ShowMessage(windows.ExclusivesEnabled ? "Áreas exclusivas bloqueadas" : "Áreas exclusivas liberadas");
    }

    private void OnSettingsChanged()
    {
        Save();
        _tray!.BuildMenu(_config);
        _flyout!.BuildProfiles();
        _flyout.BuildEnvironments();
        RegisterHotkeys();
    }

    private void OnWindowsChanged()
    {
        OnSettingsChanged();
        _engine.RulesChanged();
    }

    private void RegisterHotkeys()
    {
        // Com um campo de atalho em uso, as combinações precisam chegar até ele.
        if (_capturingHotkey)
        {
            _watcher!.Unregister();
            return;
        }
        var bindings = _config.Hotkeys
            .Select(pair => (pair.Value, (Action)(() => OnHotkey(pair.Key))))
            .Concat(_config.Windows.Environments.Select(env => (env.Hotkey, (Action)(() => ActivateEnvironment(env)))));
        var refused = _watcher!.Register(bindings);
        if (refused.Count == 0) return;
        var keys = string.Join(", ", refused.Select(HotkeyBox.Describe));
        Log.Write("hotkeys refused: " + keys);
        _tray!.Notify($"Outro programa já usa: {keys}. Troque o atalho no MonitorHub.");
    }

    private void OpenHub(HubPage page)
    {
        _flyout!.Hide();
        if (_hub is null)
        {
            _hub = new HubWindow(_config, _windows);
            _hub.SettingsChanged += OnSettingsChanged;
            _hub.WindowsChanged += OnWindowsChanged;
            _hub.LogRequested += OpenLog;
            _hub.ProfileChosen += ApplyProfile;
            _hub.ScreenLayersChanged += OnScreenLayersChanged;
            _hub.PreviewRequested += PreviewZones;
            _hub.ActivateRequested += ActivateEnvironment;
            _hub.CapturingHotkey += capturing =>
            {
                _capturingHotkey = capturing;
                RegisterHotkeys();
            };
            _hub.Closed += (_, _) =>
            {
                _hub = null;
                _capturingHotkey = false;
                RegisterHotkeys();
            };
        }
        _hub.ShowPage(page);
        _hub.Show();
        if (_hub.WindowState == WindowState.Minimized) _hub.WindowState = WindowState.Normal;
        _hub.Activate();
    }

    private void PreviewZones()
    {
        var current = ++_preview;
        _overlays.Show(_windows.Screens(), _config.Windows, null);
        Schedule(TimeSpan.FromSeconds(2.5), () =>
        {
            if (current == _preview) _overlays.Hide();
        });
    }

    private static void OpenLog()
    {
        Log.Write("log opened from the menu");
        Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { Log.FilePath } });
    }

    private void Snapshot(string folder)
    {
        Directory.CreateDirectory(folder);
        var config = new AppConfig().Normalize();
        var screen = _windows.Screens()[0];
        config.Windows.FixedApps.Add(new FixedApp { ProcessName = "Spotify", ScreenId = screen.Id, Zone = 2 });
        config.Windows.DrawExclusive(screen.Id, new Zone(0.75, 0.75, 0.25, 0.25)).ProcessName = "SaudePC";
        config.Windows.Environments.Add(new WorkEnvironment
        {
            Exclusives = config.Windows.CopyLocked(),
            Name = "Trabalho", Profile = 0, Hotkey = new Hotkey(7, 0x70),
            Apps =
            [
                new EnvironmentApp { ProcessName = "chrome", ScreenId = screen.Id, Zone = 1 },
                new EnvironmentApp { ProcessName = "WhatsApp", ScreenId = screen.Id, Zone = 0 },
            ],
        });

        var flyout = new FlyoutWindow(config, () => { }, _windows.Screens);
        Render(flyout, Path.Combine(folder, "painel.png"));
        flyout.CloseForGood();

        var osd = new OsdWindow();
        osd.ShowValue("Brilho", 65);
        Render(osd, Path.Combine(folder, "barra.png"));
        osd.Close();

        var hub = new HubWindow(config, _windows);
        string[] files = ["brilho", "areas", "exclusivas", "fixos", "ambientes", "atalhos"];
        for (var i = 0; i < files.Length; i++)
        {
            hub.ShowPage((HubPage)i);
            Render(hub, Path.Combine(folder, files[i] + ".png"));
        }
        hub.Close();

        var overlay = new Window
        {
            Width = screen.WorkArea.Width / 4.0, Height = screen.WorkArea.Height / 4.0, WindowStyle = WindowStyle.None,
            SizeToContent = SizeToContent.Manual,
            Content = ZoneOverlays.Draw(screen, config.Windows.ZonesFor(screen), 0, 1,
                config.Windows.LockedAreas([screen]).Select(a => (a.Area.ProcessName, a.Rect)).ToList()),
        };
        Render(overlay, Path.Combine(folder, "encaixe.png"));
        overlay.Close();
    }

    private static void Render(Window window, string path)
    {
        if (!window.IsVisible) window.Show();
        window.UpdateLayout();
        var root = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        if (_saveSoon?.IsEnabled == true)
        {
            _saveSoon.Stop();
            Save();
        }
        _dimmer?.Clear();
        _windowEvents?.Dispose();
        _engine?.Release();
        _windows.Dispose();
        _watcher?.Dispose();
        _tray?.Dispose();
        _flyout?.CloseForGood();
        _openWait?.Unregister(null);
        _openRequest?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
