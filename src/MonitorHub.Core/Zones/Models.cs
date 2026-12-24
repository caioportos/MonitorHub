namespace MonitorHub.Core.Zones;

/// <summary>Retângulo em pixels reais da área de trabalho do Windows.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public bool Contains(PixelPoint point) => point.X >= X && point.X < Right && point.Y >= Y && point.Y < Bottom;

    public long Overlap(PixelRect other)
    {
        long width = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        long height = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        return width > 0 && height > 0 ? width * height : 0;
    }
}

public readonly record struct PixelPoint(int X, int Y);

/// <summary>Área em frações (0 a 1) da área útil da tela, para valer em qualquer resolução.</summary>
public sealed record Zone(double X, double Y, double Width, double Height);

public sealed record ScreenInfo(string Id, string Label, PixelRect WorkArea, bool Primary)
{
    /// <summary>A tela inteira, com a barra de tarefas; vazio quando não informado.</summary>
    public PixelRect Bounds { get; init; }

    /// <summary>A área útil sem descontar as faixas exclusivas reservadas; vazio quando não há diferença.</summary>
    public PixelRect Usable { get; init; }

    /// <summary>Onde as áreas exclusivas são medidas.</summary>
    public PixelRect Full => Usable.Width > 0 ? Usable : WorkArea;
}

/// <summary>Uma janela comum de um programa.</summary>
public sealed record WindowInfo(
    nint Handle, string ProcessName, string Title, string? ExecutablePath, string? AppId,
    PixelRect Bounds, bool Minimized, bool Maximized);

public sealed class ScreenLayout
{
    public string ScreenId { get; set; } = "";
    public List<Zone> Zones { get; set; } = [];
}

/// <summary>Identifica um programa pelo nome do processo e, se preenchido, por um trecho do título.</summary>
public abstract class AppRule
{
    public string ProcessName { get; set; } = "";
    public string TitleContains { get; set; } = "";
    public string ScreenId { get; set; } = "";

