using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Xna.Framework;

namespace Vaelmoor.Models;

/// <summary>Window display mode requested by the player.</summary>
public enum DisplayMode
{
    Windowed,
    BorderlessFullscreen,
    ExclusiveFullscreen,
}

/// <summary>Optional accessibility assist preset (T24.3). Distinct from Run Vows.</summary>
[JsonConverter(typeof(AssistPresetJsonConverter))]
public enum AssistPreset
{
    Off,
    PilgrimsMercy,
}

/// <summary>Accepts both numeric enum values and readable strings such as <c>Pilgrim's Mercy</c>.</summary>
public sealed class AssistPresetJsonConverter : JsonConverter<AssistPreset>
{
    public override AssistPreset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int numeric))
        {
            return Enum.IsDefined(typeof(AssistPreset), numeric) ? (AssistPreset)numeric : AssistPreset.Off;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            string? text = reader.GetString();

            if (!string.IsNullOrWhiteSpace(text))
            {
                string normalized = text.Trim().Replace("'", string.Empty, StringComparison.Ordinal)
                    .Replace(" ", string.Empty, StringComparison.Ordinal)
                    .Replace("-", string.Empty, StringComparison.Ordinal)
                    .Replace("_", string.Empty, StringComparison.Ordinal);

                if (string.Equals(normalized, "off", StringComparison.OrdinalIgnoreCase))
                {
                    return AssistPreset.Off;
                }

                if (string.Equals(normalized, "pilgrimsmercy", StringComparison.OrdinalIgnoreCase))
                {
                    return AssistPreset.PilgrimsMercy;
                }
            }
        }

        return AssistPreset.Off;
    }

    public override void Write(Utf8JsonWriter writer, AssistPreset value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value == AssistPreset.PilgrimsMercy ? "PilgrimsMercy" : "Off");
    }
}

/// <summary>
/// Persisted player preferences for display, audio, language, darkness calibration and HUD visibility (T7.7, T8.6).
/// Saved as <c>settings.json</c>. Every setter clamps its value, so a hand-edited or corrupt file can never push the
/// game out of range (AGENTS.md fallback rule).
/// </summary>
public sealed class GameSettings
{
    /// <summary>Default resolution used when the saved resolution is missing or invalid.</summary>
    public const int DefaultWidth = 1920;

    /// <summary>Default height used when the saved resolution is missing or invalid.</summary>
    public const int DefaultHeight = 1080;

    /// <summary>Language used when the saved language is missing or unsupported.</summary>
    public const string DefaultLanguageCode = "en";

    /// <summary>Supported language codes.</summary>
    public static readonly string[] SupportedLanguageCodes = { "en", "pl" };

    /// <summary>Smallest supported darkness brightness calibration offset.</summary>
    public const float MinDarknessBrightnessOffset = -0.15f;

    /// <summary>Largest supported darkness brightness calibration offset.</summary>
    public const float MaxDarknessBrightnessOffset = 0.15f;

    /// <summary>Smallest supported HUD/overlay text scale (T24.3).</summary>
    public const float MinUiTextScale = 1f;

    /// <summary>Largest supported HUD/overlay text scale (T24.3).</summary>
    public const float MaxUiTextScale = 1.15f;

    private static readonly JsonSerializerOptions _serializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private string _languageCode = DefaultLanguageCode;
    private string _windowResolution = $"{DefaultWidth}x{DefaultHeight}";
    private float _masterVolume = 1f;
    private float _sfxVolume = 1f;
    private float _ambientVolume = 1f;
    private float _uiScaleMultiplier = ViewportManager.MinUiScaleMultiplier;
    private float _darknessBrightnessOffset;
    private float _uiTextScale = MinUiTextScale;
    private AssistPreset _assistPreset = AssistPreset.Off;

    public DisplayMode DisplayMode { get; set; } = DisplayMode.Windowed;

    /// <summary>Window resolution as <c>WIDTHxHEIGHT</c> text (e.g. <c>1920x1080</c>); invalid values fall back to 1920x1080.</summary>
    public string WindowResolution
    {
        get => _windowResolution;
        set => _windowResolution = TryParseResolution(value, out Point parsed)
            ? $"{parsed.X}x{parsed.Y}"
            : $"{DefaultWidth}x{DefaultHeight}";
    }

