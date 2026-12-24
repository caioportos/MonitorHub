using MonitorHub.Core;
using MonitorHub.Core.Zones;
using static MonitorHub.Tests.Assert;

namespace MonitorHub.Tests;

internal sealed class FakeWindowSystem : IWindowSystem
{
    public static readonly ScreenInfo Wide = new("LG#1", "Tela 1", new PixelRect(0, 0, 3440, 1392), true);
    public static readonly ScreenInfo Tall = new("USB#2", "Tela 2", new PixelRect(3440, -383, 1080, 1872), false);

    public Dictionary<nint, WindowInfo> Open { get; } = [];
    public List<EnvironmentApp> Launched { get; } = [];
    public bool Refuse { get; set; }
    public bool LaunchFails { get; set; }
    public int Moves { get; private set; }

    /// <summary>Como o Windows: as faixas reservadas saem da área útil.</summary>
    public IReadOnlyList<ScreenInfo> Screens() => new[] { Wide, Tall }.Select(screen =>
    {
        var area = screen.WorkArea;
        foreach (var (rect, edge) in Strips.Where(s => s.Rect.Overlap(screen.WorkArea) > 0))
            area = FreeSpace.Around(area, [rect]).Single();
        return area == screen.WorkArea ? screen : screen with { WorkArea = area, Usable = screen.WorkArea };
    }).ToList();

    public IReadOnlyList<Reservation> Strips { get; private set; } = [];
    public bool RefuseStrips { get; set; }
    public HashSet<nint> Topmost { get; } = [];
    public HashSet<nint> Floating { get; } = [];

    public bool Reserve(IReadOnlyList<Reservation> strips)
    {
        if (RefuseStrips && strips.Count > 0) return false;
        Strips = strips;
        return true;
    }

    public bool SetTopmost(nint window, bool topmost) => topmost ? Topmost.Add(window) : Topmost.Remove(window);
    public IReadOnlyList<WindowInfo> Windows() => Open.Values.Where(w => !Floating.Contains(w.Handle)).ToList();
    public IReadOnlyList<WindowInfo> Panels() => Open.Values.Where(w => Floating.Contains(w.Handle)).ToList();
    public WindowInfo? Describe(nint window) => Floating.Contains(window) ? null : Open.GetValueOrDefault(window);
    public WindowInfo? DescribePanel(nint window) => Floating.Contains(window) ? Open.GetValueOrDefault(window) : null;

    public bool Place(nint window, PixelRect target)
    {
        if (Refuse) return false;
        Moves++;
        Open[window] = Open[window] with { Bounds = target, Maximized = false, Minimized = false };
        return true;
    }

    public List<nint> Raised { get; } = [];
    public void Raise(nint window) => Raised.Add(window);

    public void Launch(EnvironmentApp app)
    {
        if (LaunchFails) throw new FileNotFoundException("não existe");
        Launched.Add(app);
    }

    public nint Add(nint handle, string process, string title = "janela", PixelRect? bounds = null)
    {
        Open[handle] = new WindowInfo(handle, process, title, null, null,
            bounds ?? new PixelRect(100, 100, 800, 600), false, false);
        return handle;
    }

    public PixelRect Bounds(nint handle) => Open[handle].Bounds;
}

internal sealed class ZoneRig
{
    private readonly Queue<Action> _scheduled = new();

    public ZoneRig()
    {
        Engine = new ZoneEngine(System, () => Settings, (_, action) => _scheduled.Enqueue(action), () => Now);
        Engine.Problem += Problems.Add;
    }

    public FakeWindowSystem System { get; } = new();
    public WindowSettings Settings { get; } = new();
    public ZoneEngine Engine { get; }
    public List<string> Problems { get; } = [];
    public DateTime Now { get; set; } = new(2026, 1, 1);

    public void Tick()
    {
        for (var i = 0; i < 50 && _scheduled.Count > 0; i++) _scheduled.Dequeue()();
    }

    public PixelRect Zone(ScreenInfo screen, int index) =>
        ZoneMath.ToPixels(Settings.ZonesFor(screen)[index], screen.WorkArea, Settings.Gap);

    public ExclusiveArea Reserve(string process, ScreenInfo screen, Zone zone)
    {
        var area = Settings.DrawExclusive(screen.Id, zone);
        area.ProcessName = process;
        return area;
    }

