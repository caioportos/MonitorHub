using MonitorHub.Core.Zones;

namespace MonitorHub.Core;

/// <summary>
/// Brilho por software de uma tela: uma camada escura e transparente por cima de tudo. Funciona em qualquer
/// tela, inclusive ligada por adaptador USB, mas só reduz o brilho; a luz do painel não muda.
/// </summary>
public sealed class ScreenLayer
{
    /// <summary>Abaixo disso a tela ficaria escura demais para ler e para achar o próprio controle.</summary>
    public const int MinBrightness = 20;

    /// <summary>100 = sem camada.</summary>
    public int Brightness { get; set; } = 100;

    /// <summary>Tom âmbar, parecido com o modo noturno do Windows.</summary>
    public bool Warm { get; set; }

    public static int Clamp(int brightness) => Math.Clamp(brightness, MinBrightness, 100);

    /// <summary>Opacidade da camada (0 a 1) para o brilho pedido.</summary>
    public static double Opacity(int brightness, bool warm)
    {
        var dim = (100 - Clamp(brightness)) / 100.0;
        // O tom precisa de um mínimo de camada para aparecer mesmo com o brilho no máximo.
        return warm ? Math.Max(dim, 0.22) : dim;
    }

    public bool IsVisible => Brightness < 100 || Warm;
}
