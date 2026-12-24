namespace MonitorHub.Core.Zones;

/// <summary>O que o motor precisa do Windows. Nos testes é substituído por uma simulação.</summary>
public interface IWindowSystem
{
    IReadOnlyList<ScreenInfo> Screens();
    IReadOnlyList<WindowInfo> Windows();
    /// <summary>Null se não for uma janela comum, visível, de outro programa.</summary>
    WindowInfo? Describe(nint window);
    /// <summary>Move a janela (restaurando-a, se preciso). False se o Windows não permitir.</summary>
    bool Place(nint window, PixelRect target);
    /// <summary>Traz a janela para a frente sem mudar o foco.</summary>
    void Raise(nint window);
    void Launch(EnvironmentApp app);
    /// <summary>Painéis flutuantes (janelas auxiliares com título), que não contam como janelas comuns.</summary>
    IReadOnlyList<WindowInfo> Panels();
    WindowInfo? DescribePanel(nint window);
    /// <summary>Liga ou desliga "sempre no topo". True se isso mudou alguma coisa.</summary>
    bool SetTopmost(nint window, bool topmost);
    /// <summary>Troca as faixas descontadas da área útil das telas. False se o Windows recusar.</summary>
    bool Reserve(IReadOnlyList<Reservation> strips);
}

