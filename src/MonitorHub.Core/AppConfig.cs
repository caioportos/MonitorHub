using System.Text.Json;
using System.Text.Json.Serialization;
using MonitorHub.Core.Zones;

namespace MonitorHub.Core;

public enum HotkeyAction
{
    BrightnessUp,
    BrightnessDown,
    Profile1,
    Profile2,
    Profile3,
    ZonePrevious,
    ZoneNext,
    Zone1,
    Zone2,
    Zone3,
    Zone4,
    ToggleFixedApps,
    ToggleExclusives,
}

/// <summary>Atalho global. Modificadores no formato do Windows: Alt=1, Ctrl=2, Shift=4, Win=8.</summary>
public sealed record Hotkey(uint Modifiers, uint VirtualKey)
{
    public static Hotkey None { get; } = new(0, 0);

    [JsonIgnore]
    public bool IsEmpty => VirtualKey == 0;
}

public sealed class Profile
{
    public string Name { get; set; } = "";
    /// <summary>Brilho de cada tela, pela identificação dela. Uma tela ausente não é alterada.</summary>
    public Dictionary<string, int> ScreenBrightness { get; set; } = [];
    /// <summary>Campos de outra edição ou versão: são mantidos ao salvar.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

public sealed class AppConfig
{
    public const int ProfileCount = 3;

    public int Step { get; set; } = 5;
    public double OsdSeconds { get; set; } = 1.5;
    public List<Profile> Profiles { get; set; } = [];
    [JsonConverter(typeof(HotkeyMapConverter))]
    public Dictionary<HotkeyAction, Hotkey> Hotkeys { get; set; } = [];
    public WindowSettings Windows { get; set; } = new();
    /// <summary>Camada de brilho de cada tela, pela identificação da tela.</summary>
    public Dictionary<string, ScreenLayer> ScreenLayers { get; set; } = [];
    /// <summary>Preferência do usuário; null enquanto nunca foi gravada.</summary>
    public bool? StartWithWindows { get; set; }
    /// <summary>Campos de outra edição ou versão: são mantidos ao salvar.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>A camada da tela, criada (sem efeito) se ainda não existir.</summary>
    public ScreenLayer Layer(string screenId)
    {
        if (!ScreenLayers.TryGetValue(screenId, out var layer)) ScreenLayers[screenId] = layer = new ScreenLayer();
        return layer;
    }

    /// <summary>Grava no perfil o brilho atual das telas.</summary>
    public void KeepScreens(Profile profile, IEnumerable<ScreenInfo> screens)
    {
        foreach (var screen in screens)
            profile.ScreenBrightness[screen.Id] = ScreenLayers.TryGetValue(screen.Id, out var layer) ? layer.Brightness : 100;
    }

    /// <summary>Aplica às camadas o brilho guardado no perfil. Devolve se algo mudou.</summary>
    public bool ApplyScreens(Profile profile)
    {
        var changed = false;
        foreach (var (id, brightness) in profile.ScreenBrightness)
        {
            var layer = Layer(id);
            changed |= layer.Brightness != brightness;
            layer.Brightness = ScreenLayer.Clamp(brightness);
        }
        return changed;
    }

    public static IReadOnlyDictionary<HotkeyAction, Hotkey> DefaultHotkeys { get; } = new Dictionary<HotkeyAction, Hotkey>
    {
        [HotkeyAction.BrightnessUp] = new(3, 0x26),   // Ctrl+Alt+Cima
        [HotkeyAction.BrightnessDown] = new(3, 0x28), // Ctrl+Alt+Baixo
        [HotkeyAction.Profile1] = new(7, 0x31),       // Ctrl+Alt+Shift+1
        [HotkeyAction.Profile2] = new(7, 0x32),
        [HotkeyAction.Profile3] = new(7, 0x33),
        [HotkeyAction.ZonePrevious] = new(11, 0x25),  // Ctrl+Alt+Win+Esquerda
        [HotkeyAction.ZoneNext] = new(11, 0x27),      // Ctrl+Alt+Win+Direita
        [HotkeyAction.Zone1] = new(3, 0x70),          // Ctrl+Alt+F1
        [HotkeyAction.Zone2] = new(3, 0x71),
        [HotkeyAction.Zone3] = new(3, 0x72),
        [HotkeyAction.Zone4] = new(3, 0x73),
        [HotkeyAction.ToggleFixedApps] = new(7, 0x46), // Ctrl+Alt+Shift+F
        [HotkeyAction.ToggleExclusives] = new(7, 0x58), // Ctrl+Alt+Shift+X
    };

