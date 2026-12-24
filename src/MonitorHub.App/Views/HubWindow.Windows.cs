using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MonitorHub.Core;
using MonitorHub.Core.Zones;

namespace MonitorHub.App.Views;

// Abas "Áreas", "Exclusivas", "Apps fixos" e "Ambientes".
public partial class HubWindow
{
    private string _screenId = "";
    private readonly List<Action> _exclusiveCards = [];

    private void SetUpWindowPages()
    {
        foreach (var (name, zones) in ZoneMath.Presets)
        {
            var button = new Button { Content = name, Margin = new Thickness(3) };
            button.Click += (_, _) => SetZones(zones);
            Presets.Children.Add(button);
        }
        Editor.Changed += SetZones;
        ShowButton.Click += (_, _) => PreviewRequested?.Invoke();
        ResetButton.Click += (_, _) => SetZones(ZoneMath.DefaultFor(CurrentScreen().WorkArea));

        (string Name, Zone Zone)[] strips =
        [
            ("Em cima", new Zone(0, 0, 1, 0.25)), ("Embaixo", new Zone(0, 0.75, 1, 0.25)),
            ("À esquerda", new Zone(0, 0, 0.25, 1)), ("À direita", new Zone(0.75, 0, 0.25, 1)),
        ];
        foreach (var (name, zone) in strips)
        {
            var button = new Button { Content = name, Margin = new Thickness(3) };
            button.Click += (_, _) => DrawExclusive(zone);
            StripButtons.Children.Add(button);
        }
        ExclusiveEditor.Drew += DrawExclusive;
        ExclusiveEditor.Removed += index => RemoveExclusive(ExclusivesOf(CurrentScreen())[index]);
        ShowExclusive.Click += (_, _) => PreviewRequested?.Invoke();
        ExclusiveBox.Click += (_, _) =>
        {
            Settings.ExclusivesEnabled = ExclusiveBox.IsChecked == true;
            CommitExclusives();
        };

        SnapBox.Click += (_, _) =>
        {
            Settings.SnapOnDrag = SnapBox.IsChecked == true;
            Commit();
        };
        GapBox.LostKeyboardFocus += (_, _) =>
        {
            if (TryNumber(GapBox.Text, 0, 40, out var gap) && gap != Settings.Gap)
            {
                Settings.Gap = gap;
                Commit();
            }
            GapBox.Text = Settings.Gap.ToString();
        };
        FixedBox.Click += (_, _) =>
        {
            Settings.FixedAppsEnabled = FixedBox.IsChecked == true;
            Commit();
        };
        CaptureButton.Click += (_, _) => Capture();
    }

    private void Commit() => WindowsChanged?.Invoke();

    // ---------- Áreas ----------

    private ScreenInfo CurrentScreen()
    {
        var screens = _windows.Screens();
        return screens.FirstOrDefault(s => s.Id == _screenId) ?? screens.FirstOrDefault(s => s.Primary) ?? screens[0];
    }

    private void BuildAreas()
    {
        var screen = CurrentScreen();
        _screenId = screen.Id;
        ScreenChoice.Content = new ChoiceButton(screen.Label, () => _windows.Screens()
            .Select(s => (s.Label, (Action)(() =>
            {
                _screenId = s.Id;
                BuildAreas();
                BuildExclusives();
            }))).ToList());
        Editor.Display(Settings.ZonesFor(screen), screen.WorkArea);
        SnapBox.IsChecked = Settings.SnapOnDrag;
        GapBox.Text = Settings.Gap.ToString();

        string Key(HotkeyAction action) => HotkeyBox.Describe(_config.Hotkeys[action]);
        ShortcutHint.Text =
            $"Janela ativa para a área 1 a 4: {Key(HotkeyAction.Zone1)} a {Key(HotkeyAction.Zone4)}\n" +
            $"Área anterior: {Key(HotkeyAction.ZonePrevious)}\n" +
            $"Próxima área: {Key(HotkeyAction.ZoneNext)}\n" +
            "Troque na aba Atalhos.";
    }

    private void SetZones(IReadOnlyList<Zone> zones)
    {
        Settings.SetZones(CurrentScreen(), zones);
        Commit();
        BuildAreas();
        BuildFixed();
        BuildEnvironments();
    }

    // ---------- Exclusivas ----------

    private void CommitExclusives()
    {
        Commit();
        BuildExclusives();
        BuildEnvironments();
    }

