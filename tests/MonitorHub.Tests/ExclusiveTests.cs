using MonitorHub.Core;
using MonitorHub.Core.Zones;
using static MonitorHub.Tests.Assert;

namespace MonitorHub.Tests;

internal static class ExclusiveTests
{
    private static readonly ScreenInfo Wide = FakeWindowSystem.Wide, Tall = FakeWindowSystem.Tall;
    private static readonly Zone BottomQuarter = new(0, 0.75, 1, 0.25), Corner = new(0.75, 0.75, 0.25, 0.25);
    private static readonly PixelRect TallStrip = ZoneMath.ToPixels(BottomQuarter, Tall.WorkArea, 0);
    private static readonly PixelRect WideCorner = ZoneMath.ToPixels(Corner, Wide.WorkArea, 0);

    private static (string, Func<Task>) Test(string name, Action body) => (name, () =>
    {
        body();
        return Task.CompletedTask;
    });

    public static (string, Func<Task>)[] All =>
    [
        Test("faixa de ponta a ponta é reservada; canto não", () =>
        {
            Equal(new Reservation(TallStrip, ScreenEdge.Bottom), FreeSpace.Strips(Tall.WorkArea, [TallStrip]).Single());
            Equal(0, FreeSpace.Strips(Wide.WorkArea, [WideCorner]).Count);
            Equal(0, FreeSpace.Strips(Tall.WorkArea, [Tall.WorkArea]).Count);
        }),
        Test("áreas lado a lado formam uma faixa, e faixas de bordas diferentes se somam", () =>
        {
            var area = Wide.WorkArea;
            PixelRect Pixels(double x, double y, double w, double h) => ZoneMath.ToPixels(new Zone(x, y, w, h), area, 0);
            var pair = FreeSpace.Strips(area, [Pixels(0, 0, 1.0 / 3, 0.25), Pixels(1.0 / 3, 0, 2.0 / 3, 0.25)]);
            Equal(new Reservation(Pixels(0, 0, 1, 0.25), ScreenEdge.Top), pair.Single());

            var both = FreeSpace.Strips(area, [Pixels(0, 0, 0.25, 1), Pixels(0.25, 0.75, 0.75, 0.25)]);
            Check(both.Select(s => s.Edge).Order().SequenceEqual([ScreenEdge.Left, ScreenEdge.Bottom]), string.Join(' ', both));
            Equal(1, FreeSpace.Strips(area, [Pixels(0, 0, 1, 0.25), Pixels(0, 0.5, 0.5, 0.5)]).Count);
        }),
        Test("janela que invade é deslocada; se não couber, encolhe", () =>
        {
            var area = Wide.WorkArea;
            var small = new PixelRect(2500, 900, 800, 400);
            var moved = FreeSpace.Avoid(small, area, [WideCorner], crop: false)!.Value;
            Equal((800, 400), (moved.Width, moved.Height));
            Check(!FreeSpace.Invades(moved, WideCorner, 0), moved.ToString());

            var all = FreeSpace.Avoid(area, area, [WideCorner], crop: false)!.Value;
            Equal(new PixelRect(0, 0, 3440, 1044), all);

            var cropped = FreeSpace.Avoid(new PixelRect(2600, 100, 800, 1100), area, [WideCorner], crop: true)!.Value;
            Equal(new PixelRect(2600, 100, 800, 944), cropped);
            Equal(null, FreeSpace.Avoid(small, area, [area], crop: false));
        }),
        Test("o programa da área entra e fica no topo; os outros saem", () =>
        {
            var rig = new ZoneRig();
            rig.Reserve("SaudePC", Tall, BottomQuarter);
            var other = rig.System.Add(1, "chrome", bounds: new PixelRect(3500, 1000, 900, 400));
            var far = rig.System.Add(2, "notepad", bounds: new PixelRect(100, 100, 800, 600));
            var own = rig.System.Add(3, "saudepc");
            rig.Engine.Reapply();
            rig.Tick();
            Equal(TallStrip, rig.System.Bounds(own));
            Check(rig.System.Topmost.SetEquals([own]), "só o dono da área fica no topo");
            Check(!FreeSpace.Invades(rig.System.Bounds(other), TallStrip, 0), "o chrome ficou na área");
            Equal((900, 400), (rig.System.Bounds(other).Width, rig.System.Bounds(other).Height));
            Equal(new PixelRect(100, 100, 800, 600), rig.System.Bounds(far));
            Equal(1, rig.System.Strips.Count);
        }),
        Test("solta sobre a área, aberta nela ou movida por atalho: a janela sai", () =>
        {
            var rig = new ZoneRig();
            rig.Reserve("SaudePC", Wide, Corner);
            rig.Engine.Reapply();
            var inside = new PixelRect(2700, 1100, 600, 250);

            var window = rig.System.Add(1, "chrome", bounds: inside);
            rig.Engine.WindowAppeared(window);
            Check(!FreeSpace.Invades(rig.System.Bounds(window), WideCorner, 0), "ao abrir");

            rig.Engine.MoveStarted(window);
            rig.System.Open[window] = rig.System.Open[window] with { Bounds = inside };
            rig.Engine.WindowChanged(window);
            rig.Tick();
            Equal(inside, rig.System.Bounds(window)); // durante o arraste ninguém mexe
            rig.Engine.MoveEnded(window, shift: false, new PixelPoint(2800, 1110));
            Check(!FreeSpace.Invades(rig.System.Bounds(window), WideCorner, 0), "ao soltar");

            rig.Now += TimeSpan.FromMinutes(1);
            rig.System.Open[window] = rig.System.Open[window] with { Bounds = inside };
            rig.Engine.WindowChanged(window);
            rig.Tick();
            Check(!FreeSpace.Invades(rig.System.Bounds(window), WideCorner, 0), "sem arraste");
        }),
        Test("maximizada desvia do canto, mas a faixa fica por conta do Windows", () =>
        {
            var rig = new ZoneRig();
            rig.Reserve("a", Wide, Corner);
            rig.Reserve("b", Tall, BottomQuarter);
            var wide = rig.System.Add(1, "chrome", bounds: Wide.WorkArea);
            var tall = rig.System.Add(2, "chrome", bounds: Tall.WorkArea);
            foreach (var handle in new[] { wide, tall })
                rig.System.Open[handle] = rig.System.Open[handle] with { Maximized = true };
            rig.Engine.Reapply();
            Equal(new PixelRect(0, 0, 3440, 1044), rig.System.Bounds(wide));
            Check(rig.System.Open[tall].Maximized, "a maximizada da faixa não devia ser restaurada");
        }),
        Test("sem a reserva do Windows, a faixa ainda é protegida", () =>
        {
            var rig = new ZoneRig();
            rig.System.RefuseStrips = true;
            rig.Reserve("b", Tall, BottomQuarter);
            var tall = rig.System.Add(2, "chrome", bounds: Tall.WorkArea);
            rig.System.Open[tall] = rig.System.Open[tall] with { Maximized = true };
            rig.Engine.Reapply();
            rig.Tick();
            Equal(new PixelRect(Tall.WorkArea.X, Tall.WorkArea.Y, 1080, 1404), rig.System.Bounds(tall));
        }),
        Test("áreas comuns se ajustam ao que sobra", () =>
        {
            var rig = new ZoneRig();
            rig.Reserve("a", Tall, BottomQuarter);
            rig.Reserve("b", Wide, Corner);
            rig.Engine.Reapply();
            rig.Fix("fixo", Tall, 1);
            var pinned = rig.System.Add(1, "fixo");
            rig.Engine.WindowAppeared(pinned);
            Equal(new PixelRect(3440, -383 + 702, 1080, 702), rig.System.Bounds(pinned)); // metade do que sobrou

            var sent = rig.System.Add(2, "chrome");
            rig.Engine.SendToZone(sent, 2); // a coluna da direita, sem o canto
            Equal(new PixelRect(2580, 0, 860, 1044), rig.System.Bounds(sent));
        }),
        Test("o dono volta se for movido, e Shift o solta e o prende de novo", () =>
        {
            var rig = new ZoneRig();
            rig.Reserve("SaudePC", Wide, Corner);
            var own = rig.System.Add(1, "SaudePC");
            rig.Engine.Reapply();
            rig.Tick();
            var away = new PixelRect(100, 100, 700, 500);

            rig.System.Open[own] = rig.System.Open[own] with { Bounds = away };
            rig.Engine.MoveEnded(own, shift: false, new PixelPoint(200, 110));
            Equal(WideCorner, rig.System.Bounds(own));

            rig.Engine.MoveEnded(own, shift: true, new PixelPoint(200, 110));
            Equal(rig.Zone(Wide, 0), rig.System.Bounds(own));
            Equal(0, rig.System.Topmost.Count);

            rig.Engine.MoveEnded(own, shift: true, new PixelPoint(3000, 1200));
            Equal(WideCorner, rig.System.Bounds(own));
            Check(rig.System.Topmost.Contains(own), "devia voltar ao topo");
        }),
        Test("painel flutuante fica dentro da área sem mudar de tamanho", () =>
        {
            var rig = new ZoneRig();
            rig.Reserve("SaudePC", Tall, BottomQuarter);
            rig.System.Floating.UnionWith([1, 2]);
            var panel = rig.System.Add(1, "SaudePC", bounds: new PixelRect(3250, 6, 180, 240));
            var alien = rig.System.Add(2, "outro", bounds: new PixelRect(3500, 1200, 180, 240));
            rig.Engine.Reapply();
            Equal(new PixelRect(3440, TallStrip.Y, 180, 240), rig.System.Bounds(panel));
            Equal(new PixelRect(3500, 1200, 180, 240), rig.System.Bounds(alien));

            var chosen = new PixelRect(3900, TallStrip.Y + 50, 180, 240);
            rig.System.Open[panel] = rig.System.Open[panel] with { Bounds = chosen };
            rig.Engine.MoveEnded(panel, shift: false, new PixelPoint(3950, 1100));
            Equal(chosen, rig.System.Bounds(panel));
        }),
        Test("liberar devolve a faixa e o topo, e as janelas podem entrar", () =>
        {
            var rig = new ZoneRig();
            rig.Reserve("SaudePC", Tall, BottomQuarter);
            rig.System.Add(1, "SaudePC");
            rig.Engine.Reapply();
            rig.Settings.ExclusivesEnabled = false;
            rig.Engine.RulesChanged();
            rig.Tick();
            Equal(0, rig.System.Strips.Count);
            Equal(0, rig.System.Topmost.Count);
            var inside = new PixelRect(3500, 1100, 900, 300);
            var other = rig.System.Add(2, "chrome", bounds: inside);
            rig.Engine.WindowAppeared(other);
            rig.Engine.MoveEnded(other, shift: false, new PixelPoint(3600, 1110));
            Equal(inside, rig.System.Bounds(other));

            rig.Settings.ExclusivesEnabled = true;
            rig.Engine.RulesChanged();
            rig.Tick();
            rig.Engine.Release(); // ao sair
            Equal(0, rig.System.Strips.Count + rig.System.Topmost.Count);
        }),
        Test("programa com tamanho mínimo maior que o espaço não entra em vai e vem", () =>
        {
            var rig = new ZoneRig();
            rig.Reserve("a", Wide, new Zone(0.1, 0, 0.9, 1));
            var stubborn = rig.System.Add(1, "grande", bounds: new PixelRect(500, 100, 1000, 700));
            rig.Engine.Reapply();
            for (var i = 0; i < 100; i++)
            {
                rig.System.Open[stubborn] = rig.System.Open[stubborn] with { Bounds = new PixelRect(500, 100, 1000, 700) };
                rig.Engine.WindowChanged(stubborn);
                rig.Tick();
            }
            Check(rig.System.Moves <= 6, $"{rig.System.Moves} movimentos");
        }),
        Test("desenhar por cima muda o tamanho e mantém o programa", () =>
        {
            var settings = new WindowSettings();
            settings.DrawExclusive(Tall.Id, BottomQuarter).ProcessName = "SaudePC";
            settings.DrawExclusive(Tall.Id, new Zone(0, 0.5, 1, 0.5));
            Equal("SaudePC", settings.Exclusives.Single().ProcessName);
            Equal(0.5, settings.Exclusives.Single().Area.Height);
            settings.DrawExclusive(Wide.Id, BottomQuarter); // outra tela não interfere
            Equal(2, settings.Exclusives.Count);
        }),
        Test("medidas digitadas valem no pixel e continuam na borda", () =>
        {
            var screen = new PixelRect(3440, -210, 1080, 1872);
            PixelRect Pixels(Zone zone) => ZoneMath.ToPixels(zone, screen with { X = 0, Y = 0 }, 0);
            var right = new Zone(0.75, 0, 0.25, 1);
            for (var width = 54; width <= 1080; width++) // também depois de salvar e carregar
                Equal(new PixelRect(1080 - width, 0, width, 1872), Pixels(ZoneMath.Clamp(ZoneMath.Resize(right, screen, width: width))));

            var corner = ZoneMath.Resize(right, screen, height: 333);
            Equal(new PixelRect(810, 0, 270, 333), Pixels(corner));
            corner = ZoneMath.Resize(corner, screen, top: 1000);
            Equal(new PixelRect(810, 1000, 270, 333), Pixels(corner));
            Equal(new PixelRect(810, 1539, 270, 333), Pixels(ZoneMath.Resize(corner, screen, top: 5000)));
            Equal(new PixelRect(0, 1000, 1080, 333), Pixels(ZoneMath.Resize(corner, screen, width: 9999)));
            Equal(new PixelRect(1026, 1000, 54, 333), Pixels(ZoneMath.Resize(corner, screen, width: 1)));
        }),
        Test("aumentar uma área bloqueada libera as que ela cobrir", () =>
        {
            var settings = new WindowSettings();
            var bottom = settings.DrawExclusive(Tall.Id, BottomQuarter);
            var top = settings.DrawExclusive(Tall.Id, new Zone(0, 0, 1, 0.25));
            settings.Reshape(top, new Zone(0, 0, 1, 0.5));
            Check(top.Locked && bottom.Locked, "não se tocam");
            settings.Reshape(top, new Zone(0, 0, 1, 0.8));
            Check(top.Locked && !bottom.Locked, "a coberta devia ser liberada");
            settings.Reshape(bottom, new Zone(0, 0.5, 1, 0.5));
            Check(top.Locked && !bottom.Locked, "editar uma liberada não mexe nas outras");
        }),
        Test("ambiente liga as áreas guardadas sem apagar as outras", () =>
        {
            var settings = new WindowSettings();
            settings.DrawExclusive(Tall.Id, BottomQuarter).ProcessName = "SaudePC";
            var saved = settings.CopyLocked();
            settings.Exclusives[0].Area = new Zone(0, 0, 1, 0.25);
            settings.ExclusivesEnabled = false;

            settings.UseExclusives(saved);
            settings.UseExclusives(saved); // repetir não duplica
            Equal(2, settings.Exclusives.Count);
            Check(settings.ExclusivesEnabled && !settings.Exclusives[0].Locked && settings.Exclusives[1].Locked, "áreas erradas");
            Equal(BottomQuarter, settings.Exclusives[1].Area);

            settings.UseExclusives([]);
            Check(settings.Exclusives.All(a => !a.Locked), "devia liberar todas");
        }),
        Test("ambiente mantém o programa na área exclusiva dele", () =>
        {
            var rig = new ZoneRig();
            rig.Reserve("SaudePC", Wide, Corner);
            var open = rig.System.Add(1, "SaudePC");
            rig.Engine.Activate(new WorkEnvironment
            {
                Apps = [new EnvironmentApp { ProcessName = "SaudePC", ScreenId = Wide.Id, Zone = 0 }],
            });
            Equal(WideCorner, rig.System.Bounds(open));
        }),
        Test("áreas exclusivas são salvas, e as sobrepostas não valem juntas", () =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"monitorhub-exclusivas-{Guid.NewGuid():N}.json");
            var store = new ConfigStore(path);
            var config = new AppConfig().Normalize();
            config.Windows.DrawExclusive(Tall.Id, new Zone(0, 17.0 / 24, 1, 7.0 / 24)).ProcessName = "SaudePC";
            config.Windows.Environments.Add(new WorkEnvironment { Name = "A", Exclusives = config.Windows.CopyLocked() });
            config.Windows.Environments.Add(new WorkEnvironment { Name = "B" });
            store.Save(config);
            var loaded = store.Load().Windows;
            Equal("SaudePC", loaded.Exclusives.Single().ProcessName);
            Check(loaded.Exclusives[0].SameAs(loaded.Environments[0].Exclusives!.Single()), "cópia diferente");
            Equal(null, loaded.Environments[1].Exclusives);

            config.Windows.Exclusives.Add(new ExclusiveArea { ScreenId = Tall.Id, Area = BottomQuarter });
            store.Save(config);
            Check(store.Load().Windows.Exclusives.Select(a => a.Locked).SequenceEqual([true, false]), "sobrepostas");
            File.Delete(path);
        }),
    ];
}