    public bool VSyncEnabled { get; set; } = true;

    /// <summary>Active language code, either <c>en</c> or <c>pl</c>; unknown values fall back to <c>en</c>.</summary>
    public string LanguageCode
    {
        get => _languageCode;
        set => _languageCode = NormalizeLanguageCode(value);
    }

    /// <summary>Master gain of every cue and loop, clamped to <c>0..1</c>.</summary>
    public float MasterVolume
    {
        get => _masterVolume;
        set => _masterVolume = ClampUnit(value);
    }

    /// <summary>One-shot cue gain on top of <see cref="MasterVolume"/>, clamped to <c>0..1</c>.</summary>
    public float SfxVolume
    {
        get => _sfxVolume;
        set => _sfxVolume = ClampUnit(value);
    }

    /// <summary>Ambient loop gain on top of <see cref="MasterVolume"/>, clamped to <c>0..1</c>.</summary>
    public float AmbientVolume
    {
        get => _ambientVolume;
        set => _ambientVolume = ClampUnit(value);
    }

    /// <summary>UI scale multiplier on top of the 1080p base scale, clamped to <c>1.0..1.3</c>.</summary>
    public float UiScaleMultiplier
    {
        get => _uiScaleMultiplier;
        set => _uiScaleMultiplier = ViewportManager.ClampUiScale(value);
    }

    /// <summary>
    /// Monitor calibration of the ambient darkness overlay, clamped to <c>-0.15..+0.15</c>. Positive values brighten
    /// the overlay (reduce darkness alpha); negative values deepen it.
    /// </summary>
    public float DarknessBrightnessOffset
    {
        get => _darknessBrightnessOffset;
        set => _darknessBrightnessOffset = ClampDarknessOffset(value);
    }

    /// <summary>Whether the HUD control legend is shown (T7.3).</summary>
    public bool ShowControlLegend { get; set; } = true;

    /// <summary>Whether first-run contextual tutorial hints are shown (T11.4).</summary>
    public bool ShowTutorialHints { get; set; } = true;

    /// <summary>Whether GamePad haptic vibration feedback is enabled (T10.10).</summary>
    public bool VibrationEnabled { get; set; } = true;

    /// <summary>Scales camera shake amplitude to 50% when enabled (T24.3).</summary>
    public bool ReduceCameraShake { get; set; }

    /// <summary>Dims critical/hit/telegraph flashes and full-screen veils when enabled (T24.3).</summary>
    public bool ReduceFlashes { get; set; }

    /// <summary>Adds a brightness/outline cue to enemy wind-up telegraphs independent of hue (T24.3).</summary>
    public bool HighContrastTelegraphs { get; set; }

    /// <summary>HUD/overlay text scale, clamped to <c>1.0..1.15</c> (T24.3).</summary>
    public float UiTextScale
    {
        get => _uiTextScale;
        set => _uiTextScale = ClampUiTextScale(value);
    }

    /// <summary>Optional accessibility assist preset; distinct from Run Vows (T24.3).</summary>
    public AssistPreset AssistPreset
    {
        get => _assistPreset;
        set => _assistPreset = Enum.IsDefined(value) ? value : AssistPreset.Off;
    }

    /// <summary>True when an assist preset is active; kept separate from Vow state (T24.3).</summary>
    [JsonIgnore]
    public bool IsAssistPresetActive => _assistPreset == AssistPreset.PilgrimsMercy;

    /// <summary>Parsed resolution; an invalid <see cref="WindowResolution"/> yields the 1920x1080 default.</summary>
    [JsonIgnore]
    public Point Resolution
    {
        get => TryParseResolution(WindowResolution, out Point parsed)
            ? parsed
            : new Point(DefaultWidth, DefaultHeight);
        set => WindowResolution = $"{value.X}x{value.Y}";
    }