    public bool Matches(WindowInfo window) =>
        ProcessName.Length > 0 &&
        string.Equals(ProcessName, window.ProcessName, StringComparison.OrdinalIgnoreCase) &&
        (TitleContains.Length == 0 || window.Title.Contains(TitleContains, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Um programa e a área em que ele fica.</summary>
public abstract class AppMatch : AppRule
{
    public int Zone { get; set; }
}

/// <summary>
/// Parte de uma tela em que só um programa entra. Sem programa escolhido, fica vazia: ninguém entra.
/// </summary>
public sealed class ExclusiveArea : AppRule
{
    /// <summary>Frações de <see cref="ScreenInfo.Full"/>.</summary>
    public Zone Area { get; set; } = new(0, 0, 1, 0.25);
    public bool Locked { get; set; } = true;

    public ExclusiveArea Clone() => (ExclusiveArea)MemberwiseClone();

    public bool SameAs(ExclusiveArea other) =>
        ZoneMath.Connection(ScreenId) == ZoneMath.Connection(other.ScreenId) && Area == other.Area &&
        ProcessName.Equals(other.ProcessName, StringComparison.OrdinalIgnoreCase) && TitleContains == other.TitleContains;

    public bool Collides(ExclusiveArea other) =>
        ZoneMath.Connection(ScreenId) == ZoneMath.Connection(other.ScreenId) && ZoneMath.Overlaps(Area, other.Area);
}

/// <summary>Programa que deve ficar sempre em uma área.</summary>
public sealed class FixedApp : AppMatch
{
    public bool Enabled { get; set; } = true;
}

/// <summary>Programa de um ambiente: sabe também como abri-lo.</summary>
public sealed class EnvironmentApp : AppMatch
{
    public string? ExecutablePath { get; set; }
    public string? AppId { get; set; }
    public string Arguments { get; set; } = "";
}

/// <summary>Conjunto de programas, posições e perfil de imagem aplicados de uma vez.</summary>
public sealed class WorkEnvironment
{
    public string Name { get; set; } = "";
    /// <summary>Índice do perfil de brilho; -1 não altera a imagem.</summary>
    public int Profile { get; set; } = -1;
    public Hotkey Hotkey { get; set; } = Hotkey.None;
    public List<EnvironmentApp> Apps { get; set; } = [];
    /// <summary>Áreas exclusivas que o ambiente liga; null não mexe nelas e uma lista vazia libera todas.</summary>
    public List<ExclusiveArea>? Exclusives { get; set; }
}

public sealed class WindowSettings
{
    public bool SnapOnDrag { get; set; } = true;
    public bool FixedAppsEnabled { get; set; } = true;
    /// <summary>Espaço entre as janelas, em pixels.</summary>
    public int Gap { get; set; }
    public List<ScreenLayout> Layouts { get; set; } = [];
    public List<FixedApp> FixedApps { get; set; } = [];
    public bool ExclusivesEnabled { get; set; } = true;
    public List<ExclusiveArea> Exclusives { get; set; } = [];
    public List<WorkEnvironment> Environments { get; set; } = [];

    public void Normalize()
    {
        Gap = Math.Clamp(Gap, 0, 40);
        Layouts ??= [];
        FixedApps ??= [];
        Environments ??= [];
        Layouts.RemoveAll(l => l?.ScreenId is null || l.Zones is null);
        foreach (var layout in Layouts)
            layout.Zones = layout.Zones.Where(z => z is not null).Select(ZoneMath.Clamp).Take(ZoneMath.MaxZones).ToList();
        FixedApps.RemoveAll(a => a is null);
        foreach (var app in FixedApps) FixApp(app);
        FixAreas(Exclusives ??= []);
        Environments.RemoveAll(e => e is null);
        foreach (var environment in Environments)
        {
            environment.Name ??= "";
            environment.Profile = Math.Clamp(environment.Profile, -1, AppConfig.ProfileCount - 1);
            environment.Hotkey ??= Hotkey.None;
            environment.Apps ??= [];
            environment.Apps.RemoveAll(a => a is null);
            foreach (var app in environment.Apps)
            {
                FixApp(app);
                app.Arguments ??= "";
            }
            if (environment.Exclusives is not null) FixAreas(environment.Exclusives);
        }

        static void Fix(AppRule app)
        {
            app.ProcessName ??= "";
            app.TitleContains ??= "";
            app.ScreenId ??= "";
        }

        static void FixApp(AppMatch app)
        {
            Fix(app);
            app.Zone = Math.Max(0, app.Zone);
        }

        static void FixAreas(List<ExclusiveArea> areas)
        {
            areas.RemoveAll(a => a?.Area is null);
            foreach (var area in areas)
            {
                Fix(area);
                area.Area = ZoneMath.Clamp(area.Area);
            }
            // Duas áreas bloqueadas não podem ocupar o mesmo lugar: vale a primeira.
            for (var i = 0; i < areas.Count; i++)
                if (areas.Take(i).Any(a => a.Locked && a.Collides(areas[i]))) areas[i].Locked = false;
        }
    }

    /// <summary>Bloqueia ou libera uma área exclusiva. Bloquear libera as que ocupam o mesmo lugar.</summary>
    public void SetLocked(ExclusiveArea area, bool locked)
    {
        if (locked)
            foreach (var other in Exclusives.Where(a => a != area && a.Collides(area))) other.Locked = false;
        area.Locked = locked;
    }

    /// <summary>Muda o lugar ou o tamanho de uma área. Se ela estiver bloqueada, libera as que passar a cobrir.</summary>
    public void Reshape(ExclusiveArea area, Zone zone)
    {
        area.Area = zone;
        if (area.Locked) SetLocked(area, true);
    }

    /// <summary>
    /// Desenhar sobre uma área bloqueada muda o tamanho dela (mantendo o programa) e substitui as demais que
    /// cobrir; em espaço livre, cria uma área nova.
    /// </summary>
    public ExclusiveArea DrawExclusive(string screenId, Zone zone)
    {
        var drawn = new ExclusiveArea { ScreenId = screenId, Area = zone };
        var covered = Exclusives.Where(a => a.Locked && a.Collides(drawn)).ToList();
        if (covered.Count > 0)
        {
            foreach (var extra in covered.Skip(1)) Exclusives.Remove(extra);
            covered[0].Area = zone;
            return covered[0];
        }
        Exclusives.Add(drawn);
        return drawn;
    }

    /// <summary>
    /// Liga as áreas guardadas em um ambiente e libera as outras. Nada é apagado: as que saem de uso
    /// continuam na lista, desbloqueadas.
    /// </summary>
    public void UseExclusives(IReadOnlyList<ExclusiveArea> saved)
    {
        foreach (var area in Exclusives) area.Locked = false;
        foreach (var area in saved)
        {
            var current = Exclusives.FirstOrDefault(a => a.SameAs(area));
            if (current is null) Exclusives.Add(current = area.Clone());
            current.Locked = true;
        }
        if (saved.Count > 0) ExclusivesEnabled = true;
    }

    /// <summary>Uma cópia das áreas em vigor, para guardar em um ambiente.</summary>
    public List<ExclusiveArea> CopyLocked() =>
        ExclusivesEnabled ? Exclusives.Where(a => a.Locked).Select(a => a.Clone()).ToList() : [];

    /// <summary>As áreas em vigor nas telas conectadas, em pixels.</summary>
    public IReadOnlyList<(ExclusiveArea Area, ScreenInfo Screen, PixelRect Rect)> LockedAreas(IReadOnlyList<ScreenInfo> screens)
    {
        if (!ExclusivesEnabled) return [];
        var result = new List<(ExclusiveArea, ScreenInfo, PixelRect)>();
        foreach (var area in Exclusives.Where(a => a.Locked))
            if (ZoneMath.FindScreen(screens, area.ScreenId) is { } screen)
                result.Add((area, screen, ZoneMath.ToPixels(area.Area, screen.Full, 0)));
        return result;
    }

    /// <summary>As áreas salvas da tela ou, se não houver, a divisão sugerida para o formato dela.</summary>
    public IReadOnlyList<Zone> ZonesFor(ScreenInfo screen) =>
        FindLayout(screen.Id)?.Zones ?? ZoneMath.DefaultFor(screen.WorkArea);

    private ScreenLayout? FindLayout(string screenId) =>
        Layouts.FirstOrDefault(l => l.ScreenId == screenId) ??
        Layouts.LastOrDefault(l => ZoneMath.Connection(l.ScreenId) == ZoneMath.Connection(screenId));

    /// <summary>Troca as áreas de uma tela, levando cada programa para a área nova mais parecida com a antiga.</summary>
    public void SetZones(ScreenInfo screen, IReadOnlyList<Zone> zones)
    {
        var old = ZonesFor(screen).ToList();
        var connection = ZoneMath.Connection(screen.Id);
        var apps = FixedApps.Cast<AppMatch>().Concat(Environments.SelectMany(e => e.Apps));
        if (zones.Count > 0)
        {
            foreach (var app in apps.Where(a => ZoneMath.Connection(a.ScreenId) == connection && a.Zone < old.Count))
                app.Zone = Math.Max(0, ZoneMath.Closest(zones, screen.WorkArea,
                    ZoneMath.ToPixels(old[app.Zone], screen.WorkArea, 0)));
        }

        // Uma divisão por conexão: assim um nome antigo da mesma tela não traz de volta áreas velhas.
        Layouts.RemoveAll(l => ZoneMath.Connection(l.ScreenId) == connection);
        Layouts.Add(new ScreenLayout { ScreenId = screen.Id, Zones = zones.ToList() });
    }
}
