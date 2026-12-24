using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace MonitorHub.App.Views;

/// <summary>Botão que abre uma lista de opções.</summary>
internal sealed class ChoiceButton : Button
{
    private readonly Func<IReadOnlyList<(string Label, Action Choose)>> _options;

    public ChoiceButton(string text, Func<IReadOnlyList<(string Label, Action Choose)>> options)
    {
        _options = options;
        SetResourceReference(StyleProperty, typeof(Button));
        Content = new TextBlock { Text = text + "  ▾", TextTrimming = TextTrimming.CharacterEllipsis };
    }

    protected override void OnClick()
    {
        base.OnClick();
        var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.Bottom, MaxHeight = 420 };
        foreach (var (label, choose) in _options())
        {
            // "_" seria tratado como tecla de acesso.
            var item = new MenuItem { Header = label.Replace("_", "__") };
            item.Click += (_, _) => choose();
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "Nada para escolher", IsEnabled = false });
        menu.IsOpen = true;
    }
}