    private List<ExclusiveArea> ExclusivesOf(ScreenInfo screen) =>
        Settings.Exclusives.Where(a => ZoneMath.Connection(a.ScreenId) == ZoneMath.Connection(screen.Id)).ToList();

    private void DrawExclusive(Zone zone)
    {
        Settings.DrawExclusive(CurrentScreen().Id, zone);
        CommitExclusives();
    }

    private void RemoveExclusive(ExclusiveArea area)
    {
        Settings.Exclusives.Remove(area);
        CommitExclusives();
    }

    private void BuildExclusives()
    {
        var screen = CurrentScreen();
        ExclusiveBox.IsChecked = Settings.ExclusivesEnabled;
        ExclusiveScreen.Content = new ChoiceButton(screen.Label, () => _windows.Screens()
            .Select(s => (s.Label, (Action)(() =>
            {
                _screenId = s.Id;
                BuildAreas();
                BuildExclusives();
            }))).ToList());
        var here = ExclusivesOf(screen);
        ExclusiveEditor.Display(here, screen.Full);

        ExclusiveList.Children.Clear();
        _exclusiveCards.Clear();
        foreach (var area in here.Concat(Settings.Exclusives.Except(here)))
        {
            var panel = new StackPanel();
            var locked = new CheckBox { Content = "Bloqueada · " + ExclusivePlace(area), IsChecked = area.Locked };
            locked.ToolTip = "Desmarque para liberar só esta área. Bloquear libera as que ocupam o mesmo lugar.";
            locked.Click += (_, _) =>
            {
                Settings.SetLocked(area, locked.IsChecked == true);
                CommitExclusives();
            };
            panel.Children.Add(Row(locked, RemoveButton(() => RemoveExclusive(area))));
            _exclusiveCards.Add(() =>
            {
                locked.Content = "Bloqueada · " + ExclusivePlace(area);
                locked.IsChecked = area.Locked;
            });
            AddMeasures(panel, area);

            panel.Children.Add(Row(Label("Só entra o programa"), new ChoiceButton(
                area.ProcessName.Length > 0 ? area.ProcessName : "Nenhum (área vazia)", () => ProgramChoices(area)) { Width = 260 }));
            var title = new TextBox { Text = area.TitleContains, Width = 260 };
            title.ToolTip = "Opcional: só vale para janelas cujo título contenha este texto.";
            title.LostKeyboardFocus += (_, _) =>
            {
                if (title.Text.Trim() == area.TitleContains) return;
                area.TitleContains = title.Text.Trim();
                Commit();
            };
            panel.Children.Add(Row(Label("Só se o título contiver (opcional)"), title));
            ExclusiveList.Children.Add(Card(panel));
        }
        if (Settings.Exclusives.Count == 0)
            ExclusiveList.Children.Add(Hint("Nenhuma área exclusiva ainda. Adicione uma faixa ou desenhe na miniatura."));
    }

    /// <summary>Campos para digitar o tamanho e a posição de uma área exclusiva, em pixels.</summary>
    private void AddMeasures(StackPanel panel, ExclusiveArea area)
    {
        if (ZoneMath.FindScreen(_windows.Screens(), area.ScreenId) is not { } screen) return;
        var full = screen.Full with { X = 0, Y = 0 };
        var note = Hint("");
        note.Visibility = Visibility.Collapsed;

        TextBox Field(string name, Func<PixelRect, int> read, Func<int, Zone> change, string tip)
        {
            int Current() => read(ZoneMath.ToPixels(area.Area, full, 0));
            var box = new TextBox { Text = Current().ToString(), Width = 72, TextAlignment = TextAlignment.Center, ToolTip = tip };
            AutomationProperties.SetName(box, name);
            void Apply()
            {
                var typed = box.Text.Trim();
                if (typed == Current().ToString()) return;
                if (!TryNumber(typed, 0, 100_000, out var wanted))
                {
                    box.Text = Current().ToString();
                    ShowError(note, $"{name}: digite um número inteiro de pixels.");
                    return;
                }
                Settings.Reshape(area, change(wanted));
                Commit();
                RefreshExclusives();
                ShowError(note, Current() == wanted ? null : $"{name}: {wanted} não cabe aqui; ficou {Current()}.");
            }
            box.LostKeyboardFocus += (_, _) => Apply();
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                Apply();
                box.SelectAll();
                e.Handled = true;
            };
            _exclusiveCards.Add(() => box.Text = Current().ToString());
            return box;
        }

