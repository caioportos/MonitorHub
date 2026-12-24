using MonitorHub.Core;
using MonitorHub.Core.Zones;
using MonitorHub.Tests;
using static MonitorHub.Tests.Assert;

// As coordenadas das janelas precisam ser em pixels reais, como no aplicativo.
System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);

if (args is ["--window", var windowTitle])
{
    DesktopTests.RunWindow(windowTitle);
    return 0;
}
if (args is ["--panel", var panelTitle])
{
    DesktopTests.RunWindow(panelTitle, panel: true);
    return 0;
}
if (args is ["janelas"])
{
    // Diagnóstico: o que o aplicativo enxerga (sem os títulos, que podem ser pessoais).
    var desktop = new MonitorHub.Desktop.Win32WindowSystem();
    foreach (var screen in desktop.Screens()) Console.WriteLine($"{screen.Label} [{screen.Id.Split('#')[0]}] {screen.WorkArea}");
    foreach (var window in desktop.Windows())
        Console.WriteLine($"{window.ProcessName,-28} loja={window.AppId is not null,-5} minimizada={window.Minimized,-5} {window.Bounds}");
    return 0;
}

var work = Directory.CreateTempSubdirectory("monitorhub-testes-").FullName;
Log.FilePath = Path.Combine(work, "log.txt");

var tests = new (string Name, Func<Task> Run)[]
{
    ("configuração é salva e lida de volta", () =>
    {
        var store = new ConfigStore(Path.Combine(work, "a", "config.json"));
        var config = store.Load();
        config.Step = 10;
        config.Profiles[1].ScreenBrightness["V"] = 32;
        config.Hotkeys[HotkeyAction.Profile1] = Hotkey.None;
        store.Save(config);
        var loaded = store.Load();
        Equal(10, loaded.Step);
        Equal(32, loaded.Profiles[1].ScreenBrightness["V"]);
        Check(loaded.Hotkeys[HotkeyAction.Profile1].IsEmpty, "atalho removido voltou");
        Equal(new Hotkey(3, 0x26), loaded.Hotkeys[HotkeyAction.BrightnessUp]);
        return Task.CompletedTask;
    }),
    ("campos e atalhos de outra edição não invalidam a configuração", () =>
    {
        var path = Path.Combine(work, "outra", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            { "ClientKey": "chave", "Step": 7,
              "Profiles": [ { "Name": "Dia", "Contrast": 70, "ScreenBrightness": { "V": 45 } } ],
              "Hotkeys": { "ContrastUp": { "Modifiers": 3, "VirtualKey": 39 }, "Profile1": { "Modifiers": 7, "VirtualKey": 65 } } }
            """);
        var store = new ConfigStore(path);
        var config = store.Load();
        Equal(7, config.Step);
        Equal(45, config.Profiles[0].ScreenBrightness["V"]);
        Equal(new Hotkey(7, 65), config.Hotkeys[HotkeyAction.Profile1]);
        store.Save(config);
        var saved = File.ReadAllText(path);
        Check(saved.Contains("\"ClientKey\": \"chave\""), "campo desconhecido foi apagado");
        Check(saved.Contains("\"Contrast\": 70"), "campo desconhecido do perfil foi apagado");
        Check(!File.Exists(path + ".bak"), "arquivo foi tratado como corrompido");
        return Task.CompletedTask;
    }),
    ("arquivo corrompido vira padrão e é preservado", () =>
    {
        var path = Path.Combine(work, "corrompido.json");
        File.WriteAllText(path, "{ isto não é json");
        var config = new ConfigStore(path).Load();
        Equal(3, config.Profiles.Count);
        Check(File.Exists(path + ".bak"), "sem cópia de segurança");
        return Task.CompletedTask;
    }),
    ("valores fora da faixa são corrigidos", () =>
    {
        var config = new AppConfig { Step = 999, Profiles = [new Profile { ScreenBrightness = { ["V"] = 300, ["P"] = -4 } }] }.Normalize();
        Equal(25, config.Step);
        Equal(100, config.Profiles[0].ScreenBrightness["V"]);
        Equal(ScreenLayer.MinBrightness, config.Profiles[0].ScreenBrightness["P"]);
        return Task.CompletedTask;
    }),
    ("camada de brilho: limites e opacidade", () =>
    {
        Equal(0.0, ScreenLayer.Opacity(100, warm: false));
        Equal(0.5, ScreenLayer.Opacity(50, warm: false));
        Equal(0.8, ScreenLayer.Opacity(0, warm: false)); // nunca escurece abaixo do mínimo
        Check(ScreenLayer.Opacity(100, warm: true) > 0, "tom noturno sem camada");
        Check(!new ScreenLayer().IsVisible, "camada padrão não deveria aparecer");
        return Task.CompletedTask;
    }),
    ("perfil guarda e aplica o brilho das telas", () =>
    {
        var store = new ConfigStore(Path.Combine(work, "camadas", "config.json"));
        var config = store.Load();
        var vertical = new ScreenInfo("V", "Tela 2", new PixelRect(3440, -290, 1080, 1872), false);
        config.Layer("V").Brightness = 40;
        config.Layer("V").Warm = true;
        config.KeepScreens(config.Profiles[1], [vertical]);
        config.Layer("V").Brightness = 90;
        store.Save(config);

        var loaded = store.Load();
        Equal(40, loaded.Profiles[1].ScreenBrightness["V"]);
        Equal(90, loaded.ScreenLayers["V"].Brightness);
        Check(loaded.ScreenLayers["V"].Warm, "tom noturno não foi salvo");
        Check(loaded.ApplyScreens(loaded.Profiles[1]), "aplicar o perfil deveria mudar a tela");
        Equal(40, loaded.ScreenLayers["V"].Brightness);
        Check(!loaded.ApplyScreens(loaded.Profiles[0]), "perfil sem a tela não deveria mexer nela");

        loaded.ScreenLayers["V"].Brightness = 3;
        loaded.Profiles[0].ScreenBrightness["V"] = 500;
        loaded.Normalize();
        Equal(ScreenLayer.MinBrightness, loaded.ScreenLayers["V"].Brightness);
        Equal(100, loaded.Profiles[0].ScreenBrightness["V"]);
        return Task.CompletedTask;
    }),
    ("o registro não guarda endereços IP", () =>
    {
        Log.Write("falha em 192.168.0.10:3001");
        Check(!File.ReadAllText(Log.FilePath).Contains("192.168"), "IP no registro");
        return Task.CompletedTask;
    }),
};

tests = [.. tests, .. ZoneTests.All, .. ExclusiveTests.All, .. args is ["sem-janelas"] ? [] : DesktopTests.All];
if (args is ["so-janelas"]) tests = DesktopTests.All;
if (args is ["so", var part]) tests = tests.Where(t => t.Name.Contains(part, StringComparison.OrdinalIgnoreCase)).ToArray();

var failed = 0;
foreach (var (name, run) in tests)
{
    try
    {
        await run().WaitAsync(TimeSpan.FromSeconds(30));
        Console.WriteLine($"ok     {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"FALHOU {name}: {ex.Message}");
    }
}
Console.WriteLine($"\n{tests.Length - failed} de {tests.Length} testes passaram.");
Directory.Delete(work, recursive: true);
return failed == 0 ? 0 : 1;
