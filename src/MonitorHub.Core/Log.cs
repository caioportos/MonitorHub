using System.Text.RegularExpressions;

namespace MonitorHub.Core;

/// <summary>Registro pequeno e rotativo para diagnóstico. Endereços IP são removidos.</summary>
public static partial class Log
{
    private static readonly object Gate = new();

    public static string FilePath { get; set; } = Path.Combine(AppPaths.DataDirectory, "log.txt");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var file = new FileInfo(FilePath);
                file.Directory!.Create();
                if (file.Exists && file.Length > 256 * 1024)
                    File.Move(FilePath, FilePath + ".old", overwrite: true);
                File.AppendAllText(FilePath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {IpAddress().Replace(message, "<ip>")}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // O registro nunca pode derrubar o aplicativo.
        }
    }

    [GeneratedRegex(@"\b\d{1,3}(\.\d{1,3}){3}(:\d+)?\b")]
    private static partial Regex IpAddress();
}

public static class AppPaths
{
    /// <summary>
    /// Fica na pasta do usuário, e não em AppData, de propósito: um programa aberto a partir de um
    /// aplicativo empacotado (MSIX) tem o AppData desviado para uma cópia privada, e o MonitorHub
    /// acabava com dois conjuntos de configurações.
    /// </summary>
    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".monitorhub");
}
