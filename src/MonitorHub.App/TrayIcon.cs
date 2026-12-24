using System.Drawing;
using MonitorHub.App.Views;
using MonitorHub.Core;
using MonitorHub.Core.Zones;
using Forms = System.Windows.Forms;

namespace MonitorHub.App;

/// <summary>Ícone perto do relógio, com o menu do botão direito.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon = new();

    public TrayIcon()
    {
        _icon.Icon = LoadIcon();
        _icon.Text = "MonitorHub";
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) Clicked?.Invoke();
        };
        _icon.Visible = true;
    }

    public event Action? Clicked;
    public event Action<int>? ProfileChosen;
    public event Action<HubPage>? PageChosen;
    public event Action? LogChosen;
    public event Action? ExitChosen;
    public event Action<WorkEnvironment>? EnvironmentChosen;
    public event Action? ToggleFixedChosen;
    public event Action? ToggleExclusivesChosen;

    public void BuildMenu(AppConfig config)
    {
        var profiles = config.Profiles;
        var menu = new Forms.ContextMenuStrip();
        void Page(string text, HubPage page) => menu.Items.Add(text, null, (_, _) => PageChosen?.Invoke(page));

        Page("Abrir MonitorHub", HubPage.Areas);
        menu.Items.Add("Painel rápido", null, (_, _) => Clicked?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        for (var i = 0; i < profiles.Count; i++)
        {
            var index = i;
            menu.Items.Add("Perfil " + profiles[i].Name, null, (_, _) => ProfileChosen?.Invoke(index));
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        foreach (var environment in config.Windows.Environments)
        {
            var chosen = environment;
            menu.Items.Add("Ambiente: " + environment.Name.Replace("&", "&&"), null,
                (_, _) => EnvironmentChosen?.Invoke(chosen));
        }
        menu.Items.Add(new Forms.ToolStripMenuItem("Manter apps fixos", null, (_, _) => ToggleFixedChosen?.Invoke())
        {
            Checked = config.Windows.FixedAppsEnabled,
        });
        menu.Items.Add(new Forms.ToolStripMenuItem("Bloquear áreas exclusivas", null, (_, _) => ToggleExclusivesChosen?.Invoke())
        {
            Checked = config.Windows.ExclusivesEnabled,
        });
        Page("Áreas…", HubPage.Areas);
        Page("Áreas exclusivas…", HubPage.Exclusive);
        Page("Apps fixos…", HubPage.Fixed);
        Page("Ambientes…", HubPage.Environments);
        menu.Items.Add(new Forms.ToolStripSeparator());
        Page("Brilho…", HubPage.Brightness);
        Page("Atalhos…", HubPage.Shortcuts);
        menu.Items.Add("Abrir registro de diagnóstico", null, (_, _) => LogChosen?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => ExitChosen?.Invoke());
        var old = _icon.ContextMenuStrip;
        _icon.ContextMenuStrip = menu;
        old?.Dispose();
    }

    public void SetTooltip(string text) => _icon.Text = text.Length > 63 ? text[..63] : text;

    public void Notify(string message) => _icon.ShowBalloonTip(8000, "MonitorHub", message, Forms.ToolTipIcon.Info);

    private static Icon LoadIcon()
    {
        using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("MonitorHub.ico")!;
        return new Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Icon?.Dispose();
        _icon.Dispose();
    }
}
