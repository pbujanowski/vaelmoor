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

/// <summary>Persisted display settings for viewport scaling and UI scale (T7.7). Saved as <c>settings.json</c>.</summary>
public sealed class GameSettings
{
    /// <summary>Default resolution used when the saved resolution is missing or invalid.</summary>
    public const int DefaultWidth = 1920;

    /// <summary>Default height used when the saved resolution is missing or invalid.</summary>
    public const int DefaultHeight = 1080;

    private static readonly JsonSerializerOptions _serializerOptions = new() { WriteIndented = true };

    private float _uiScaleMultiplier = ViewportManager.MinUiScaleMultiplier;

    public DisplayMode DisplayMode { get; set; } = DisplayMode.Windowed;

    /// <summary>Window resolution as <c>WIDTHxHEIGHT</c> text (e.g. <c>1920x1080</c>).</summary>
    public string WindowResolution { get; set; } = $"{DefaultWidth}x{DefaultHeight}";

    public bool VSyncEnabled { get; set; } = true;

    /// <summary>UI scale multiplier on top of the 1080p base scale, clamped to <c>1.0..1.3</c>.</summary>
    public float UiScaleMultiplier
    {
        get => _uiScaleMultiplier;
        set => _uiScaleMultiplier = ViewportManager.ClampUiScale(value);
    }

    /// <summary>Parsed resolution; an invalid <see cref="WindowResolution"/> yields the 1920x1080 default.</summary>
    [JsonIgnore]
    public Point Resolution
    {
        get
        {
            string[] parts = WindowResolution.Split('x', StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length == 2
                && int.TryParse(parts[0], out int width)
                && int.TryParse(parts[1], out int height)
                && width > 0
                && height > 0)
            {
                return new Point(width, height);
            }

            return new Point(DefaultWidth, DefaultHeight);
        }
        set => WindowResolution = $"{value.X}x{value.Y}";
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
            GameSettings? settings = JsonSerializer.Deserialize<GameSettings>(json);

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
