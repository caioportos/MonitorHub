namespace MonitorHub.Tests;

internal static class Assert
{
    public static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Equal<T>(T expected, T actual) =>
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"esperado {expected}, obtido {actual}");

    public static async Task Until(Func<bool> condition, int milliseconds = 2000, Func<string>? detail = null)
    {
        for (var waited = 0; waited < milliseconds && !condition(); waited += 20) await Task.Delay(20);
        Check(condition(), "a condição não aconteceu" + (detail is null ? "" : ": " + detail()));
    }
}
