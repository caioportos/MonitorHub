using System.Windows.Controls;
using System.Windows.Input;
using MonitorHub.Core;

namespace MonitorHub.App.Views;

/// <summary>Campo que captura a combinação de teclas pressionada.</summary>
public sealed class HotkeyBox : TextBox
{
    private Hotkey _hotkey = Hotkey.None;

    public HotkeyBox()
    {
        SetResourceReference(StyleProperty, typeof(TextBox)); // classes derivadas não herdam o estilo sozinhas
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        ToolTip = "Clique e pressione a combinação. Backspace remove o atalho.";
        Hotkey = Hotkey.None;
    }

    public Hotkey Hotkey
    {
        get => _hotkey;
        set
        {
            _hotkey = value;
            Text = Describe(value);
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (key == Key.Tab) return; // mantém a navegação pelo teclado
        e.Handled = true;

        if (key is Key.Back or Key.Delete && modifiers == ModifierKeys.None)
        {
            Hotkey = Hotkey.None;
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin) return;
        // Sem modificador, o atalho tiraria a tecla dos outros programas.
        if (modifiers == ModifierKeys.None) return;

        // Os valores de ModifierKeys coincidem com os do Windows (Alt=1, Ctrl=2, Shift=4, Win=8).
        Hotkey = new Hotkey((uint)modifiers, (uint)KeyInterop.VirtualKeyFromKey(key));
    }

    public static string Describe(Hotkey hotkey)
    {
        if (hotkey.IsEmpty) return "(sem atalho)";
        var parts = new List<string>();
        if ((hotkey.Modifiers & 2) != 0) parts.Add("Ctrl");
        if ((hotkey.Modifiers & 1) != 0) parts.Add("Alt");
        if ((hotkey.Modifiers & 4) != 0) parts.Add("Shift");
        if ((hotkey.Modifiers & 8) != 0) parts.Add("Win");
        var key = KeyInterop.KeyFromVirtualKey((int)hotkey.VirtualKey);
        parts.Add(key switch
        {
            Key.Up => "↑",
            Key.Down => "↓",
            Key.Left => "←",
            Key.Right => "→",
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            Key.Prior => "Page Up",
            Key.Next => "Page Down",
            _ => key.ToString(),
        });
        return string.Join("+", parts);
    }
}
