namespace MonitorHub.Core.Zones;

/// <summary>Contas com áreas: conversão para pixels, escolha por ponto ou sobreposição e divisões prontas.</summary>
public static class ZoneMath
{
    public const int MaxZones = 9;
    private const double Third = 1.0 / 3;

    public static IReadOnlyList<(string Name, IReadOnlyList<Zone> Zones)> Presets { get; } =
    [
        ("Metades", Columns(0.5, 0.5)),
        ("⅔ + ⅓", Columns(2 * Third, Third)),
        ("⅓ + ⅔", Columns(Third, 2 * Third)),
        ("25 · 50 · 25", Columns(0.25, 0.5, 0.25)),
        ("Três colunas", Columns(Third, Third, Third)),
        ("Grade 2 × 2", [new(0, 0, 0.5, 0.5), new(0.5, 0, 0.5, 0.5), new(0, 0.5, 0.5, 0.5), new(0.5, 0.5, 0.5, 0.5)]),
        ("2 linhas", [new(0, 0, 1, 0.5), new(0, 0.5, 1, 0.5)]),
        ("3 linhas", [new(0, 0, 1, Third), new(0, Third, 1, Third), new(0, 2 * Third, 1, Third)]),
    ];

    private static IReadOnlyList<Zone> Columns(params double[] widths)
    {
        var zones = new List<Zone>();
        double x = 0;
        foreach (var width in widths)
        {
            zones.Add(new Zone(x, 0, width, 1));
            x += width;
        }
        return zones;
    }

    public static IReadOnlyList<Zone> DefaultFor(PixelRect area)
    {
        var name = area.Height > area.Width ? "2 linhas"
            : area.Width >= area.Height * 2 ? "25 · 50 · 25"
            : "Metades";
        return Presets.First(p => p.Name == name).Zones;
    }

    public static Zone Clamp(Zone zone)
    {
        var x = Math.Clamp(zone.X, 0, 0.95);
        var y = Math.Clamp(zone.Y, 0, 0.95);
        return new Zone(x, y, Math.Clamp(zone.Width, 0.05, 1 - x), Math.Clamp(zone.Height, 0.05, 1 - y));
    }

    /// <summary>
    /// Muda, em pixels a partir do canto da tela, só as medidas informadas, ajustando-as para a área caber.
    /// Ao mudar o tamanho, uma área encostada na borda direita ou de baixo continua encostada nela.
    /// </summary>
    public static Zone Resize(Zone zone, PixelRect screen, int? left = null, int? top = null, int? width = null, int? height = null)
    {
        var rect = ToPixels(zone, screen with { X = 0, Y = 0 }, 0);
        var (x, w) = Side(rect.X, rect.Width, screen.Width, left, width);
        var (y, h) = Side(rect.Y, rect.Height, screen.Height, top, height);
        return new Zone((double)x / screen.Width, (double)y / screen.Height, (double)w / screen.Width, (double)h / screen.Height);

        static (int Start, int Size) Side(int start, int size, int total, int? newStart, int? newSize)
        {
            if (newSize is { } wanted)
            {
                var atEnd = start > 0 && start + size >= total;
                size = Math.Clamp(wanted, Smallest(total), total);
                start = atEnd ? total - size : Math.Min(start, total - size);
            }
            return (Math.Clamp(newStart ?? start, 0, total - size), size);
        }
    }

    /// <summary>O menor tamanho de uma área em um lado da tela, em pixels (o mesmo limite de <see cref="Clamp"/>).</summary>
    public static int Smallest(int total) => (int)Math.Ceiling(total * 0.05);

    public static bool Overlaps(Zone a, Zone b)
    {
        const double slack = 0.001; // encostar não é cobrir
        return a.X < b.X + b.Width - slack && b.X < a.X + a.Width - slack &&
               a.Y < b.Y + b.Height - slack && b.Y < a.Y + a.Height - slack;
    }

    public static PixelRect ToPixels(Zone zone, PixelRect area, int gap)
    {
        // Arredonda as bordas (e não as larguras) para áreas vizinhas se encontrarem sem frestas.
        int Edge(double fraction, int size) => (int)Math.Round(fraction * size, MidpointRounding.AwayFromZero);
        var left = area.X + Edge(zone.X, area.Width);
        var top = area.Y + Edge(zone.Y, area.Height);
        var right = area.X + Edge(zone.X + zone.Width, area.Width);
        var bottom = area.Y + Edge(zone.Y + zone.Height, area.Height);
        var half = gap / 2;
        return new PixelRect(left + half, top + half, Math.Max(1, right - left - 2 * half), Math.Max(1, bottom - top - 2 * half));
    }

    /// <summary>A menor área que contém o ponto, ou -1.</summary>
    public static int Hit(IReadOnlyList<Zone> zones, PixelRect area, PixelPoint point)
    {
        var best = -1;
        var smallest = double.MaxValue;
        for (var i = 0; i < zones.Count; i++)
        {
            var size = zones[i].Width * zones[i].Height;
            if (size < smallest && ToPixels(zones[i], area, 0).Contains(point)) (best, smallest) = (i, size);
        }
        return best;
    }

    /// <summary>A área mais parecida com o retângulo (maior parte em comum sobre a união), ou -1.</summary>
    public static int Closest(IReadOnlyList<Zone> zones, PixelRect area, PixelRect window)
    {
        var best = -1;
        var score = 0.0;
        for (var i = 0; i < zones.Count; i++)
        {
            var zone = ToPixels(zones[i], area, 0);
            var common = zone.Overlap(window);
            if (common == 0) continue;
            var union = (long)zone.Width * zone.Height + (long)window.Width * window.Height - common;
            var similarity = (double)common / union;
            if (similarity > score) (best, score) = (i, similarity);
        }
        return best;
    }

    /// <summary>A tela onde está a maior parte do retângulo; na falta, a principal.</summary>
    public static ScreenInfo? ScreenOf(IReadOnlyList<ScreenInfo> screens, PixelRect window) =>
        screens.Where(s => s.Full.Overlap(window) > 0).MaxBy(s => s.Full.Overlap(window))
        ?? screens.FirstOrDefault(s => s.Primary) ?? screens.FirstOrDefault();

    /// <summary>
    /// A parte do identificador "MODELO#conexão" que indica a saída de vídeo. O modelo informado pelo
    /// monitor pode mudar (o mesmo aparelho pode se apresentar com códigos diferentes); a conexão permanece.
    /// </summary>
    public static string Connection(string id) => id[(id.IndexOf('#') + 1)..];

    /// <summary>
    /// Acha a tela salva: pelo identificador; se ele mudou, pela mesma conexão; por fim, pelo mesmo
    /// modelo (outra porta ou cabo).
    /// </summary>
    public static ScreenInfo? FindScreen(IReadOnlyList<ScreenInfo> screens, string id)
    {
        var exact = screens.FirstOrDefault(s => s.Id == id);
        if (exact is not null) return exact;
        var model = id.Split('#')[0];
        return Only(s => Connection(s.Id) == Connection(id)) ?? Only(s => s.Id.Split('#')[0] == model);

        ScreenInfo? Only(Func<ScreenInfo, bool> same)
        {
            var found = screens.Where(same).ToList();
            return found.Count == 1 ? found[0] : null;
        }
    }
}
