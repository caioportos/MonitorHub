using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MonitorHub.App.Interop;
using MonitorHub.Core;
using MonitorHub.Core.Zones;
using Forms = System.Windows.Forms;

namespace MonitorHub.App.Views;

/// <summary>Painel que abre ao clicar no ícone.</summary>
public partial class FlyoutWindow : Window
{
    private readonly AppConfig _config;
    private readonly Action _save;
    private readonly Func<IReadOnlyList<ScreenInfo>> _screens;
    private readonly List<(string Id, Slider Slider, TextBlock Value, CheckBox Warm)> _layers = [];
    private IReadOnlyList<ScreenInfo> _layerScreens = [];
    private string _builtFor = "?";
    private bool _refreshing;
    private bool _saving;
    private bool _closing;

    public FlyoutWindow(AppConfig config, Action save, Func<IReadOnlyList<ScreenInfo>> screens)
    {
        (_config, _save, _screens) = (config, save, screens);
        InitializeComponent();
        NativeMethods.RoundCorners(this);

        SaveProfile.Click += (_, _) => SetSaving(!_saving);
        SettingsButton.Click += (_, _) => SettingsRequested?.Invoke();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Hide();
        };
        Deactivated += (_, _) =>
        {
            if (!IsVisible) return;
            HiddenAt = Environment.TickCount64;
            Hide();
        };
        FixedButton.Click += (_, _) => ToggleFixedRequested?.Invoke();
        ExclusiveButton.Click += (_, _) => ToggleExclusivesRequested?.Invoke();
        ZonesButton.Click += (_, _) => ZonesRequested?.Invoke();
        BuildProfiles();
        BuildEnvironments();
        RefreshScreenLayers();
    }

    public event Action? SettingsRequested;
    public event Action? ZonesRequested;
    public event Action? ToggleFixedRequested;
    public event Action? ToggleExclusivesRequested;
    public event Action<WorkEnvironment>? EnvironmentChosen;
    public event Action? ProfilesChanged;
    /// <summary>Mudou o brilho ou o tom de uma tela.</summary>
    public event Action? ScreenLayersChanged;

    /// <summary>Quando o painel foi fechado, para o mesmo clique no ícone não reabri-lo.</summary>
    public long HiddenAt { get; private set; }

    public void Toggle()
    {
        if (IsVisible)
        {
            Hide();
            return;
        }
        if (Environment.TickCount64 - HiddenAt < 250) return;
        SetSaving(false);
        RefreshScreenLayers();
        var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
        Show();
        NativeMethods.Place(this, screen, (area, width, height) => (area.Right - width - 12, area.Bottom - height - 12));
        Activate();
    }

    public void BuildProfiles()
    {
        ProfileButtons.Children.Clear();
        for (var i = 0; i < _config.Profiles.Count; i++)
        {
            var profile = _config.Profiles[i];
            var button = new Button
            {
                Content = profile.Name,
                Margin = new Thickness(3, 0, 3, 0),
                ToolTip = profile.ScreenBrightness.Count == 0
                    ? "Ainda vazio"
                    : "Brilho " + string.Join(" · ", profile.ScreenBrightness.Values),
            };
            var index = i;
            button.Click += (_, _) => ChooseProfile(index);
            ProfileButtons.Children.Add(button);
        }
    }

    public void BuildEnvironments()
    {
        EnvironmentButtons.Children.Clear();
        foreach (var environment in _config.Windows.Environments)
        {
            var button = new Button
            {
                Content = environment.Name.Replace("_", "__"),
                Margin = new Thickness(3, 0, 3, 6),
                ToolTip = "Abrir e posicionar: " + string.Join(", ", environment.Apps.Select(a => a.ProcessName).Distinct()),
            };
            button.Click += (_, _) =>
            {
                Hide();
                EnvironmentChosen?.Invoke(environment);
            };
            EnvironmentButtons.Children.Add(button);
        }
        FixedButton.Content = _config.Windows.FixedAppsEnabled ? "Apps fixos: ligados" : "Apps fixos: pausados";
        ExclusiveButton.Content = _config.Windows.ExclusivesEnabled ? "Exclusivas: ligadas" : "Exclusivas: livres";
    }

    private void ChooseProfile(int index)
    {
        if (!_saving)
        {
            ProfileChosen?.Invoke(index);
            return;
        }
        var profile = _config.Profiles[index];
        _config.KeepScreens(profile, _layerScreens);
        _save();
        SetSaving(false);
        BuildProfiles();
        ProfilesHint.Text = $"Perfil {profile.Name} salvo";
        ProfilesChanged?.Invoke();
    }

    public event Action<int>? ProfileChosen;

    private void SetSaving(bool saving)
    {
        _saving = saving;
        ProfilesHint.Text = saving ? "Escolha o perfil que vai receber os valores atuais" : "Perfis";
        SaveProfile.Content = saving ? "Cancelar" : "Salvar valores atuais em um perfil";
    }

    /// <summary>Controles das telas; refeitos só quando o conjunto de telas muda.</summary>
    public void RefreshScreenLayers()
    {
        var refreshing = _refreshing;
        _refreshing = true;
        _layerScreens = _screens();
        var signature = string.Join("|", _layerScreens.Select(s => s.Id + "=" + s.Label));
        if (signature != _builtFor)
        {
            _builtFor = signature;
            BuildLayers();
        }
        foreach (var (id, slider, value, warm) in _layers)
        {
            var layer = _config.ScreenLayers.GetValueOrDefault(id) ?? new ScreenLayer();
            slider.Value = layer.Brightness;
            value.Text = layer.Brightness.ToString();
            warm.IsChecked = layer.Warm;
        }
        _refreshing = refreshing;
    }

    private void BuildLayers()
    {
        LayerPanel.Children.Clear();
        _layers.Clear();
        foreach (var screen in _layerScreens)
        {
            var id = screen.Id;
            var value = new TextBlock { Text = "—", Style = (Style)FindResource("Label") };
            var warm = new CheckBox
            {
                Content = "Noturno", Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Tom âmbar, parecido com o modo noturno do Windows",
            };
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(warm);
            right.Children.Add(value);
            DockPanel.SetDock(right, Dock.Right);
            var title = new DockPanel();
            title.Children.Add(right);
            title.Children.Add(new TextBlock
            {
                Text = "Brilho · " + screen.Label.Split(':')[0], Style = (Style)FindResource("Label"),
                ToolTip = screen.Label + " (camada por software, só diminui)",
            });
            var slider = new Slider
            {
                Minimum = ScreenLayer.MinBrightness, Maximum = 100, Margin = new Thickness(0, 4, 0, 14),
                SmallChange = 1, LargeChange = 5, TickFrequency = 1, IsSnapToTickEnabled = true,
            };
            slider.ValueChanged += (_, e) =>
            {
                if (_refreshing) return;
                _config.Layer(id).Brightness = (int)Math.Round(e.NewValue);
                ScreenLayersChanged?.Invoke();
            };
            warm.Click += (_, _) =>
            {
                _config.Layer(id).Warm = warm.IsChecked == true;
                ScreenLayersChanged?.Invoke();
            };
            LayerPanel.Children.Add(title);
            LayerPanel.Children.Add(slider);
            _layers.Add((id, slider, value, warm));
        }
    }

    /// <summary>Fechar (Alt+F4) só esconde; a janela é reutilizada.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    public void CloseForGood()
    {
        _closing = true;
        Close();
    }
}
