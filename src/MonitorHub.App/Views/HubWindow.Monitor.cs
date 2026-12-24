using System.Windows;
using System.Windows.Controls;
using MonitorHub.App.Interop;
using MonitorHub.Core;
using MonitorHub.Core.Zones;

namespace MonitorHub.App.Views;

// Abas "Brilho" (telas, perfis e início com o Windows) e "Atalhos".
public partial class HubWindow
{
    private static readonly Dictionary<HotkeyAction, string> ActionNames = new()
    {
        [HotkeyAction.BrightnessUp] = "Aumentar brilho",
        [HotkeyAction.BrightnessDown] = "Diminuir brilho",
        [HotkeyAction.Profile1] = "Perfil 1",
        [HotkeyAction.Profile2] = "Perfil 2",
        [HotkeyAction.Profile3] = "Perfil 3",
        [HotkeyAction.ZonePrevious] = "Janela para a área anterior",
        [HotkeyAction.ZoneNext] = "Janela para a próxima área",
        [HotkeyAction.Zone1] = "Janela para a área 1",
        [HotkeyAction.Zone2] = "Janela para a área 2",
        [HotkeyAction.Zone3] = "Janela para a área 3",
        [HotkeyAction.Zone4] = "Janela para a área 4",
        [HotkeyAction.ToggleFixedApps] = "Pausar ou retomar apps fixos",
        [HotkeyAction.ToggleExclusives] = "Bloquear ou liberar áreas exclusivas",
    };

    private sealed record ProfileRow(TextBox Name, IReadOnlyList<(string Id, TextBox Box)> Screens);

    private readonly List<ProfileRow> _profiles = [];
    private readonly List<(string Id, Slider Slider, TextBlock Value, CheckBox Warm)> _layerControls = [];
    private IReadOnlyList<ScreenInfo> _layerScreens = [];
    private string _builtFor = "?";
    private bool _refreshing;

    /// <summary>Mudou o brilho ou o tom de uma tela.</summary>
    public event Action? ScreenLayersChanged;

    private void SetUpMonitorPage()
    {
        StartupBox.IsChecked = _config.StartWithWindows == true;
        StartupBox.Click += (_, _) =>
        {
            _config.StartWithWindows = StartupBox.IsChecked == true;
            StartupEntry.Apply(_config.StartWithWindows.Value);
            SettingsChanged?.Invoke();
        };

        LogButton.Click += (_, _) => LogRequested?.Invoke();
    }

    /// <summary>
    /// Monta os perfis e os controles das telas. Só refaz quando o conjunto de telas muda,
    /// para não atrapalhar quem está digitando.
    /// </summary>
    private void BuildScreenControls()
    {
        _layerScreens = _windows.Screens();
        var signature = string.Join("|", _layerScreens.Select(s => s.Id + "=" + s.Label));
        if (signature == _builtFor) return;
        _builtFor = signature;
        BuildLayerPanel();
        BuildProfileGrid();
    }

    private static string ShortName(ScreenInfo screen) => screen.Label.Split(':')[0];

    private void BuildLayerPanel()
    {
        LayerPanel.Children.Clear();
        _layerControls.Clear();
        LayerPanel.Children.Add(Hint(
            "O MonitorHub escurece a imagem com uma camada por cima: funciona em qualquer tela, mas só diminui o brilho. " +
            "Os atalhos valem para a tela onde está o mouse."));

        foreach (var screen in _layerScreens)
        {
            var id = screen.Id;
            var value = new TextBlock { Text = "—", Style = (Style)FindResource("Label") };
            DockPanel.SetDock(value, Dock.Right);
            var title = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            title.Children.Add(value);
            title.Children.Add(Label("Brilho · " + screen.Label));
            var slider = new Slider
            {
                Minimum = ScreenLayer.MinBrightness, Maximum = 100, Margin = new Thickness(0, 4, 0, 6),
                SmallChange = 1, LargeChange = 5, TickFrequency = 1, IsSnapToTickEnabled = true,
            };
            slider.ValueChanged += (_, e) =>
            {
                if (_refreshing) return;
                _config.Layer(id).Brightness = (int)Math.Round(e.NewValue);
                ScreenLayersChanged?.Invoke();
            };
            var warm = new CheckBox { Content = "Tom noturno (âmbar)" };
            warm.Click += (_, _) =>
            {
                _config.Layer(id).Warm = warm.IsChecked == true;
                ScreenLayersChanged?.Invoke();
            };
            LayerPanel.Children.Add(title);
            LayerPanel.Children.Add(slider);
            LayerPanel.Children.Add(warm);
            _layerControls.Add((id, slider, value, warm));
        }
        RefreshScreenLayers();
    }

    /// <summary>Atualiza os controles das telas a partir da configuração.</summary>
    public void RefreshScreenLayers()
    {
        var refreshing = _refreshing;
        _refreshing = true;
        foreach (var (id, slider, value, warm) in _layerControls)
        {
            var layer = _config.ScreenLayers.GetValueOrDefault(id) ?? new ScreenLayer();
            slider.Value = layer.Brightness;
            value.Text = layer.Brightness.ToString();
            warm.IsChecked = layer.Warm;
        }
        _refreshing = refreshing;
    }