/// <summary>
/// Encaixa janelas em áreas e abre ambientes (posicionamento único) e mantém os apps fixos
/// em suas áreas (posicionamento permanente). Também guarda as áreas exclusivas: mantém nelas o programa
/// escolhido e tira de lá os outros. Deve ser usado sempre pela mesma thread.
/// </summary>
public sealed class ZoneEngine(
    IWindowSystem system, Func<WindowSettings> settings, Action<TimeSpan, Action> schedule, Func<DateTime>? clock = null)
{
    /// <summary>Uma área comum ou, se preenchida, uma exclusiva.</summary>
    private sealed record Target(string ScreenId, int Zone, ExclusiveArea? Exclusive = null);

    private sealed record Pending(EnvironmentApp App, DateTime Until, HashSet<nint> Done);

    private static readonly TimeSpan LaunchWait = TimeSpan.FromSeconds(45);

    private readonly Func<DateTime> _clock = clock ?? (() => DateTime.UtcNow);
    private readonly HashSet<nint> _seen = [];
    // Apps fixos que o usuário levou a outra área (valor) ou soltou até serem fechados (null).
    private readonly Dictionary<nint, Target?> _moved = [];
    // Número do último posicionamento de cada janela: confirmações antigas são descartadas.
    private readonly Dictionary<nint, int> _latest = [];
    private readonly Dictionary<nint, List<DateTime>> _recent = [];
    private readonly HashSet<string> _reported = [];
    private readonly List<Pending> _pending = [];
    // Janelas que o motor colocou "sempre no topo" e precisa devolver ao normal.
    private readonly HashSet<nint> _topped = [];
    // Janelas que mudaram e serão conferidas em instantes.
    private readonly HashSet<nint> _checking = [];
    private IReadOnlyList<Reservation> _strips = [];
    private (nint Handle, PixelRect Bounds, bool Maximized) _dragging;
    private int _sequence;

    public event Action<string>? Problem;

    private bool FixedActive => settings().FixedAppsEnabled && settings().FixedApps.Any(a => a.Enabled);

    private bool ExclusiveActive => settings().ExclusivesEnabled && settings().Exclusives.Any(a => a.Locked);

    /// <summary>As regras ou áreas foram editadas: valem de novo, mesmo para janelas levadas a outro lugar.</summary>
    public void RulesChanged()
    {
        _moved.Clear();
        Reapply();
    }

    /// <summary>
    /// Reposiciona os apps fixos e refaz as áreas exclusivas. Usado ao iniciar e quando as telas mudam ou
    /// o PC acorda.
    /// </summary>
    public void Reapply()
    {
        _recent.Clear();
        _reported.Clear();
        Arrange(3);
    }

    /// <summary>
    /// Devolve as faixas ao Windows, para medir de novo as telas (que mudaram) antes do próximo Reapply.
    /// </summary>
    public void ReleaseStrips()
    {
        if (_strips.Count == 0) return;
        _strips = [];
        system.Reserve([]);
    }

    /// <summary>Desfaz tudo o que ficaria no Windows depois de o aplicativo sair.</summary>
    public void Release()
    {
        ReleaseStrips();
        foreach (var handle in _topped) system.SetTopmost(handle, false);
        _topped.Clear();
    }

    private void Arrange(int passes)
    {
        var areas = LockedAreas();
        var strips = areas.GroupBy(a => a.Screen)
            .SelectMany(g => FreeSpace.Strips(g.Key.Full, g.Select(a => a.Rect).ToList())).ToList();
        var changed = !strips.SequenceEqual(_strips);
        if (changed)
        {
            if (!system.Reserve(strips))
            {
                // Sem a reserva as janelas continuam sendo afastadas, uma a uma.
                Log.Write("the system refused the reserved strips");
                system.Reserve([]);
                strips = [];
            }
            _strips = strips;
        }

        foreach (var handle in _topped.ToList())
        {
            var window = system.Describe(handle) ?? system.DescribePanel(handle);
            // Null pode ser só uma janela em outra área de trabalho virtual.
            if (window is null ? !ExclusiveActive : LockTarget(window)?.Exclusive is null) Untop(handle);
        }
        foreach (var window in system.Windows()) Settle(window);
        if (areas.Count > 0)
            foreach (var panel in system.Panels()) Contain(panel);
        // O Windows ajusta a área útil e as janelas maximizadas logo depois da reserva: confere de novo.
        if (changed && passes > 1) schedule(TimeSpan.FromMilliseconds(600), () => Arrange(passes - 1));
    }

    public void WindowAppeared(nint handle)
    {
        _pending.RemoveAll(p => p.Until < _clock());
        // Sem apps fixos, áreas exclusivas nem ambiente abrindo, não há motivo para examinar janelas.
        if (_seen.Contains(handle) || (!FixedActive && !ExclusiveActive && _pending.Count == 0)) return;
        if (system.Describe(handle) is not { } window)
        {
            if (ExclusiveActive && system.DescribePanel(handle) is { } panel) Contain(panel);
            return;
        }

        // Entre entradas iguais de um ambiente, cada janela nova vai para a que ainda recebeu menos.
        var waiting = _pending.Where(p => p.App.Matches(window) && !p.Done.Contains(handle)).MinBy(p => p.Done.Count);
        Target? target = null;
        if (waiting is not null)
        {
            waiting.Done.Add(handle);
            target = LockTarget(window) is { Exclusive: not null } own ? own : new Target(waiting.App.ScreenId, waiting.App.Zone);
            if (target.Exclusive is null && Rule(window) is not null) _moved[handle] = target;
        }
        target ??= LockTarget(window);
        if (target is null)
        {
            // O título pode mudar e passar a valer depois. Arrastando, espera o usuário soltar.
            if (handle != _dragging.Handle) Evict(window, crop: false);
            return;
        }

        _seen.Add(handle);
        if (window.Minimized) return;
        var sequence = Place(handle, target);
        // Vários programas restauram a própria posição logo depois de abrir.
        schedule(TimeSpan.FromMilliseconds(900), () => Confirm(handle, target, sequence));
    }

    public void WindowDisappeared(nint handle)
    {
        _seen.Remove(handle);
        _moved.Remove(handle);
        _latest.Remove(handle);
        _recent.Remove(handle);
        _topped.Remove(handle);
        if (_dragging.Handle == handle) _dragging = default;
    }

    /// <summary>A janela voltou de minimizada.</summary>
    public void WindowRestored(nint handle) => Return(handle);

    /// <summary>
    /// Chamado a cada mudança de posição. Interessa quando um app fixo é maximizado e, havendo áreas
    /// exclusivas, quando qualquer janela para em um lugar novo.
    /// </summary>
    public void WindowChanged(nint handle)
    {
        if (handle == _dragging.Handle) return;
        // São muitos avisos por segundo: um só exame, depois que a janela sossegar.
        if (ExclusiveActive && _checking.Add(handle))
            schedule(TimeSpan.FromMilliseconds(200), () =>
            {
                _checking.Remove(handle);
                if (ExclusiveActive && handle != _dragging.Handle) Guard(handle);
            });
        if (!_seen.Contains(handle)) return;
        if (system.Describe(handle) is { Maximized: true } window && LockTarget(window) is { } target)
            Place(handle, target);
    }

    private void Guard(nint handle)
    {
        if (system.Describe(handle) is not { } window)
        {
            if (system.DescribePanel(handle) is { } panel) Contain(panel);
            return;
        }
        if (window.Minimized) return;
        if (LockTarget(window) is not { } target) Evict(window, crop: false);
        else if (target.Exclusive is not null && Resolve(target) is { } rect && Differs(window.Bounds, rect)) Place(handle, target);
        else if (target.Exclusive is null) Evict(window, crop: false);
    }

    /// <summary>O usuário começou a arrastar ou redimensionar: nada mexe na janela até ele soltar.</summary>
    public void MoveStarted(nint handle)
    {
        var window = system.Describe(handle);
        _dragging = (handle, window?.Bounds ?? default, window?.Maximized ?? false);
    }

    /// <summary>O usuário terminou de arrastar. Com Shift, a janela vai para a área sob o ponteiro.</summary>
    public void MoveEnded(nint handle, bool shift, PixelPoint cursor)
    {
        var start = _dragging.Handle == handle ? _dragging : default;
        _dragging = default;
        _recent.Remove(handle);
        if (system.Describe(handle) is not { } window)
        {
            if (ExclusiveActive && system.DescribePanel(handle) is { } panel) Contain(panel);
            return;
        }
        _latest.Remove(handle); // o usuário assumiu: nada pendente deve puxar a janela
        if (!shift)
        {
            Settle(window, start.Handle != 0 && !start.Maximized && Resized(start.Bounds, window.Bounds));
            return;
        }
        // De volta à própria área exclusiva: fica presa de novo.
        if (LockedAreas().Any(a => a.Rect.Contains(cursor) && a.Area.Matches(window)))
        {
            _moved.Remove(handle);
            Settle(window);
            return;
        }

        var screen = system.Screens().FirstOrDefault(s => s.WorkArea.Contains(cursor));
        var zone = screen is null ? -1 : ZoneMath.Hit(settings().ZonesFor(screen), screen.WorkArea, cursor);
        if (zone >= 0) MoveByUser(window, new Target(screen!.Id, zone));
        else
        {
            if (Rule(window) is not null) _moved[handle] = null;
            Untop(handle);
            Evict(window, crop: false);
        }
    }

    /// <summary>Envia a janela para a área de número <paramref name="zone"/> da tela em que ela está.</summary>
    public void SendToZone(nint handle, int zone)
    {
        if (system.Describe(handle) is not { } window) return;
        if (ZoneMath.ScreenOf(system.Screens(), window.Bounds) is not { } screen) return;
        if (zone < 0 || zone >= settings().ZonesFor(screen).Count) return;
        MoveByUser(window, new Target(screen.Id, zone));
    }

    /// <summary>Passa a janela para a área anterior (-1) ou a próxima (+1), atravessando as telas.</summary>
    public void CycleZone(nint handle, int direction)
    {
        if (system.Describe(handle) is not { } window) return;
        var screens = system.Screens().OrderBy(s => s.WorkArea.X).ThenBy(s => s.WorkArea.Y).ToList();
        var all = screens.SelectMany(s => Enumerable.Range(0, settings().ZonesFor(s).Count).Select(i => new Target(s.Id, i)))
            .ToList();
        if (all.Count == 0 || ZoneMath.ScreenOf(screens, window.Bounds) is not { } current) return;

        var here = ZoneMath.Closest(settings().ZonesFor(current), current.WorkArea, window.Bounds);
        var position = all.IndexOf(new Target(current.Id, here));
        var next = position < 0
            ? (direction > 0 ? 0 : all.Count - 1)
            : (position + direction + all.Count) % all.Count;
        MoveByUser(window, all[next]);
    }

    /// <summary>Posiciona os programas abertos do ambiente e abre os que faltam.</summary>
    public void Activate(WorkEnvironment environment)
    {
        var open = system.Windows();
        var used = new HashSet<nint>();
        var launched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _pending.Clear();
        // Quem filtra pelo título escolhe primeiro, para não perder a janela para uma entrada genérica.
        foreach (var app in environment.Apps.OrderByDescending(a => a.TitleContains.Length))
        {
            var matches = open.Where(w => !used.Contains(w.Handle) && app.Matches(w)).ToList();
            var duplicates = environment.Apps.Count(a =>
                a.ProcessName.Equals(app.ProcessName, StringComparison.OrdinalIgnoreCase) && a.TitleContains == app.TitleContains);
            if (duplicates > 1) matches = matches.Take(1).ToList(); // uma janela para cada entrada

            foreach (var window in matches)
            {
                used.Add(window.Handle);
                // Quem tem área exclusiva em vigor fica nela, e não na área anotada no ambiente.
                if (LockTarget(window) is { Exclusive: not null } own) Place(window.Handle, own);
                else MoveByUser(window, new Target(app.ScreenId, app.Zone));
                system.Raise(window.Handle);
            }
            if (matches.Count > 0) continue;

            _pending.Add(new Pending(app, _clock() + LaunchWait, []));
            var program = app.AppId ?? app.ExecutablePath ?? app.ProcessName;
            if (!launched.Add(program + " " + app.Arguments)) continue;
            try
            {
                system.Launch(app);
            }
            catch (Exception ex)
            {
                Log.Write($"could not open {app.ProcessName}: {ex.Message}");
                Problem?.Invoke($"Não foi possível abrir {app.ProcessName}.");
            }
        }
    }

    private void MoveByUser(WindowInfo window, Target target)
    {
        if (Rule(window) is not null) _moved[window.Handle] = target;
        _recent.Remove(window.Handle);
        Untop(window.Handle);
        Place(window.Handle, target);
    }

    private void Return(nint handle)
    {
        if (system.Describe(handle) is { } window) Settle(window);
    }

    /// <summary>Põe a janela em sua área ou, se ela não tiver uma, fora das exclusivas dos outros.</summary>
    private void Settle(WindowInfo window, bool resized = false)
    {
        if (window.Minimized) return;
        if (LockTarget(window) is { } target) Place(window.Handle, target);
        else Evict(window, resized);
    }

    private IReadOnlyList<(ExclusiveArea Area, ScreenInfo Screen, PixelRect Rect)> LockedAreas() =>
        ExclusiveActive ? settings().LockedAreas(system.Screens()) : [];

    /// <summary>
    /// A regra ativa do programa. A área exclusiva vence o app fixo; em cada tipo, vence a que filtra pelo
    /// título. Com várias exclusivas para o mesmo programa, vale a mais próxima da janela.
    /// </summary>
    private AppRule? Rule(WindowInfo window) =>
        (AppRule?)LockedAreas().Where(a => a.Area.Matches(window))
            .OrderByDescending(a => a.Area.TitleContains.Length)
            .ThenByDescending(a => a.Rect.Overlap(window.Bounds))
            .Select(a => a.Area).FirstOrDefault()
        ?? (settings().FixedAppsEnabled
            ? settings().FixedApps.Where(a => a.Enabled && a.Matches(window)).MaxBy(a => a.TitleContains.Length)
            : null);

    /// <summary>Onde a janela deve permanecer; null se estiver livre.</summary>
    private Target? LockTarget(WindowInfo window)
    {
        if (Rule(window) is not { } rule) return null;
        if (_moved.TryGetValue(window.Handle, out var moved)) return moved;
        return rule is FixedApp app
            ? new Target(app.ScreenId, app.Zone)
            : new Target(rule.ScreenId, 0, (ExclusiveArea)rule);
    }

    private PixelRect? Resolve(Target target)
    {
        var screens = system.Screens();
        if (ZoneMath.FindScreen(screens, target.ScreenId) is not { } screen) return null;
        if (target.Exclusive is { } exclusive) return ZoneMath.ToPixels(exclusive.Area, screen.Full, settings().Gap);
        var zones = settings().ZonesFor(screen);
        if (target.Zone >= zones.Count) return null;
        return FreeSpace.Trim(ZoneMath.ToPixels(zones[target.Zone], screen.WorkArea, settings().Gap),
            settings().LockedAreas(screens).Select(a => a.Rect));
    }

    /// <summary>Tira a janela das áreas exclusivas de outros programas.</summary>
    private void Evict(WindowInfo window, bool crop)
    {
        if (window.Minimized || !ExclusiveActive) return;
        var screens = system.Screens();
        var blocks = settings().LockedAreas(screens).Where(a => !a.Area.Matches(window)).ToList();
        // O próprio Windows mantém as maximizadas fora das faixas reservadas.
        var invaded = blocks.Where(b => FreeSpace.Invades(window.Bounds, b.Rect, window.Maximized ? 12 : 3) &&
                                        !(window.Maximized && _strips.Any(s => s.Rect.Overlap(b.Rect) > 0))).ToList();
        if (invaded.Count == 0) return;
        // Vídeo ou jogo ocupando a tela inteira: não dá para encolher sem estragar.
        if (!window.Maximized && screens.Any(s => s.Bounds.Width > 0 && s.Bounds.Overlap(window.Bounds) ==
                (long)s.Bounds.Width * s.Bounds.Height)) return;

        var home = ZoneMath.ScreenOf(screens, window.Bounds);
        foreach (var screen in screens.OrderByDescending(s => s == home).ThenByDescending(s => s.Primary))
        {
            var taken = blocks.Where(b => b.Screen == screen).Select(b => b.Rect).ToList();
            if (FreeSpace.Avoid(window.Bounds, screen.Full, taken, crop) is not { } rect) continue;
            _latest.Remove(window.Handle); // uma confirmação pendente a traria de volta
            if (Allowed(window.Handle)) Move(window.Handle, rect);
            return;
        }
    }

    /// <summary>Mantém um painel flutuante dentro da área exclusiva do programa, sem mudar o tamanho dele.</summary>
    private void Contain(WindowInfo panel)
    {
        if (panel.Handle == _dragging.Handle || LockTarget(panel) is not { Exclusive: { } exclusive }) return;
        if (Resolve(new Target(exclusive.ScreenId, 0, exclusive)) is not { } area) return;
        if (system.SetTopmost(panel.Handle, true)) _topped.Add(panel.Handle);
        var fit = FreeSpace.Fit(panel.Bounds, area) with { Width = panel.Bounds.Width, Height = panel.Bounds.Height };
        if (fit != panel.Bounds && Allowed(panel.Handle)) Move(panel.Handle, fit);
    }

    private void Untop(nint handle)
    {
        if (_topped.Remove(handle)) system.SetTopmost(handle, false);
    }

    private int Place(nint handle, Target target)
    {
        var sequence = ++_sequence;
        _seen.Add(handle);
        _latest[handle] = sequence;
        if (target.Exclusive is null) Untop(handle);
        else if (system.SetTopmost(handle, true)) _topped.Add(handle);
        if (Resolve(target) is not { } rect || !Allowed(handle) || !Move(handle, rect)) return sequence;
        // Confere logo depois: ao mudar de tela ou restaurar, a primeira tentativa pode ficar imprecisa.
        schedule(TimeSpan.FromMilliseconds(250), () => Confirm(handle, target, sequence));
        return sequence;
    }

    private void Confirm(nint handle, Target target, int sequence)
    {
        if (!_latest.TryGetValue(handle, out var latest) || latest != sequence) return;
        if (system.Describe(handle) is not { Minimized: false } window || Resolve(target) is not { } rect) return;
        if ((window.Maximized || Differs(window.Bounds, rect)) && Allowed(handle)) Move(handle, rect);
    }

    /// <summary>Um programa que insiste em sair não pode virar um vai e vem sem fim.</summary>
    private bool Allowed(nint handle)
    {
        var now = _clock();
        if (!_recent.TryGetValue(handle, out var times)) _recent[handle] = times = [];
        times.RemoveAll(t => now - t > TimeSpan.FromSeconds(4));
        if (times.Count >= 6) return false;
        times.Add(now);
        return true;
    }

    private bool Move(nint handle, PixelRect rect)
    {
        if (system.Place(handle, rect)) return true;
        var name = system.Describe(handle)?.ProcessName ?? "programa";
        if (_reported.Add(name))
            Problem?.Invoke($"O Windows não deixou mover {name}. Ele pode estar aberto como administrador.");
        return false;
    }

    /// <summary>
    /// Redimensionar muda o tamanho e mantém o lado oposto parado. Só o tamanho não basta: arrastar uma
    /// janela encaixada pelo Windows devolve o tamanho anterior dela.
    /// </summary>
    private static bool Resized(PixelRect before, PixelRect after) =>
        (before.Width != after.Width || before.Height != after.Height) &&
        (before.X == after.X || before.Right == after.Right) && (before.Y == after.Y || before.Bottom == after.Bottom);

    private static bool Differs(PixelRect a, PixelRect b) =>
        Math.Abs(a.X - b.X) > 3 || Math.Abs(a.Y - b.Y) > 3 ||
        Math.Abs(a.Width - b.Width) > 3 || Math.Abs(a.Height - b.Height) > 3;
}
