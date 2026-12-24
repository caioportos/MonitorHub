using Microsoft.Win32;
using MonitorHub.Core;

namespace MonitorHub.App.Interop;

/// <summary>"Iniciar com o Windows", apenas para o usuário atual.</summary>
internal static class StartupEntry
{
    public const string BackgroundArgument = "--background";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MonitorHub";

    private static string Command => $"\"{Environment.ProcessPath}\" {BackgroundArgument}";

    public static bool IsRegistered
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is not null;
        }
    }

    /// <summary>
    /// Faz o registro do Windows corresponder à preferência salva. Chamado a cada início, para
    /// repor uma entrada que tenha sumido.
    /// </summary>
    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (!enabled)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                Log.Write("start with Windows: off");
                return;
            }
            // Não toma o lugar de outra cópia do programa que ainda exista (uma versão de testes, por exemplo).
            if (key.GetValue(ValueName) is string current && OtherCopy(current))
            {
                Log.Write("start with Windows: kept the entry of another copy");
                return;
            }
            key.SetValue(ValueName, Command);
            Log.Write("start with Windows: " + (key.GetValue(ValueName) as string == Command ? "on" : "not saved"));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Write("start with Windows failed: " + ex.Message);
        }
    }

    private static bool OtherCopy(string command)
    {
        var parts = command.Split('"');
        var program = parts.Length > 1 ? parts[1] : command;
        return !program.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) && File.Exists(program);
    }
}