    /// <summary>Parses <c>WIDTHxHEIGHT</c> with positive dimensions; malformed text returns <see langword="false"/>.</summary>
    public static bool TryParseResolution(string? text, out Point resolution)
    {
        resolution = new Point(DefaultWidth, DefaultHeight);

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] parts = text.Trim().ToLowerInvariant().Split('x', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 2
            && int.TryParse(parts[0], out int width)
            && int.TryParse(parts[1], out int height)
            && width > 0
            && height > 0)
        {
            resolution = new Point(width, height);
            return true;
        }

        return false;
    }

    public GameSettings()
    {
    }

    /// <summary>Settings for a specific window size, with the handheld default UI scale applied.</summary>
    public GameSettings(int windowWidth, int windowHeight)
    {
        WindowResolution = $"{windowWidth}x{windowHeight}";
        UiScaleMultiplier = ViewportManager.DefaultUiScaleMultiplier(windowWidth, windowHeight);
    }

    public static GameSettings Default => new();

    public static GameSettings ForResolution(int windowWidth, int windowHeight)
    {
        return new GameSettings(windowWidth, windowHeight);
    }

    /// <summary>Normalizes a language code to a supported lowercase code, falling back to <see cref="DefaultLanguageCode"/>.</summary>
    public static string NormalizeLanguageCode(string? languageCode)
    {
        if (string.IsNullOrWhiteSpace(languageCode))
        {
            return DefaultLanguageCode;
        }

        string trimmed = languageCode.Trim();

        for (int i = 0; i < SupportedLanguageCodes.Length; i++)
        {
            if (string.Equals(trimmed, SupportedLanguageCodes[i], StringComparison.OrdinalIgnoreCase))
            {
                return SupportedLanguageCodes[i];
            }
        }

        return DefaultLanguageCode;
    }

    /// <summary>Clamps an audio gain to <c>0..1</c>; non-finite values fall back to the default full volume.</summary>
    public static float ClampUnit(float value)
    {
        return float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
    }

    /// <summary>Clamps a darkness brightness offset to <c>-0.15..+0.15</c>; non-finite values fall back to zero.</summary>
    public static float ClampDarknessOffset(float value)
    {
        if (!float.IsFinite(value))
        {
            return 0f;
        }

        return Math.Clamp(value, MinDarknessBrightnessOffset, MaxDarknessBrightnessOffset);
    }

    /// <summary>Clamps the HUD/overlay text scale to <c>1.0..1.15</c>; non-finite values fall back to 1.0.</summary>
    public static float ClampUiTextScale(float value)
    {
        if (!float.IsFinite(value))
        {
            return MinUiTextScale;
        }

        return Math.Clamp(value, MinUiTextScale, MaxUiTextScale);
    }

    /// <summary>Loads <c>settings.json</c>; a missing, unreadable or invalid file yields the defaults instead of a crash.</summary>
    public static GameSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new GameSettings();
            }

            string json = File.ReadAllText(path);
            GameSettings? settings = JsonSerializer.Deserialize<GameSettings>(json, _serializerOptions);

            if (settings is null)
            {
                return new GameSettings();
            }

            if (!Enum.IsDefined(settings.DisplayMode))
            {
                settings.DisplayMode = DisplayMode.Windowed;
            }

            if (settings.Resolution.X <= 0 || settings.Resolution.Y <= 0)
            {
                settings.Resolution = new Point(DefaultWidth, DefaultHeight);
            }

            // Re-apply every clamped property so a serializer that bypassed a setter still yields safe values.
            settings.LanguageCode = settings.LanguageCode;
            settings.MasterVolume = settings.MasterVolume;
            settings.SfxVolume = settings.SfxVolume;
            settings.AmbientVolume = settings.AmbientVolume;
            settings.UiScaleMultiplier = settings.UiScaleMultiplier;
            settings.DarknessBrightnessOffset = settings.DarknessBrightnessOffset;
            settings.UiTextScale = settings.UiTextScale;
            settings.AssistPreset = settings.AssistPreset;
            return settings;
        }
        catch
        {
            return new GameSettings();
        }
    }

    /// <summary>Writes the settings to <paramref name="path"/>; persistence is best-effort and never crashes the game.</summary>
    public void Save(string path)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);

            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(this, _serializerOptions);
            File.WriteAllText(path, json);
        }
        catch
        {
            // Persistence is best-effort; never crash the game.
        }
    }
}
