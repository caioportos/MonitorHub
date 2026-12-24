using System.Runtime.InteropServices;
using MonitorHub.Core.Zones;
using Forms = System.Windows.Forms;

namespace MonitorHub.Desktop;

/// <summary>
/// Faixas descontadas da área útil das telas pelo mesmo mecanismo da barra de tarefas: janelas maximizadas
/// e o encaixe do Windows param na borda delas. Cada faixa é uma janela invisível, criada na thread da
/// interface.
/// </summary>
internal sealed class EdgeStrips : IDisposable
{
    private static readonly uint TaskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");

    private readonly List<Bar> _bars = [];

    /// <summary>Troca todas as faixas. False se o Windows recusar alguma.</summary>
    public bool Set(IReadOnlyList<Reservation> strips)
    {
        if (_bars.Select(b => b.Strip).SequenceEqual(strips)) return true;
        Dispose();
        foreach (var strip in strips) _bars.Add(new Bar(strip));
        return _bars.All(b => b.Register());
    }

    /// <summary>
    /// A área útil da tela como seria sem as faixas. O resultado é o mesmo antes e depois de o Windows
    /// processar a reserva.
    /// </summary>
    public PixelRect Undo(PixelRect workArea, PixelRect screen)
    {
        foreach (var strip in _bars.Select(b => b.Strip.Rect).Where(r => screen.Overlap(r) > 0))
        {
            var (x, y) = (Math.Min(workArea.X, strip.X), Math.Min(workArea.Y, strip.Y));
            workArea = new PixelRect(x, y,
                Math.Max(workArea.Right, strip.Right) - x, Math.Max(workArea.Bottom, strip.Bottom) - y);
        }
        return workArea;
    }

    public void Dispose()
    {
        foreach (var bar in _bars) bar.Remove();
        _bars.Clear();
    }

    private sealed class Bar : Forms.NativeWindow
    {
        public Bar(Reservation strip)
        {
            Strip = strip;
            CreateHandle(new Forms.CreateParams
            {
                Caption = "MonitorHub: faixa reservada",
                Style = unchecked((int)0x80000000), // WS_POPUP, sem WS_VISIBLE
                ExStyle = (int)(Native.WsExToolWindow | Native.WsExNoActivate),
                X = strip.Rect.X, Y = strip.Rect.Y, Width = strip.Rect.Width, Height = strip.Rect.Height,
            });
        }

        public Reservation Strip { get; }

        public bool Register()
        {
            var data = Data();
            if (Native.SHAppBarMessage(Native.AppBarNew, ref data) == 0) return false;
            data.Edge = (uint)Strip.Edge; // os valores são os mesmos do Windows
            data.Rect = new Native.Rect
            {
                Left = Strip.Rect.X, Top = Strip.Rect.Y, Right = Strip.Rect.Right, Bottom = Strip.Rect.Bottom,
            };
            return Native.SHAppBarMessage(Native.AppBarSetPosition, ref data) != 0;
        }

        public void Remove()
        {
            var data = Data();
            Native.SHAppBarMessage(Native.AppBarRemove, ref data);
            DestroyHandle();
        }

        private Native.AppBarData Data() => new()
        {
            Size = Marshal.SizeOf<Native.AppBarData>(), Window = Handle, CallbackMessage = 0x8001,
        };

        protected override void WndProc(ref Forms.Message message)
        {
            // O Explorer reiniciou e esqueceu as faixas.
            if ((uint)message.Msg == TaskbarCreated) Register();
            base.WndProc(ref message);
        }
    }
}
