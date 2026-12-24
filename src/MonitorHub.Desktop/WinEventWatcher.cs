namespace MonitorHub.Desktop;

/// <summary>
/// Avisos do Windows sobre janelas de outros programas. Os eventos chegam na thread que criou o objeto,
/// que precisa processar mensagens.
/// </summary>
public sealed class WinEventWatcher : IDisposable
{
    private const uint MoveSizeStart = 0x000A, MoveSizeEnd = 0x000B, MinimizeEnd = 0x0017;
    private const uint Destroy = 0x8001, Show = 0x8002, Hide = 0x8003;
    private const uint LocationChange = 0x800B, NameChange = 0x800C, Uncloaked = 0x8018;
    private const uint OutOfContext = 0, SkipOwnProcess = 0x2;

    private readonly Native.WinEventProc _callback; // mantido vivo enquanto os ganchos existirem
    private readonly List<nint> _hooks = [];

    public WinEventWatcher(bool skipOwnProcess = true)
    {
        _callback = Handle;
        var flags = OutOfContext | (skipOwnProcess ? SkipOwnProcess : 0);
        (uint First, uint Last)[] ranges =
        [
            (MoveSizeStart, MoveSizeEnd), (MinimizeEnd, MinimizeEnd), (Destroy, Hide),
            (LocationChange, NameChange), (Uncloaked, Uncloaked),
        ];
        foreach (var (first, last) in ranges)
        {
            var hook = Native.SetWinEventHook(first, last, 0, _callback, 0, 0, flags);
            if (hook != 0) _hooks.Add(hook);
        }
    }

    /// <summary>A janela surgiu ou mudou de título.</summary>
    public event Action<nint>? Appeared;
    public event Action<nint>? Disappeared;
    public event Action<nint>? Restored;
    public event Action<nint>? Changed;
    public event Action<nint>? MoveStarted;
    public event Action<nint>? MoveEnded;

    private void Handle(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (window == 0 || objectId != 0 || childId != 0) return; // só a própria janela, não ponteiro ou controles
        try
        {
            var handler = eventType switch
            {
                Show or Uncloaked or NameChange => Appeared,
                Destroy or Hide => Disappeared,
                MinimizeEnd => Restored,
                LocationChange => Changed,
                MoveSizeStart => MoveStarted,
                MoveSizeEnd => MoveEnded,
                _ => null,
            };
            handler?.Invoke(window);
        }
        catch (Exception ex)
        {
            // Uma exceção não pode atravessar o retorno ao Windows.
            Core.Log.Write("window event failed: " + ex);
        }
    }

    public void Dispose()
    {
        foreach (var hook in _hooks) Native.UnhookWinEvent(hook);
        _hooks.Clear();
    }
}