        StackPanel Pair(TextBox first, string between, TextBox second)
        {
            var separator = Label(between);
            separator.Width = 24;
            separator.TextAlignment = TextAlignment.Center;
            return new StackPanel { Orientation = Orientation.Horizontal, Children = { first, separator, second } };
        }

        const string keeps = " Uma área encostada na borda continua encostada.";
        panel.Children.Add(Row(Label("Largura × altura, em pixels"), Pair(
            Field("Largura", r => r.Width, v => ZoneMath.Resize(area.Area, full, width: v),
                $"De {ZoneMath.Smallest(full.Width)} a {full.Width}." + keeps), "×",
            Field("Altura", r => r.Height, v => ZoneMath.Resize(area.Area, full, height: v),
                $"De {ZoneMath.Smallest(full.Height)} a {full.Height}." + keeps))));
        panel.Children.Add(Row(Label("Distância da esquerda e do topo"), Pair(
            Field("Distância da esquerda", r => r.X, v => ZoneMath.Resize(area.Area, full, left: v),
                "Em pixels; 0 encosta na borda esquerda da tela."), "e",
            Field("Distância do topo", r => r.Y, v => ZoneMath.Resize(area.Area, full, top: v),
                "Em pixels; 0 encosta no topo da tela."))));
        panel.Children.Add(note);
    }

    /// <summary>Atualiza a aba sem recriar os campos, para não tirar o cursor de quem está digitando.</summary>
    private void RefreshExclusives()
    {
        var screen = CurrentScreen();
        ExclusiveEditor.Display(ExclusivesOf(screen), screen.Full);
        foreach (var refresh in _exclusiveCards) refresh();
        BuildEnvironments();
    }

    /// <summary>Janelas comuns primeiro; depois os painéis flutuantes, que só aparecem aqui.</summary>
    private List<(string, Action)> ProgramChoices(ExclusiveArea area)
    {
        void Choose(string process, string title)
        {
            (area.ProcessName, area.TitleContains) = (process, title);
            CommitExclusives();
        }
        var choices = OpenWindows(window => Choose(window.ProcessName, ""));
        choices.AddRange(_windows.Panels()
            .Select(p => ($"{p.ProcessName}: {p.Title} (painel)", (Action)(() => Choose(p.ProcessName, "")))));
        choices.Add(("Nenhum (área vazia)", () => Choose("", "")));
        return choices;
    }

    private string ExclusivePlace(ExclusiveArea area)
    {
        var screens = _windows.Screens();
        if (ZoneMath.FindScreen(screens, area.ScreenId) is not { } screen) return "tela desconectada";
        var rect = ZoneMath.ToPixels(area.Area, screen.Full, 0);
        return $"Tela {screens.ToList().IndexOf(screen) + 1} · {rect.Width}×{rect.Height}";
    }

    // ---------- Apps fixos ----------

    private void BuildFixed()
    {
        FixedBox.IsChecked = Settings.FixedAppsEnabled;
        AddFixed.Content = new ChoiceButton("Adicionar um app aberto", () => OpenWindows(window =>
        {
            var (screen, zone) = Locate(window);
            Settings.FixedApps.Add(new FixedApp { ProcessName = window.ProcessName, ScreenId = screen, Zone = zone });
            Commit();
            BuildFixed();
        }));

        FixedList.Children.Clear();
        foreach (var app in Settings.FixedApps)
        {
            var panel = new StackPanel();

            var enabled = new CheckBox { Content = app.ProcessName.Replace("_", "__"), IsChecked = app.Enabled };
            enabled.Click += (_, _) =>
            {
                app.Enabled = enabled.IsChecked == true;
                Commit();
            };
            panel.Children.Add(Row(enabled, RemoveButton(() =>
            {
                Settings.FixedApps.Remove(app);
                Commit();
                BuildFixed();
            })));

            panel.Children.Add(Row(Label("Área"), AreaChoice(app, BuildFixed)));
            var title = new TextBox { Text = app.TitleContains, Width = 260 };
            title.ToolTip = "Opcional: só vale para janelas cujo título contenha este texto.";
            title.LostKeyboardFocus += (_, _) =>
            {
                if (title.Text.Trim() == app.TitleContains) return;
                app.TitleContains = title.Text.Trim();
                Commit();
            };
            panel.Children.Add(Row(Label("Só se o título contiver (opcional)"), title));
            FixedList.Children.Add(Card(panel));
        }
        if (Settings.FixedApps.Count == 0)
            FixedList.Children.Add(Hint("Nenhum app fixo ainda. Abra o programa e adicione-o pelo botão acima."));
    }

    // ---------- Ambientes ----------

    private void Capture()
    {
        var apps = new List<EnvironmentApp>();
        // A própria janela do MonitorHub não entra: o aplicativo ignora as próprias janelas.
        foreach (var window in _windows.Windows().Where(w => !w.Minimized))
        {
            var app = ToEnvironmentApp(window);
            if (!apps.Any(a => a.ProcessName == app.ProcessName && a.ScreenId == app.ScreenId && a.Zone == app.Zone))
                apps.Add(app);
        }
        if (apps.Count == 0)
        {
            ShowError(CaptureMessage, "Não há janelas abertas (as minimizadas não entram).");
            return;
        }

        var environments = Settings.Environments;
        var number = 1;
        while (environments.Any(e => e.Name == $"Ambiente {number}")) number++;
        var hotkey = Enumerable.Range(0, 8).Select(i => new Hotkey(7, (uint)(0x70 + i)))
            .FirstOrDefault(h => !IsTaken(h, null, null)) ?? Hotkey.None;
        environments.Add(new WorkEnvironment { Name = $"Ambiente {number}", Hotkey = hotkey, Apps = apps });
        ShowError(CaptureMessage, "Ambiente criado. Remova abaixo os programas que não devem entrar.");
        Commit();
        BuildEnvironments();
    }

    private EnvironmentApp ToEnvironmentApp(WindowInfo window)
    {
        var (screen, zone) = Locate(window);
        return new EnvironmentApp
        {
            ProcessName = window.ProcessName,
            ExecutablePath = window.ExecutablePath,
            AppId = window.AppId,
            ScreenId = screen,
            Zone = zone,
        };
    }

    private void BuildEnvironments()
    {
        EnvironmentList.Children.Clear();
        foreach (var environment in Settings.Environments)
        {
            var panel = new StackPanel();

            var name = new TextBox { Text = environment.Name, Width = 260 };
            name.LostKeyboardFocus += (_, _) =>
            {
                var text = name.Text.Trim();
                if (text.Length > 0 && text != environment.Name)
                {
                    environment.Name = text;
                    Commit();
                }
                name.Text = environment.Name;
            };
            panel.Children.Add(Row(Label("Nome"), name));

            panel.Children.Add(Row(Label("Brilho"), new ChoiceButton(ProfileName(environment.Profile), () =>
                Enumerable.Range(-1, _config.Profiles.Count + 1).Select(i => (ProfileName(i), (Action)(() =>
                {
                    environment.Profile = i;
                    Commit();
                    BuildEnvironments();
                }))).ToList()) { Width = 260 }));

            panel.Children.Add(Row(Label("Áreas exclusivas"), new ChoiceButton(ExclusiveName(environment.Exclusives), () =>
            {
                void Set(List<ExclusiveArea>? areas)
                {
                    environment.Exclusives = areas;
                    Commit();
                    BuildEnvironments();
                }
                var current = Settings.CopyLocked();
                var options = new List<(string, Action)> { ("Não mudar", () => Set(null)) };
                if (current.Count > 0) options.Add(($"Guardar as bloqueadas agora ({current.Count})", () => Set(current)));
                options.Add(("Liberar todas", () => Set([])));
                return options;
            }) { Width = 260 }));
            if (environment.Exclusives is { Count: > 0 } kept)
                panel.Children.Add(Hint(string.Join("\n", kept.Select(a =>
                    $"{(a.ProcessName.Length > 0 ? a.ProcessName : "Vazia")}: {ExclusivePlace(a)}"))));

            var hotkey = HotkeyField(environment.Hotkey);
            hotkey.Width = 260;
            hotkey.TextChanged += (_, _) =>
            {
                var chosen = hotkey.Hotkey;
                if (chosen == environment.Hotkey) return;
                if (IsTaken(chosen, null, environment))
                {
                    ShowError(CaptureMessage, $"{HotkeyBox.Describe(chosen)} já está em uso em outra ação.");
                    hotkey.Hotkey = environment.Hotkey;
                    return;
                }
                ShowError(CaptureMessage, null);
                environment.Hotkey = chosen;
                Commit();
            };
            panel.Children.Add(Row(Label("Atalho"), hotkey));

            panel.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Line"), Margin = new Thickness(0, 8, 0, 4) });
            foreach (var app in environment.Apps)
            {
                var controls = new StackPanel { Orientation = Orientation.Horizontal };
                controls.Children.Add(AreaChoice(app, BuildEnvironments));
                controls.Children.Add(RemoveButton(() =>
                {
                    environment.Apps.Remove(app);
                    Commit();
                    BuildEnvironments();
                }));
                panel.Children.Add(Row(Label(app.ProcessName), controls));
            }

            var add = new ChoiceButton("Adicionar um app aberto", () => OpenWindows(window =>
            {
                environment.Apps.Add(ToEnvironmentApp(window));
                Commit();
                BuildEnvironments();
            })) { Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(add);

            var activate = new Button { Content = "Ativar agora", Margin = new Thickness(0, 0, 8, 0) };
            activate.Click += (_, _) => ActivateRequested?.Invoke(environment);
            var delete = new Button { Content = "Excluir ambiente" };
            var confirmed = false;
            delete.Click += (_, _) =>
            {
                if (!confirmed)
                {
                    confirmed = true;
                    delete.Content = "Clique de novo para excluir";
                    return;
                }
                Settings.Environments.Remove(environment);
                Commit();
                BuildEnvironments();
            };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            buttons.Children.Add(activate);
            buttons.Children.Add(delete);
            panel.Children.Add(buttons);

            EnvironmentList.Children.Add(Card(panel));
        }

        static string ExclusiveName(List<ExclusiveArea>? areas) => areas switch
        {
            null => "Não mudar",
            { Count: 0 } => "Liberar todas",
            { Count: 1 } => "Usar a área guardada",
            _ => $"Usar as {areas.Count} áreas guardadas",
        };

        string ProfileName(int index) =>
            index < 0 || index >= _config.Profiles.Count ? "Não mudar" : "Perfil " + _config.Profiles[index].Name;
    }

    // ---------- Janelas abertas e áreas ----------

    private List<(string, Action)> OpenWindows(Action<WindowInfo> choose) => _windows.Windows()
        .OrderBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase)
        .Select(w =>
        {
            var title = w.Title.Length > 60 ? w.Title[..60] + "…" : w.Title;
            return ($"{w.ProcessName}: {title}", (Action)(() => choose(w)));
        }).ToList();

    /// <summary>A tela e a área mais parecidas com a posição atual da janela.</summary>
    private (string ScreenId, int Zone) Locate(WindowInfo window)
    {
        var screens = _windows.Screens();
        var screen = ZoneMath.ScreenOf(screens, window.Bounds) ?? screens[0];
        var zone = ZoneMath.Closest(Settings.ZonesFor(screen), screen.WorkArea, window.Bounds);
        return (screen.Id, Math.Max(0, zone));
    }

    private ChoiceButton AreaChoice(AppMatch app, Action rebuild)
    {
        var screens = _windows.Screens();
        var screen = ZoneMath.FindScreen(screens, app.ScreenId);
        var text = screen is null ? "Tela desconectada"
            : app.Zone >= Settings.ZonesFor(screen).Count ? "Área inexistente: escolha outra"
            : AreaName(screens, screen, app.Zone);
        return new ChoiceButton(text, () => _windows.Screens()
            .SelectMany(s => Enumerable.Range(0, Settings.ZonesFor(s).Count).Select(i =>
                (AreaName(_windows.Screens(), s, i), (Action)(() =>
                {
                    (app.ScreenId, app.Zone) = (s.Id, i);
                    Commit();
                    rebuild();
                })))).ToList()) { Width = 220 };

        static string AreaName(IReadOnlyList<ScreenInfo> all, ScreenInfo s, int zone)
        {
            var number = all.Select(x => x.Id).ToList().IndexOf(s.Id) + 1;
            return $"Tela {number} · Área {zone + 1}";
        }
    }

    private static DockPanel Row(UIElement left, FrameworkElement right)
    {
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(left);
        return row;
    }

    private static Button RemoveButton(Action remove)
    {
        var button = new Button { Content = "Remover", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(8, 3, 8, 3) };
        button.Click += (_, _) => remove();
        return button;
    }

    private Border Card(UIElement content) => new()
    {
        Child = content,
        BorderBrush = (Brush)FindResource("Line"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(12),
        Margin = new Thickness(0, 0, 0, 10),
    };
}