    public FixedApp Fix(string process, ScreenInfo screen, int zone, string title = "")
    {
        var app = new FixedApp { ProcessName = process, ScreenId = screen.Id, Zone = zone, TitleContains = title };
        Settings.FixedApps.Add(app);
        return app;
    }
}

internal static class ZoneTests
{
    private static readonly ScreenInfo Wide = FakeWindowSystem.Wide, Tall = FakeWindowSystem.Tall;

    private static (string, Func<Task>) Test(string name, Action body) => (name, () =>
    {
        body();
        return Task.CompletedTask;
    });

    public static (string, Func<Task>)[] All =>
    [
        Test("divisões prontas cobrem a tela sem frestas nem sobras", () =>
        {
            foreach (var (name, zones) in ZoneMath.Presets)
            {
                var total = zones.Sum(z =>
                {
                    var r = ZoneMath.ToPixels(z, Wide.WorkArea, 0);
                    return (long)r.Width * r.Height;
                });
                Check(total == 3440L * 1392, $"{name} não cobre a tela: {total}");
            }
        }),
        Test("divisão sugerida combina com o formato da tela", () =>
        {
            Equal(3, ZoneMath.DefaultFor(Wide.WorkArea).Count);
            Equal(2, ZoneMath.DefaultFor(Tall.WorkArea).Count);
            Equal(new PixelRect(860, 0, 1720, 1392), ZoneMath.ToPixels(ZoneMath.DefaultFor(Wide.WorkArea)[1], Wide.WorkArea, 0));
        }),
        Test("escolhe a área sob o ponteiro e a mais parecida com a janela", () =>
        {
            var zones = ZoneMath.DefaultFor(Wide.WorkArea);
            Equal(0, ZoneMath.Hit(zones, Wide.WorkArea, new PixelPoint(10, 10)));
            Equal(2, ZoneMath.Hit(zones, Wide.WorkArea, new PixelPoint(3439, 1391)));
            Equal(-1, ZoneMath.Hit(zones, Wide.WorkArea, new PixelPoint(4000, 10)));
            Equal(1, ZoneMath.Closest(zones, Wide.WorkArea, new PixelRect(900, 20, 1600, 1300)));
        }),
        Test("trocar as áreas leva os programas para a mais parecida", () =>
        {
            var rig = new ZoneRig();
            var right = rig.Fix("spotify", Wide, 2);
            rig.Settings.SetZones(Wide, ZoneMath.Presets.First(p => p.Name == "Metades").Zones);
            Equal(1, right.Zone);
        }),
        Test("tela com outro identificador é reconhecida pelo modelo", () =>
        {
            Equal(Wide, ZoneMath.FindScreen([Wide, Tall], "LG#outra-porta"));
            Equal(null, ZoneMath.FindScreen([Wide, Tall], "DEL#9"));
        }),
        Test("áreas e programas acompanham a tela que mudou de nome", () =>
        {
            var settings = new WindowSettings();
            var before = Wide with { Id = "ABC1234#porta" };
            var after = Wide with { Id = "ABC0001#porta" };
            settings.SetZones(before, ZoneMath.Presets.First(p => p.Name == "⅔ + ⅓").Zones);
            var app = new FixedApp { ProcessName = "x", ScreenId = before.Id, Zone = 1 }; // o terço direito
            settings.FixedApps.Add(app);

            Equal(2, settings.ZonesFor(after).Count);
            Equal(after, ZoneMath.FindScreen([after, Tall], app.ScreenId));
            settings.SetZones(after, ZoneMath.Presets.First(p => p.Name == "Três colunas").Zones);
            Equal(1, settings.Layouts.Count);
            Equal(3, settings.ZonesFor(before).Count);
            Equal(2, app.Zone); // a área do terço direito continua sendo a da direita
        }),
        Test("app fixo abre na sua área", () =>
        {
            var rig = new ZoneRig();
            rig.Fix("Spotify", Wide, 2);
            var window = rig.System.Add(1, "spotify");
            rig.Engine.WindowAppeared(window);
            Equal(rig.Zone(Wide, 2), rig.System.Bounds(window));
        }),
        Test("app que se reposiciona ao abrir é levado de volta", () =>
        {
            var rig = new ZoneRig();
            rig.Fix("spotify", Wide, 0);
            var window = rig.System.Add(1, "spotify");
            rig.Engine.WindowAppeared(window);
            rig.System.Open[window] = rig.System.Open[window] with { Bounds = new PixelRect(5, 5, 300, 300) };
            rig.Tick();
            Equal(rig.Zone(Wide, 0), rig.System.Bounds(window));
        }),
        Test("outros programas não são tocados", () =>
        {
            var rig = new ZoneRig();
            rig.Fix("spotify", Wide, 0);
            rig.Engine.WindowAppeared(rig.System.Add(1, "notepad"));
            rig.Engine.Reapply();
            Equal(0, rig.System.Moves);
        }),
        Test("regra com título vence e vale quando o título aparece depois", () =>
        {
            var rig = new ZoneRig();
            rig.Fix("chrome", Wide, 0);
            rig.Fix("chrome", Tall, 1, "Agenda");
            var window = rig.System.Add(1, "chrome", "Agenda - Chrome");
            rig.Engine.WindowAppeared(window);
            Equal(rig.Zone(Tall, 1), rig.System.Bounds(window));

            var only = new ZoneRig();
            only.Fix("chrome", Wide, 2, "Agenda");
            var late = only.System.Add(2, "chrome", "carregando");
            only.Engine.WindowAppeared(late);
            Equal(0, only.System.Moves);
            only.System.Open[late] = only.System.Open[late] with { Title = "Agenda" };
            only.Engine.WindowAppeared(late);
            Equal(only.Zone(Wide, 2), only.System.Bounds(late));
        }),
        Test("pausado ou desativado não move nada", () =>
        {
            var rig = new ZoneRig();
            var rule = rig.Fix("spotify", Wide, 0);
            var window = rig.System.Add(1, "spotify");
            rig.Settings.FixedAppsEnabled = false;
            rig.Engine.WindowAppeared(window);
            rig.Engine.Reapply();
            rig.Settings.FixedAppsEnabled = true;
            rule.Enabled = false;
            rig.Engine.Reapply();
            Equal(0, rig.System.Moves);
        }),
        Test("arrastar sem Shift devolve; com Shift muda de área e fica", () =>
        {
            var rig = new ZoneRig();
            rig.Fix("spotify", Wide, 0);
            var window = rig.System.Add(1, "spotify");
            rig.Engine.WindowAppeared(window);

            var elsewhere = new PixelRect(1500, 200, 700, 500);
            rig.System.Open[window] = rig.System.Open[window] with { Bounds = elsewhere };
            rig.Engine.MoveEnded(window, false, new PixelPoint(1600, 210));
            Equal(rig.Zone(Wide, 0), rig.System.Bounds(window));

            rig.Engine.MoveEnded(window, true, new PixelPoint(3000, 500));
            Equal(rig.Zone(Wide, 2), rig.System.Bounds(window));
            rig.Engine.Reapply();
            Equal(rig.Zone(Wide, 2), rig.System.Bounds(window));
        }),
        Test("editar a regra vale também para a janela levada a outra área", () =>
        {
            var rig = new ZoneRig();
            var rule = rig.Fix("spotify", Wide, 0);
            var window = rig.System.Add(1, "spotify");
            rig.Engine.WindowAppeared(window);
            rig.Engine.MoveEnded(window, true, new PixelPoint(3000, 500));
            rule.Zone = 1;
            rig.Engine.RulesChanged();
            Equal(rig.Zone(Wide, 1), rig.System.Bounds(window));
        }),
        Test("soltar com Shift fora das áreas libera a janela", () =>
        {
            var rig = new ZoneRig();
            rig.Fix("spotify", Wide, 0);
            var window = rig.System.Add(1, "spotify");
            rig.Engine.WindowAppeared(window);
            rig.Engine.MoveEnded(window, true, new PixelPoint(9000, 9000));
            var free = new PixelRect(50, 60, 400, 400);
            rig.System.Open[window] = rig.System.Open[window] with { Bounds = free };
            rig.Engine.MoveEnded(window, false, new PixelPoint(60, 70));
            rig.Engine.Reapply();
            Equal(free, rig.System.Bounds(window));
        }),
        Test("qualquer janela encaixa com Shift", () =>
        {
            var rig = new ZoneRig();
            var window = rig.System.Add(1, "notepad");
            rig.Engine.MoveEnded(window, true, new PixelPoint(3500, 1000));
            Equal(rig.Zone(Tall, 1), rig.System.Bounds(window));
        }),
        Test("app fixo maximizado volta para a área", () =>
        {
            var rig = new ZoneRig();
            rig.Fix("spotify", Wide, 1);
            var window = rig.System.Add(1, "spotify");
            rig.Engine.WindowAppeared(window);
            rig.System.Open[window] = rig.System.Open[window] with { Maximized = true, Bounds = Wide.WorkArea };
            rig.Engine.WindowChanged(window);
            Equal(rig.Zone(Wide, 1), rig.System.Bounds(window));
        }),
        Test("programa que insiste em sair não gera vai e vem sem fim", () =>
        {
            var rig = new ZoneRig();
            rig.Fix("teimoso", Wide, 1);
            var window = rig.System.Add(1, "teimoso");
            rig.Engine.WindowAppeared(window);
            for (var i = 0; i < 100; i++)
            {
                rig.System.Open[window] = rig.System.Open[window] with { Maximized = true };
                rig.Engine.WindowChanged(window);
            }
            Check(rig.System.Moves <= 6, $"movimentos demais: {rig.System.Moves}");
        }),
        Test("janela comum encaixada continua livre depois", () =>
        {
            var rig = new ZoneRig();
            rig.Fix("spotify", Wide, 0);
            var window = rig.System.Add(1, "notepad");
            rig.Engine.MoveEnded(window, true, new PixelPoint(3000, 500));
            rig.Tick();

            var free = new PixelRect(300, 300, 640, 480);
            rig.System.Open[window] = rig.System.Open[window] with { Bounds = free };
            rig.Engine.MoveEnded(window, false, new PixelPoint(310, 310));
            rig.Engine.WindowRestored(window);
            rig.Engine.Reapply();
            Equal(free, rig.System.Bounds(window));

            rig.Engine.SendToZone(window, 1);
            rig.System.Open[window] = rig.System.Open[window] with { Maximized = true, Bounds = Wide.WorkArea };
            rig.Engine.WindowChanged(window);
            Check(rig.System.Open[window].Maximized, "uma janela comum deveria poder ser maximizada");
        }),
        Test("arrastar logo depois de abrir não é desfeito pela conferência", () =>
        {
            var rig = new ZoneRig();
            rig.Engine.Activate(new WorkEnvironment
            {
                Apps = [new EnvironmentApp { ProcessName = "novo", ScreenId = Wide.Id, Zone = 0 }],
            });
            var window = rig.System.Add(1, "novo");
            rig.Engine.WindowAppeared(window);
            var free = new PixelRect(900, 90, 500, 500);
            rig.System.Open[window] = rig.System.Open[window] with { Bounds = free };
            rig.Engine.MoveEnded(window, false, new PixelPoint(910, 100));
            rig.Tick();
            Equal(free, rig.System.Bounds(window));
        }),
        Test("duas janelas abertas pelo ambiente vão para áreas diferentes", () =>
        {
            var rig = new ZoneRig();
            rig.Engine.Activate(new WorkEnvironment
            {
                Apps =
                [
                    new EnvironmentApp { ProcessName = "chrome", ScreenId = Wide.Id, Zone = 0 },
                    new EnvironmentApp { ProcessName = "chrome", ScreenId = Wide.Id, Zone = 2 },
                ],
            });
            Equal(1, rig.System.Launched.Count);
            var first = rig.System.Add(1, "chrome");
            rig.Engine.WindowAppeared(first);
            var second = rig.System.Add(2, "chrome");
            rig.Engine.WindowAppeared(second);
            Equal(rig.Zone(Wide, 0), rig.System.Bounds(first));
            Equal(rig.Zone(Wide, 2), rig.System.Bounds(second));
        }),
        Test("atalhos enviam para a área e percorrem as telas", () =>
        {
            var rig = new ZoneRig();
            var window = rig.System.Add(1, "notepad");
            rig.Engine.SendToZone(window, 2);
            Equal(rig.Zone(Wide, 2), rig.System.Bounds(window));
            rig.Engine.CycleZone(window, 1);
            Equal(rig.Zone(Tall, 0), rig.System.Bounds(window));
            rig.Engine.CycleZone(window, -1);
            Equal(rig.Zone(Wide, 2), rig.System.Bounds(window));
            rig.Engine.SendToZone(window, 8); // área que não existe
            Equal(rig.Zone(Wide, 2), rig.System.Bounds(window));
        }),
        Test("ambiente posiciona o que está aberto e abre o que falta", () =>
        {
            var rig = new ZoneRig();
            var chrome = rig.System.Add(1, "chrome");
            var environment = new WorkEnvironment
            {
                Name = "Trabalho",
                Apps =
                [
                    new EnvironmentApp { ProcessName = "chrome", ScreenId = Wide.Id, Zone = 1 },
                    new EnvironmentApp { ProcessName = "whatsapp", ScreenId = Wide.Id, Zone = 0 },
                ],
            };
            rig.Engine.Activate(environment);
            Equal(rig.Zone(Wide, 1), rig.System.Bounds(chrome));
            Equal("whatsapp", rig.System.Launched.Single().ProcessName);

            var whatsapp = rig.System.Add(2, "WhatsApp");
            rig.Engine.WindowAppeared(whatsapp);
            Equal(rig.Zone(Wide, 0), rig.System.Bounds(whatsapp));
        }),
        Test("ambiente não espera para sempre por um programa", () =>
        {
            var rig = new ZoneRig();
            rig.Engine.Activate(new WorkEnvironment
            {
                Apps = [new EnvironmentApp { ProcessName = "lento", ScreenId = Wide.Id, Zone = 0 }],
            });
            rig.Now += TimeSpan.FromMinutes(5);
            rig.Engine.WindowAppeared(rig.System.Add(1, "lento"));
            Equal(0, rig.System.Moves);
        }),
        Test("duas janelas do mesmo programa vão para áreas diferentes", () =>
        {
            var rig = new ZoneRig();
            var first = rig.System.Add(1, "chrome");
            var second = rig.System.Add(2, "chrome");
            rig.Engine.Activate(new WorkEnvironment
            {
                Apps =
                [
                    new EnvironmentApp { ProcessName = "chrome", ScreenId = Wide.Id, Zone = 0 },
                    new EnvironmentApp { ProcessName = "chrome", ScreenId = Wide.Id, Zone = 2 },
                ],
            });
            Equal(rig.Zone(Wide, 0), rig.System.Bounds(first));
            Equal(rig.Zone(Wide, 2), rig.System.Bounds(second));
            Equal(0, rig.System.Launched.Count);
        }),
        Test("falhas ao abrir ou mover são avisadas", () =>
        {
            var rig = new ZoneRig();
            rig.System.LaunchFails = true;
            rig.Engine.Activate(new WorkEnvironment { Apps = [new EnvironmentApp { ProcessName = "sumido" }] });
            Equal(1, rig.Problems.Count);

            rig.System.Refuse = true;
            rig.Fix("admin", Wide, 0);
            var window = rig.System.Add(1, "admin");
            rig.Engine.WindowAppeared(window);
            rig.Engine.WindowRestored(window);
            Equal(2, rig.Problems.Count);
        }),
        Test("configuração da fase 1 ganha os campos novos", () =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"monitorhub-fase1-{Guid.NewGuid():N}.json");
            File.WriteAllText(path,
                """{ "Step": 7, "Hotkeys": { "BrightnessUp": { "Modifiers": 3, "VirtualKey": 38 } } }""");
            var store = new ConfigStore(path);
            var config = store.Load();
            Equal(7, config.Step);
            Check(config.Windows.SnapOnDrag && config.Windows.FixedApps.Count == 0, "padrões das janelas");
            Equal(new Hotkey(3, 0x70), config.Hotkeys[HotkeyAction.Zone1]);

            config.Windows.Environments.Add(new WorkEnvironment
            {
                Name = "A", Profile = 2, Hotkey = new Hotkey(7, 0x70),
                Apps = [new EnvironmentApp { ProcessName = "x", AppId = "Loja!App", Zone = 1 }],
            });
            config.Windows.SetZones(Wide, ZoneMath.Presets[0].Zones);
            store.Save(config);
            var loaded = store.Load();
            Equal("Loja!App", loaded.Windows.Environments[0].Apps[0].AppId);
            Equal(2, loaded.Windows.ZonesFor(Wide).Count);
            File.Delete(path);
        }),
    ];
}
