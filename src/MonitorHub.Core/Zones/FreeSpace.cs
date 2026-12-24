namespace MonitorHub.Core.Zones;

public enum ScreenEdge
{
    Left,
    Top,
    Right,
    Bottom,
}

/// <summary>Faixa de ponta a ponta de uma tela, reservada no Windows como a barra de tarefas.</summary>
public readonly record struct Reservation(PixelRect Rect, ScreenEdge Edge);

/// <summary>Contas das áreas exclusivas: o que sobra livre e para onde vai uma janela que invadiu.</summary>
public static class FreeSpace
{
    /// <summary>Encostar ou passar poucos pixels não é invadir.</summary>
    public static bool Invades(PixelRect window, PixelRect block, int slack = 3) =>
        Math.Min(window.Right, block.Right) - Math.Max(window.X, block.X) > slack &&
        Math.Min(window.Bottom, block.Bottom) - Math.Max(window.Y, block.Y) > slack;

    /// <summary>Os maiores retângulos livres da área (podem se sobrepor entre si).</summary>
    public static IReadOnlyList<PixelRect> Around(PixelRect area, IEnumerable<PixelRect> blocks)
    {
        var free = new List<PixelRect> { area };
        foreach (var block in blocks)
        {
            var next = new List<PixelRect>();
            foreach (var rect in free)
            {
                if (rect.Overlap(block) == 0)
                {
                    next.Add(rect);
                    continue;
                }
                next.Add(rect with { Height = block.Y - rect.Y });
                next.Add(new PixelRect(rect.X, block.Bottom, rect.Width, rect.Bottom - block.Bottom));
                next.Add(rect with { Width = block.X - rect.X });
                next.Add(new PixelRect(block.Right, rect.Y, rect.Right - block.Right, rect.Height));
            }
            next.RemoveAll(r => r.Width <= 0 || r.Height <= 0);
            next = next.Distinct().ToList();
            free = next.Where(r => !next.Any(o => o != r && o.Overlap(r) == Size(r))).ToList();
        }
        return free;
    }

    /// <summary>A maior parte livre do retângulo; null se estiver todo ocupado.</summary>
    public static PixelRect? Trim(PixelRect rect, IEnumerable<PixelRect> blocks)
    {
        var free = Around(rect, blocks);
        return free.Count == 0 ? null : free.MaxBy(Size);
    }

    /// <summary>
    /// Novo lugar, dentro da área, para uma janela que invadiu um bloco: recorta (se ela foi redimensionada),
    /// desloca o mínimo ou, se não couber, encolhe. Null se não houver espaço livre.
    /// </summary>
    public static PixelRect? Avoid(PixelRect window, PixelRect area, IReadOnlyList<PixelRect> blocks, bool crop)
    {
        var free = Around(area, blocks);
        if (free.Count == 0) return null;
        if (crop)
        {
            var kept = free.MaxBy(window.Overlap);
            if (window.Overlap(kept) * 2 >= Size(window))
            {
                var (x, y) = (Math.Max(window.X, kept.X), Math.Max(window.Y, kept.Y));
                return new PixelRect(x, y, Math.Min(window.Right, kept.Right) - x, Math.Min(window.Bottom, kept.Bottom) - y);
            }
        }
        // Cabe inteira quando a parte aproveitada é a janela toda; entre iguais, vale a mais perto.
        return free.Select(rect => Fit(window, rect)).OrderByDescending(Size).ThenBy(r => Distance(r, window)).First();
    }

    /// <summary>Leva a janela para dentro do retângulo, encolhendo-a só se precisar.</summary>
    public static PixelRect Fit(PixelRect window, PixelRect inside)
    {
        var (width, height) = (Math.Min(window.Width, inside.Width), Math.Min(window.Height, inside.Height));
        return new PixelRect(
            Math.Clamp(window.X, inside.X, inside.Right - width),
            Math.Clamp(window.Y, inside.Y, inside.Bottom - height), width, height);
    }

    /// <summary>
    /// As faixas junto às bordas que os blocos ocupam de ponta a ponta. Vários blocos lado a lado
    /// também formam uma faixa.
    /// </summary>
    public static IReadOnlyList<Reservation> Strips(PixelRect area, IReadOnlyList<PixelRect> blocks)
    {
        var strips = new List<Reservation>();
        var left = area;
        while (Next(left, blocks) is { } strip)
        {
            strips.Add(strip);
            left = strip.Edge switch
            {
                ScreenEdge.Top => new PixelRect(left.X, strip.Rect.Bottom, left.Width, left.Bottom - strip.Rect.Bottom),
                ScreenEdge.Bottom => left with { Height = strip.Rect.Y - left.Y },
                ScreenEdge.Left => new PixelRect(strip.Rect.Right, left.Y, left.Right - strip.Rect.Right, left.Height),
                _ => left with { Width = strip.Rect.X - left.X },
            };
        }
        return strips;
    }

    private static Reservation? Next(PixelRect area, IReadOnlyList<PixelRect> blocks)
    {
        var found = blocks.SelectMany(b => new Reservation[]
            {
                new(area with { Height = b.Bottom - area.Y }, ScreenEdge.Top),
                new(new PixelRect(area.X, b.Y, area.Width, area.Bottom - b.Y), ScreenEdge.Bottom),
                new(area with { Width = b.Right - area.X }, ScreenEdge.Left),
                new(new PixelRect(b.X, area.Y, area.Right - b.X, area.Height), ScreenEdge.Right),
            })
            // A tela inteira não vira faixa: o Windows precisa de alguma área útil.
            .Where(s => s.Rect.Width > 0 && s.Rect.Height > 0 && Size(s.Rect) < Size(area) &&
                        blocks.Sum(s.Rect.Overlap) == Size(s.Rect))
            .ToList();
        return found.Count == 0 ? null : found.MaxBy(s => Size(s.Rect));
    }

    private static long Size(PixelRect rect) => (long)rect.Width * rect.Height;

    private static long Distance(PixelRect a, PixelRect b) => Math.Abs((long)a.X - b.X) + Math.Abs((long)a.Y - b.Y);
}