    private void BuildProfileGrid()
    {
        ProfileGrid.Children.Clear();
        ProfileGrid.RowDefinitions.Clear();
        ProfileGrid.ColumnDefinitions.Clear();
        _profiles.Clear();

        GridLength[] widths =
        [
            new(1, GridUnitType.Star), .. _layerScreens.Select(_ => new GridLength(90)),
            GridLength.Auto, GridLength.Auto,
        ];
        foreach (var width in widths) ProfileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

        var header = AddRow(ProfileGrid);
        string[] titles = ["Nome", .. _layerScreens.Select(ShortName)];
        for (var column = 0; column < titles.Length; column++)
            Add(ProfileGrid, new TextBlock
            {
                Text = titles[column], Style = (Style)FindResource("Soft"),
                Margin = new Thickness(column == 0 ? 0 : 6, 0, 0, 0),
                ToolTip = column >= 1 ? _layerScreens[column - 1].Label : null,
            }, header, column);

        for (var i = 0; i < _config.Profiles.Count; i++) AddProfileRow(i);
    }

    private void AddProfileRow(int index)
    {
        var row = AddRow(ProfileGrid);
        TextBox Field(int column)
        {
            var field = new TextBox { Margin = new Thickness(column == 0 ? 0 : 6, 2, 0, 2) };
            field.LostKeyboardFocus += (_, _) => SaveProfile(index);
            Add(ProfileGrid, field, row, column);
            return field;
        }
        void Action(string text, int column, Action run)
        {
            var button = new Button { Content = text, Margin = new Thickness(6, 2, 0, 2), Padding = new Thickness(10, 3, 10, 3) };
            button.Click += (_, _) => run();
            Add(ProfileGrid, button, row, column);
        }

        var name = Field(0);
        var screens = _layerScreens.Select((s, i) => (s.Id, Field(1 + i))).ToList();
        var next = 1 + screens.Count;
        Action("Aplicar", next, () => ProfileChosen?.Invoke(index));
        Action("Guardar atual", next + 1, () => KeepCurrent(index));
        _profiles.Add(new ProfileRow(name, screens));
    }

    public void RefreshProfiles()
    {
        for (var i = 0; i < _profiles.Count; i++)
        {
            var row = _profiles[i];
            var profile = _config.Profiles[i];
            row.Name.Text = profile.Name;
            // Vazio: o perfil não mexe nessa tela.
            foreach (var (id, box) in row.Screens)
                box.Text = profile.ScreenBrightness.TryGetValue(id, out var value) ? value.ToString() : "";
        }
    }

    private void SaveProfile(int index)
    {
        var row = _profiles[index];
        var profile = _config.Profiles[index];
        if (string.IsNullOrWhiteSpace(row.Name.Text))
        {
            ShowError(MonitorError, "Cada perfil precisa de um nome.");
            RefreshProfiles();
            return;
        }
        var screens = new Dictionary<string, int>();
        foreach (var (id, box) in row.Screens)
        {
            if (box.Text.Trim().Length == 0) continue;
            if (!TryNumber(box.Text, ScreenLayer.MinBrightness, 100, out var value))
            {
                ShowError(MonitorError, $"O brilho vai de {ScreenLayer.MinBrightness} a 100 (vazio = não mexer).");
                RefreshProfiles();
                return;
            }
            screens[id] = value;
        }
        ShowError(MonitorError, null);

        // Telas que não estão ligadas agora mantêm o que o perfil já tinha.
        var merged = new Dictionary<string, int>(profile.ScreenBrightness);
        foreach (var (id, _) in row.Screens) merged.Remove(id);
        foreach (var (id, value) in screens) merged[id] = value;

        if (profile.Name == row.Name.Text.Trim() && merged.Count == profile.ScreenBrightness.Count &&
            merged.All(p => profile.ScreenBrightness.TryGetValue(p.Key, out var v) && v == p.Value)) return;
        (profile.Name, profile.ScreenBrightness) = (row.Name.Text.Trim(), merged);
        SettingsChanged?.Invoke();
    }

    private void KeepCurrent(int index)
    {
        var profile = _config.Profiles[index];
        _config.KeepScreens(profile, _layerScreens);
        RefreshProfiles();
        SettingsChanged?.Invoke();
    }

    private void SetUpShortcutsPage()
    {
        foreach (var (action, name) in ActionNames)
        {
            var row = AddRow(HotkeyGrid);
            Add(HotkeyGrid, Label(name), row, 0);
            var box = HotkeyField(_config.Hotkeys[action]);
            box.Margin = new Thickness(0, 2, 0, 2);
            box.TextChanged += (_, _) =>
            {
                var chosen = box.Hotkey;
                if (chosen == _config.Hotkeys[action]) return;
                if (IsTaken(chosen, action, null))
                {
                    ShowError(ShortcutError, $"{HotkeyBox.Describe(chosen)} já está em uso em outra ação.");
                    box.Hotkey = _config.Hotkeys[action];
                    return;
                }
                ShowError(ShortcutError, null);
                _config.Hotkeys[action] = chosen;
                SettingsChanged?.Invoke();
            };
            Add(HotkeyGrid, box, row, 1);
        }

        StepBox.Text = _config.Step.ToString();
        StepBox.LostKeyboardFocus += (_, _) =>
        {
            if (!TryNumber(StepBox.Text, 1, 25, out var step))
                ShowError(ShortcutError, "O passo dos atalhos deve ser um número de 1 a 25.");
            else if (step != _config.Step)
            {
                ShowError(ShortcutError, null);
                _config.Step = step;
                SettingsChanged?.Invoke();
            }
            StepBox.Text = _config.Step.ToString();
        };
    }

    private static bool TryNumber(string text, int min, int max, out int value) =>
        int.TryParse(text.Trim(), out value) && value >= min && value <= max;
}