    /// <summary>Completa o que faltar e corrige valores fora da faixa.</summary>
    public AppConfig Normalize()
    {
        Step = Math.Clamp(Step, 1, 25);
        OsdSeconds = Math.Clamp(OsdSeconds, 0.5, 10);

        Profile[] defaults =
        [
            new() { Name = "Dia" },
            new() { Name = "Noite" },
            new() { Name = "Filme" },
        ];
        Profiles ??= [];
        if (Profiles.Count > ProfileCount) Profiles.RemoveRange(ProfileCount, Profiles.Count - ProfileCount);
        while (Profiles.Count < ProfileCount) Profiles.Add(defaults[Profiles.Count]);
        for (var i = 0; i < ProfileCount; i++)
        {
            Profiles[i] ??= defaults[i];
            if (string.IsNullOrWhiteSpace(Profiles[i].Name)) Profiles[i].Name = defaults[i].Name;
            Profiles[i].ScreenBrightness ??= [];
            foreach (var id in Profiles[i].ScreenBrightness.Keys.ToList())
                Profiles[i].ScreenBrightness[id] = ScreenLayer.Clamp(Profiles[i].ScreenBrightness[id]);
        }

        ScreenLayers ??= [];
        foreach (var (id, layer) in ScreenLayers.ToList())
        {
            if (layer is null) ScreenLayers[id] = new ScreenLayer();
            else layer.Brightness = ScreenLayer.Clamp(layer.Brightness);
        }

        Hotkeys ??= [];
        foreach (var (action, hotkey) in DefaultHotkeys)
            if (!Hotkeys.TryGetValue(action, out var current) || current is null)
                Hotkeys[action] = hotkey;
        (Windows ??= new WindowSettings()).Normalize();
        return this;
    }
}

/// <summary>Lê os atalhos ignorando ações que esta versão não conhece, em vez de recusar o arquivo inteiro.</summary>
internal sealed class HotkeyMapConverter : JsonConverter<Dictionary<HotkeyAction, Hotkey>>
{
    public override Dictionary<HotkeyAction, Hotkey> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var map = new Dictionary<HotkeyAction, Hotkey>();
        foreach (var (name, hotkey) in JsonSerializer.Deserialize<Dictionary<string, Hotkey?>>(ref reader, options) ?? [])
            if (hotkey is not null && Enum.TryParse<HotkeyAction>(name, out var action) && Enum.IsDefined(action))
                map[action] = hotkey;
        return map;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<HotkeyAction, Hotkey> value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.ToDictionary(p => p.Key.ToString(), p => p.Value), options);
}

public sealed class ConfigStore(string filePath)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();

    public static ConfigStore Default() => new(Path.Combine(AppPaths.DataDirectory, "config.json"));

    public AppConfig Load()
    {
        if (!File.Exists(filePath)) return new AppConfig().Normalize();
        try
        {
            var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(filePath), Options);
            return (config ?? new AppConfig()).Normalize();
        }
        catch (JsonException ex)
        {
            // Guarda o arquivo ilegível antes que um novo salvamento o apague.
            Log.Write("config unreadable, using defaults: " + ex.Message);
            File.Copy(filePath, filePath + ".bak", overwrite: true);
            return new AppConfig().Normalize();
        }
    }

    public void Save(AppConfig config)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                var temporary = filePath + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(config, Options));
                File.Move(temporary, filePath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write("config not saved: " + ex.Message);
            }
        }
    }
}
