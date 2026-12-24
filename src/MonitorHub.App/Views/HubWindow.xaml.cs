using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MonitorHub.Core;
using MonitorHub.Core.Zones;

namespace MonitorHub.App.Views;

/// <summary>Abas da janela principal, na ordem em que aparecem.</summary>
public enum HubPage
{
    Brightness,
    Areas,
    Exclusive,
    Fixed,
    Environments,
    Shortcuts,
}

/// <summary>
/// Janela principal, com todas as opções do aplicativo. Cada mudança vale (e é salva) na hora.
/// </summary>
public partial class HubWindow : Window
{
    private readonly AppConfig _config;
    private readonly IWindowSystem _windows;

    public HubWindow(AppConfig config, IWindowSystem windows)
    {
        (_config, _windows) = (config, windows);
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;

        Button[] tabs = [MonitorTab, AreasTab, ExclusiveTab, FixedTab, EnvironmentsTab, ShortcutsTab];
        for (var i = 0; i < tabs.Length; i++)
        {
            var page = (HubPage)i;
            tabs[i].Click += (_, _) => ShowPage(page);
        }

        SetUpMonitorPage();
        SetUpShortcutsPage();
        SetUpWindowPages();
        ShowPage(HubPage.Areas);
    }

    /// <summary>Mudaram perfis, atalhos ou passo.</summary>
    public event Action? SettingsChanged;
    /// <summary>Mudaram áreas, apps fixos ou ambientes.</summary>
    public event Action? WindowsChanged;
    public event Action? LogRequested;
    public event Action? PreviewRequested;
    public event Action<int>? ProfileChosen;
    public event Action<WorkEnvironment>? ActivateRequested;
    /// <summary>Verdadeiro enquanto um campo de atalho espera a combinação.</summary>
    public event Action<bool>? CapturingHotkey;

    private WindowSettings Settings => _config.Windows;

    public void ShowPage(HubPage page)
    {
        Keyboard.ClearFocus(); // grava o campo que estava sendo editado
        UIElement[] pages = [MonitorPage, AreasPage, ExclusivePage, FixedPage, EnvironmentsPage, ShortcutsPage];
        Button[] tabs = [MonitorTab, AreasTab, ExclusiveTab, FixedTab, EnvironmentsTab, ShortcutsTab];
        for (var i = 0; i < pages.Length; i++)
        {
            var current = i == (int)page;
            pages[i].Visibility = current ? Visibility.Visible : Visibility.Collapsed;
            tabs[i].Background = current
                ? new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xB8))
                : (Brush)FindResource("Raised");
        }
        // Telas, nomes de perfis e atalhos podem ter mudado desde a última visita.
        Reload();
        Scroll.ScrollToTop();
    }

    /// <summary>Redesenha tudo a partir da configuração.</summary>
    public void Reload()
    {
        BuildScreenControls();
        RefreshScreenLayers();
        RefreshProfiles();
        BuildAreas();
        BuildExclusives();
        BuildFixed();
        BuildEnvironments();
    }

    /// <summary>A combinação já pertence a outra ação ou a outro ambiente?</summary>
    private bool IsTaken(Hotkey hotkey, HotkeyAction? action, WorkEnvironment? environment) =>
        !hotkey.IsEmpty &&
        (_config.Hotkeys.Any(p => p.Key != action && p.Value == hotkey) ||
         Settings.Environments.Any(e => e != environment && e.Hotkey == hotkey));

    private HotkeyBox HotkeyField(Hotkey current)
    {
        var box = new HotkeyBox { Hotkey = current };
        box.GotKeyboardFocus += (_, _) => CapturingHotkey?.Invoke(true);
        box.LostKeyboardFocus += (_, _) => CapturingHotkey?.Invoke(false);
        return box;
    }

    // ---------- Peças comuns ----------

    private TextBlock Label(string text) => new() { Text = text, Style = (Style)FindResource("Label") };

    private TextBlock Hint(string text) => new()
    {
        Text = text, Style = (Style)FindResource("Soft"), TextWrapping = TextWrapping.Wrap,
    };

    private static int AddRow(Grid grid)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        return grid.RowDefinitions.Count - 1;
    }

    private static void Add(Grid grid, UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static void ShowError(TextBlock target, string? message)
    {
        target.Text = message ?? "";
        target.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        Keyboard.ClearFocus();
        base.OnClosing(e);
    }
}
