using System.Diagnostics;
using System.Runtime.InteropServices;
using MonitorHub.Core.Zones;
using MonitorHub.Desktop;
using static MonitorHub.Tests.Assert;
using Forms = System.Windows.Forms;

namespace MonitorHub.Tests;

/// <summary>
/// Testes com janelas de verdade. O próprio executável, chamado com "--window", faz o papel de
/// "outro programa". Somente essas janelas de teste são movidas.
/// </summary>
internal static class DesktopTests
{
    private const int ShowMaximized = 3, ShowMinimized = 6, Restore = 9;

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();

    /// <summary>Modo auxiliar: abre uma janela simples e fica aberto por no máximo um minuto.</summary>
    public static void RunWindow(string title, bool panel = false)
    {
        FreeConsole();
        var thread = new Thread(() =>
        {
            using var form = new Forms.Form
            {
                Text = title, Width = 500, Height = 400, StartPosition = Forms.FormStartPosition.CenterScreen,
            };
            if (panel)
            {
                form.FormBorderStyle = Forms.FormBorderStyle.FixedToolWindow;
                form.ShowInTaskbar = false;
                form.Size = new System.Drawing.Size(200, 150);
            }
            using var limit = new Forms.Timer { Interval = 60_000, Enabled = true };
            limit.Tick += (_, _) => form.Close();
            Forms.Application.Run(form);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }

    public static (string, Func<Task>)[] All =>
    [
        ("janela real preenche cada área de cada tela", () => OnUiThread(async () =>
        {
            var system = new Win32WindowSystem { IgnoredProcessId = -1 };
            using var form = new Forms.Form { Text = "MonitorHub teste de posição", Width = 500, Height = 400 };
            var events = new List<string>();
            var clock = Stopwatch.StartNew();
            form.Resize += (_, _) => events.Add($"{clock.ElapsedMilliseconds}ms {form.WindowState} {form.Bounds}");
            form.Show();
            await Task.Delay(300);

            var screens = system.Screens();
            Check(screens.Count > 0 && screens.All(s => s.Id.Length > 0), "sem telas");
            foreach (var screen in screens)
            foreach (var zone in ZoneMath.DefaultFor(screen.WorkArea))
            {
                var target = ZoneMath.ToPixels(zone, screen.WorkArea, 0);
                Check(system.Place(form.Handle, target), "o Windows recusou o movimento");
                await Task.Delay(250);
                system.Place(form.Handle, target); // segunda passagem, como faz o motor
                await Task.Delay(150);
                var actual = system.Describe(form.Handle)!.Bounds;
                Check(Near(actual, target), $"{screen.Label}: pedido {target}, obtido {actual}\n" +
                    $"  em primeiro plano: {system.Describe(Win32WindowSystem.ForegroundWindow())?.ProcessName}\n  " +
                    string.Join("\n  ", events.TakeLast(8)));
            }
        })),
        ("posicionar restaura uma janela minimizada ou maximizada", () => OnUiThread(async () =>
        {
            var system = new Win32WindowSystem { IgnoredProcessId = -1 };
            using var form = new Forms.Form { Text = "MonitorHub teste de restauração", Width = 500, Height = 400 };
            form.Show();
            await Task.Delay(300);
            var screen = system.Screens()[0];
            var target = ZoneMath.ToPixels(ZoneMath.DefaultFor(screen.WorkArea)[0], screen.WorkArea, 0);

            foreach (var state in new[] { ShowMinimized, ShowMaximized })
            {
                ShowWindow(form.Handle, state);
                await Task.Delay(400);
                system.Place(form.Handle, target);
                await Task.Delay(400);
                var window = system.Describe(form.Handle)!;
                Check(!window.Minimized && !window.Maximized && Near(window.Bounds, target),
                    $"estado {state}: minimizada={window.Minimized} maximizada={window.Maximized} {window.Bounds}");
            }
        })),
        ("diálogos e janelas auxiliares são ignorados", () => OnUiThread(async () =>
        {
            var system = new Win32WindowSystem { IgnoredProcessId = -1 };
            using var main = new Forms.Form { Text = "principal" };
            using var tool = new Forms.Form { Text = "ferramenta", FormBorderStyle = Forms.FormBorderStyle.FixedToolWindow, ShowInTaskbar = false };
            using var dialog = new Forms.Form { Text = "diálogo", ShowInTaskbar = false };
            main.Show();
            tool.Show();
            dialog.Show(main);
            await Task.Delay(300);
            Check(system.Describe(main.Handle) is not null, "janela comum ignorada");
            Equal(null, system.Describe(tool.Handle));
            Equal(null, system.Describe(dialog.Handle));
            Equal(null, new Win32WindowSystem().Describe(main.Handle)); // o próprio processo
        })),
        ("app fixo de outro processo: abre na área e volta após maximizar e minimizar", () => OnUiThread(async () =>
        {
            var title = "MonitorHub teste fixo " + Guid.NewGuid().ToString("N")[..6];
            using var desktop = new LiveDesktop();
            var screen = desktop.System.Screens()[0];
            desktop.Settings.FixedApps.Add(new FixedApp
            {
                ProcessName = Process.GetCurrentProcess().ProcessName, TitleContains = title, ScreenId = screen.Id, Zone = 0,
            });
            var expected = ZoneMath.ToPixels(desktop.Settings.ZonesFor(screen)[0], screen.WorkArea, 0);

            using var child = Process.Start(Environment.ProcessPath!, $"--window \"{title}\"");
            try
            {
                await desktop.ExpectAsync(title, expected, "ao abrir");
                await Task.Delay(1500); // fim da verificação de abertura
                var handle = desktop.Find(title)!.Handle;

                ShowWindow(handle, ShowMaximized);
                await desktop.ExpectAsync(title, expected, "depois de maximizar");

                await Task.Delay(500);
                SetWindowPos(handle, 0, expected.X + 200, expected.Y + 100, 400, 300, 0x14);
                ShowWindow(handle, ShowMinimized);
                await Task.Delay(500);
                ShowWindow(handle, Restore);
                await desktop.ExpectAsync(title, expected, "depois de minimizar e restaurar");
                Equal(0, desktop.Problems.Count);
            }
            finally
            {
                child.Kill();
            }
        })),
        ("ambiente abre o programa e o coloca na área", () => OnUiThread(async () =>
        {
            var title = "MonitorHub teste ambiente " + Guid.NewGuid().ToString("N")[..6];
            using var desktop = new LiveDesktop();
            var screen = desktop.System.Screens()[^1];
            var zone = desktop.Settings.ZonesFor(screen).Count - 1;
            var expected = ZoneMath.ToPixels(desktop.Settings.ZonesFor(screen)[zone], screen.WorkArea, 0);
            desktop.Engine.Activate(new WorkEnvironment
            {
                Apps =
                [
                    new EnvironmentApp
                    {
                        ProcessName = Process.GetCurrentProcess().ProcessName, TitleContains = title,
                        ExecutablePath = Environment.ProcessPath, Arguments = $"--window \"{title}\"",
                        ScreenId = screen.Id, Zone = zone,
                    },
                ],
            });
            try
            {
                await desktop.ExpectAsync(title, expected, "ao abrir pelo ambiente");
                Equal(0, desktop.Problems.Count);
            }
            finally
            {
                if (desktop.Find(title) is { } window) CloseOwner(window);
            }
        })),
        ("faixa reservada: a maximizada para na borda e tudo volta ao liberar", () => OnUiThread(async () =>
        {
            using var system = new Win32WindowSystem { IgnoredProcessId = -1 };
            var screen = system.Screens()[^1];
            using var form = new Forms.Form
            {
                Text = "MonitorHub teste de faixa", StartPosition = Forms.FormStartPosition.Manual,
                Bounds = new System.Drawing.Rectangle(screen.WorkArea.X + 50, screen.WorkArea.Y + 50, 500, 400),
            };
            form.Show();
            ShowWindow(form.Handle, ShowMaximized);
            await Task.Delay(400);
            foreach (var zone in new Zone[] { new(0, 0.75, 1, 0.25), new(0, 0, 1, 0.25), new(0, 0, 0.25, 1), new(0.75, 0, 0.25, 1) })
            {
                var strip = ZoneMath.ToPixels(zone, screen.WorkArea, 0);
                var left = FreeSpace.Around(screen.WorkArea, [strip]).Single();
                Check(system.Reserve(FreeSpace.Strips(screen.WorkArea, [strip])), "o Windows recusou a faixa");
                await Until(() => system.Screens()[^1].WorkArea == left, 3000, () => $"{left}: {system.Screens()[^1]}");
                Equal(screen.WorkArea, system.Screens()[^1].Full);
                await Until(() => Near(system.Describe(form.Handle)!.Bounds, left), 3000,
                    () => $"maximizada: esperado {left}, obtido {system.Describe(form.Handle)!.Bounds}");
                Check(system.Describe(form.Handle)!.Maximized, "devia continuar maximizada");
            }
            system.Reserve([]);
            await Until(() => system.Screens()[^1].WorkArea == screen.WorkArea, 3000, () => system.Screens()[^1].ToString());
        })),
        ("área exclusiva real: o dono fica no topo, os outros e o painel obedecem", () => OnUiThread(async () =>
        {
            var suffix = Guid.NewGuid().ToString("N")[..6];
            string owner = "MonitorHub teste dono " + suffix, other = "MonitorHub teste outro " + suffix,
                panel = "MonitorHub teste dono painel " + suffix;
            using var desktop = new LiveDesktop();
            var screen = desktop.System.Screens()[^1];
            var area = desktop.Settings.DrawExclusive(screen.Id, new Zone(0, 0.6, 1, 0.4));
            (area.ProcessName, area.TitleContains) = (Process.GetCurrentProcess().ProcessName, "MonitorHub teste dono");
            var rect = ZoneMath.ToPixels(area.Area, screen.Full, 0);
            desktop.Engine.Reapply();

            var children = new[] { ("--window", owner), ("--window", other), ("--panel", panel) }
                .Select(c => Process.Start(Environment.ProcessPath!, $"{c.Item1} \"{c.Item2}\"")).ToList();
            try
            {
                await desktop.ExpectAsync(owner, rect, "dono");
                PixelRect? Panel() => desktop.System.Panels().FirstOrDefault(p => p.Title == panel)?.Bounds;
                await Until(() => Panel() is { } p && p.Overlap(rect) == (long)p.Width * p.Height, 8000,
                    () => $"painel em {Panel()}, área {rect}");
                await Until(() => desktop.Find(other) is not null, 8000);
                var intruder = desktop.Find(other)!.Handle;
                Check(IsTopmost(desktop.Find(owner)!.Handle) && !IsTopmost(intruder), "ordem das janelas");

                await Task.Delay(800);
                SetWindowPos(intruder, 0, rect.X + 60, rect.Y + 60, 500, 400, 0x14);
                await Until(() => !FreeSpace.Invades(desktop.Find(other)!.Bounds, rect), 4000, () => desktop.Find(other)!.Bounds.ToString());

                await Task.Delay(500);
                ShowWindow(intruder, ShowMaximized);
                await Task.Delay(800);
                Check(desktop.Find(other) is { Maximized: true } w && !FreeSpace.Invades(w.Bounds, rect, 12), "maximizada: " + desktop.Find(other));

                desktop.Settings.ExclusivesEnabled = false;
                desktop.Engine.RulesChanged();
                await Until(() => desktop.System.Screens()[^1].WorkArea == screen.WorkArea, 3000);
                Check(!IsTopmost(desktop.Find(owner)!.Handle), "o dono devia sair do topo");
                Equal(0, desktop.Problems.Count);
            }
            finally
            {
                foreach (var child in children)
                {
                    child.Kill();
                    child.Dispose();
                }
            }
        })),
    ];

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLong(nint window, int index);

    private static bool IsTopmost(nint window) => (GetWindowLong(window, -20) & 0x8) != 0;

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    /// <summary>Encerra o processo dono da janela de teste (identificada pelo título único).</summary>
    private static void CloseOwner(WindowInfo window)
    {
        GetWindowThreadProcessId(window.Handle, out var id);
        using var process = Process.GetProcessById((int)id);
        process.Kill();
    }

    private static bool Near(PixelRect a, PixelRect b) =>
        Math.Abs(a.X - b.X) <= 3 && Math.Abs(a.Y - b.Y) <= 3 &&
        Math.Abs(a.Width - b.Width) <= 3 && Math.Abs(a.Height - b.Height) <= 3;

    /// <summary>Roda o teste em uma thread com fila de mensagens, como a da interface.</summary>
    private static Task OnUiThread(Func<Task> body)
    {
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            var context = new Forms.WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(context);
            context.Post(async _ =>
            {
                try
                {
                    await body();
                    done.SetResult();
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                }
                finally
                {
                    Forms.Application.ExitThread();
                }
            }, null);
            Forms.Application.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    /// <summary>Motor, janelas reais e avisos do Windows, ligados como no aplicativo.</summary>
    private sealed class LiveDesktop : IDisposable
    {
        private readonly WinEventWatcher _watcher = new();

        public LiveDesktop()
        {
            Engine = new ZoneEngine(new OnlyTests(System), () => Settings, (delay, action) =>
            {
                var timer = new Forms.Timer { Interval = (int)delay.TotalMilliseconds };
                timer.Tick += (_, _) =>
                {
                    timer.Dispose();
                    action();
                };
                timer.Start();
            });
            Engine.Problem += Problems.Add;
            _watcher.Appeared += Engine.WindowAppeared;
            _watcher.Disappeared += Engine.WindowDisappeared;
            _watcher.Restored += Engine.WindowRestored;
            _watcher.Changed += Engine.WindowChanged;
            _watcher.MoveStarted += Engine.MoveStarted;
        }

        public Win32WindowSystem System { get; } = new();
        public WindowSettings Settings { get; } = new();
        public ZoneEngine Engine { get; }
        public List<string> Problems { get; } = [];

        public WindowInfo? Find(string title) => System.Windows().FirstOrDefault(w => w.Title == title);

        public Task ExpectAsync(string title, PixelRect expected, string when) => Until(
            () => Find(title) is { Maximized: false, Minimized: false } w && Near(w.Bounds, expected), 12_000,
            () => $"{when}: esperado {expected}, obtido {Find(title)?.Bounds.ToString() ?? "sem janela"}");

        public void Dispose()
        {
            _watcher.Dispose();
            Engine.Release();
            System.Dispose();
        }
    }

    /// <summary>Esconde do motor as janelas de verdade do usuário, para o teste não movê-las.</summary>
    private sealed class OnlyTests(Win32WindowSystem system) : IWindowSystem
    {
        private static WindowInfo? Own(WindowInfo? window) =>
            window?.Title.StartsWith("MonitorHub teste", StringComparison.Ordinal) == true ? window : null;

        public IReadOnlyList<ScreenInfo> Screens() => system.Screens();
        public IReadOnlyList<WindowInfo> Windows() => system.Windows().Where(w => Own(w) is not null).ToList();
        public IReadOnlyList<WindowInfo> Panels() => system.Panels().Where(w => Own(w) is not null).ToList();
        public WindowInfo? Describe(nint window) => Own(system.Describe(window));
        public WindowInfo? DescribePanel(nint window) => Own(system.DescribePanel(window));
        public bool Place(nint window, PixelRect target) => system.Place(window, target);
        public void Raise(nint window) => system.Raise(window);
        public void Launch(EnvironmentApp app) => system.Launch(app);
        public bool SetTopmost(nint window, bool topmost) => system.SetTopmost(window, topmost);
        public bool Reserve(IReadOnlyList<Reservation> strips) => system.Reserve(strips);
    }
}
