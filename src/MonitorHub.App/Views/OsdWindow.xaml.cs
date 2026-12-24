using System.Windows;
using System.Windows.Threading;
using MonitorHub.App.Interop;
using Forms = System.Windows.Forms;

namespace MonitorHub.App.Views;

/// <summary>Barra que aparece na parte de baixo da tela ao usar os atalhos.</summary>
public partial class OsdWindow : Window
{
    private readonly DispatcherTimer _hide = new();

    public OsdWindow()
    {
        InitializeComponent();
        NativeMethods.MakeOverlay(this);
        _hide.Tick += (_, _) =>
        {
            _hide.Stop();
            Hide();
        };
    }

    public double Seconds { get; set; } = 1.5;

    public void ShowValue(string label, int value)
    {
        LabelText.Text = label;
        ValueText.Text = value.ToString();
        Bar.Value = value;
        Bar.Visibility = Visibility.Visible;
        Present();
    }

    public void ShowMessage(string message)
    {
        LabelText.Text = message;
        ValueText.Text = "";
        Bar.Visibility = Visibility.Collapsed;
        Present();
    }

    private void Present()
    {
        var screen = Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];
        if (!IsVisible) Show();
        NativeMethods.Place(this, screen, (area, width, height) =>
            (area.Left + (area.Width - width) / 2, area.Bottom - height - 48));
        _hide.Stop();
        _hide.Interval = TimeSpan.FromSeconds(Seconds);
        _hide.Start();
    }
}
