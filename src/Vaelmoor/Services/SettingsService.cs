using Vaelmoor;
using Vaelmoor.Models;
using Vaelmoor.Systems;
using Vaelmoor.UI;

namespace Vaelmoor.Services;

/// <summary>
/// Loads, persists and applies player preferences (T8.6). The file lives at
/// <c>LocalApplicationData/Vaelmoor/settings.json</c>, next to the save slot. Every setter updates the in-memory
/// <see cref="GameSettings"/>, propagates the change immediately to the live services (localization, audio, viewport,
/// renderer, HUD legend and display callback) and writes the file. A missing, unreadable or corrupt file falls back to
/// safe defaults instead of crashing (AGENTS.md fallback rule).
/// </summary>
public sealed class SettingsService
{
    /// <summary>Folder inside the local application data directory that holds the settings file.</summary>
    public const string ApplicationFolderName = SaveService.ApplicationFolderName;

    /// <summary>File name of the persisted settings.</summary>
    public const string SettingsFileName = "settings.json";

    private readonly LocalizationService? _localization;
    private readonly AudioService? _audio;
    private readonly ViewportManager? _viewportManager;
    private readonly RenderSystem? _renderSystem;
    private readonly HudRenderer? _hudRenderer;
    private readonly ControlLegendCache? _controlLegend;
    private readonly Camera2D? _camera;
    private readonly AssistRuntime? _assistRuntime;
    private readonly Action<GameSettings>? _displayApplier;
    private readonly Action<string> _warningSink;

    /// <summary>Creates a service around an already loaded settings object; <paramref name="settingsPath"/> defaults to the LocalApplicationData path.</summary>
    public SettingsService(
        GameSettings settings,
        string? settingsPath = null,
        LocalizationService? localization = null,
        AudioService? audio = null,
        ViewportManager? viewportManager = null,
        RenderSystem? renderSystem = null,
        HudRenderer? hudRenderer = null,
        ControlLegendCache? controlLegend = null,
        Action<GameSettings>? displayApplier = null,
        Action<string>? warningSink = null,
        Camera2D? camera = null,
        AssistRuntime? assistRuntime = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Settings = settings;
        SettingsPath = string.IsNullOrWhiteSpace(settingsPath) ? GetDefaultSettingsPath() : settingsPath;
        _localization = localization;
        _audio = audio;
        _viewportManager = viewportManager;
        _renderSystem = renderSystem;
        _hudRenderer = hudRenderer;
        _controlLegend = controlLegend ?? hudRenderer?.Legend;
        _camera = camera;
        _assistRuntime = assistRuntime;
        _displayApplier = displayApplier;
        _warningSink = warningSink ?? DefaultWarningSink;
    }

    /// <summary>Path of <c>settings.json</c> under <see cref="Environment.SpecialFolder.LocalApplicationData"/>.</summary>
    public static string GetDefaultSettingsPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ApplicationFolderName,
            SettingsFileName);
    }

    /// <summary>Loads settings from disk and binds them to the supplied services (missing or corrupt files use defaults).</summary>
    public static SettingsService Load(
        string? settingsPath = null,
        LocalizationService? localization = null,
        AudioService? audio = null,
        ViewportManager? viewportManager = null,
        RenderSystem? renderSystem = null,
        HudRenderer? hudRenderer = null,
        ControlLegendCache? controlLegend = null,
        Action<GameSettings>? displayApplier = null,
        Action<string>? warningSink = null,
        Camera2D? camera = null,
        AssistRuntime? assistRuntime = null)
    {
        string path = string.IsNullOrWhiteSpace(settingsPath) ? GetDefaultSettingsPath() : settingsPath;
        GameSettings settings = GameSettings.Load(path);
        SettingsService service = new(
            settings,
            path,
            localization,
            audio,
            viewportManager,
            renderSystem,
            hudRenderer,
            controlLegend,
            displayApplier,
            warningSink,
            camera,
            assistRuntime);
        service.ApplyAll(applyDisplay: displayApplier is not null);
        return service;
    }

    /// <summary>Loaded preference values.</summary>
    public GameSettings Settings { get; }

    /// <summary>Full path of the persisted <c>settings.json</c>.</summary>
    public string SettingsPath { get; }

    /// <summary>Applies every persisted value to the bound live services; call once at startup and on reload.</summary>
    public void ApplyAll(bool applyDisplay = true)
    {
        Settings.LanguageCode = GameSettings.NormalizeLanguageCode(Settings.LanguageCode);
        Settings.MasterVolume = Settings.MasterVolume;
        Settings.SfxVolume = Settings.SfxVolume;
        Settings.AmbientVolume = Settings.AmbientVolume;
        Settings.UiScaleMultiplier = Settings.UiScaleMultiplier;
        Settings.DarknessBrightnessOffset = Settings.DarknessBrightnessOffset;
        Settings.UiTextScale = Settings.UiTextScale;
        Settings.AssistPreset = Settings.AssistPreset;

        ApplyLanguage(switchLanguage: true);
        ApplyAudioVolumes();
        ApplyUiScale();
        ApplyDarknessOffset();
        ApplyLegendVisibility();
        ApplyTutorialHints();
        ApplyComfortSettings();

        if (applyDisplay)
        {
            ApplyDisplay();
        }
    }

    /// <summary>Switches the active language immediately and persists the normalized code.</summary>
    public bool SetLanguage(string? languageCode)
    {
        string normalized = GameSettings.NormalizeLanguageCode(languageCode);
        Settings.LanguageCode = normalized;
        bool switched = ApplyLanguage(switchLanguage: true);
        Save();
        return switched;
    }

    /// <summary>Changes the master audio gain, applies it to <see cref="AudioService"/> and persists it.</summary>
    public void SetMasterVolume(float value)
    {
        Settings.MasterVolume = value;
        ApplyAudioVolumes();
        Save();
    }

    /// <summary>Changes the one-shot SFX gain, applies it to <see cref="AudioService"/> and persists it.</summary>
    public void SetSfxVolume(float value)
    {
        Settings.SfxVolume = value;
        ApplyAudioVolumes();
        Save();
    }

    /// <summary>Changes the ambient loop gain, applies it to <see cref="AudioService"/> and persists it.</summary>
    public void SetAmbientVolume(float value)
    {
        Settings.AmbientVolume = value;
        ApplyAudioVolumes();
        Save();
    }

    /// <summary>Changes all three audio channels at once and persists them.</summary>
    public void SetVolumes(float master, float sfx, float ambient)
    {
        Settings.MasterVolume = master;
        Settings.SfxVolume = sfx;
        Settings.AmbientVolume = ambient;
        ApplyAudioVolumes();
        Save();
    }

    /// <summary>Changes the display mode, invokes the display callback and persists it.</summary>
    public void SetDisplayMode(DisplayMode mode)
    {
        if (!Enum.IsDefined(mode))
        {
            mode = DisplayMode.Windowed;
        }

        Settings.DisplayMode = mode;
        ApplyDisplay();
        Save();
    }

    /// <summary>Changes the window resolution, invokes the display callback and persists it.</summary>
    public void SetWindowResolution(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            width = GameSettings.DefaultWidth;
            height = GameSettings.DefaultHeight;
        }

        Settings.Resolution = new Microsoft.Xna.Framework.Point(width, height);
        ApplyDisplay();
        Save();
    }

    /// <summary>Changes VSync, invokes the display callback and persists it.</summary>
    public void SetVSync(bool enabled)
    {
        Settings.VSyncEnabled = enabled;
        ApplyDisplay();
        Save();
    }

    /// <summary>Changes the UI scale multiplier, applies it to <see cref="ViewportManager"/> and persists it.</summary>
    public void SetUiScaleMultiplier(float multiplier)
    {
        Settings.UiScaleMultiplier = multiplier;
        ApplyUiScale();
        Save();
    }

    /// <summary>Changes the darkness brightness calibration, applies it to <see cref="RenderSystem"/> and persists it.</summary>
    public void SetDarknessBrightnessOffset(float offset)
    {
        Settings.DarknessBrightnessOffset = offset;
        ApplyDarknessOffset();
        Save();
    }

    /// <summary>Shows or hides the HUD control legend, applies it to the HUD/cache and persists it.</summary>
    public void SetShowControlLegend(bool visible)
    {
        Settings.ShowControlLegend = visible;
        ApplyLegendVisibility();
        Save();
    }

    /// <summary>Enables or disables GamePad haptic vibration and persists it (T10.10).</summary>
    public void SetVibrationEnabled(bool enabled)
    {
        Settings.VibrationEnabled = enabled;
        Save();
    }

    /// <summary>Shows or hides the first-run contextual hints, applies it to the HUD and persists it (T11.4).</summary>
    public void SetShowTutorialHints(bool enabled)
    {
        Settings.ShowTutorialHints = enabled;
        ApplyTutorialHints();
        Save();
    }

    /// <summary>Scales camera shake to 50% when enabled, applies it live and persists it (T24.3).</summary>
    public void SetReduceCameraShake(bool enabled)
    {
        Settings.ReduceCameraShake = enabled;
        ApplyCameraShake();
        Save();
    }

    /// <summary>Dims flashes and screen overlays when enabled, applies it live and persists it (T24.3).</summary>
    public void SetReduceFlashes(bool enabled)
    {
        Settings.ReduceFlashes = enabled;
        ApplyFlashes();
        Save();
    }

    /// <summary>Adds a brightness/outline wind-up cue when enabled, applies it live and persists it (T24.3).</summary>
    public void SetHighContrastTelegraphs(bool enabled)
    {
        Settings.HighContrastTelegraphs = enabled;
        ApplyHighContrastTelegraphs();
        Save();
    }

    /// <summary>Changes the HUD/overlay text scale, applies it live and persists it (T24.3).</summary>
    public void SetUiTextScale(float scale)
    {
        Settings.UiTextScale = scale;
        ApplyUiTextScale();
        Save();
    }

    /// <summary>Changes the accessibility assist preset, applies it live and persists it (T24.3).</summary>
    public void SetAssistPreset(AssistPreset preset)
    {
        Settings.AssistPreset = preset;
        ApplyAssistPreset();
        Save();
    }

    /// <summary>Writes the current preferences to <see cref="SettingsPath"/>; persistence is best-effort.</summary>
    public void Save()
    {
        Settings.Save(SettingsPath);
    }

    private bool ApplyLanguage(bool switchLanguage)
    {
        if (_localization is null)
        {
            return false;
        }

        string requested = GameSettings.NormalizeLanguageCode(Settings.LanguageCode);

        if (string.Equals(_localization.Language, requested, StringComparison.OrdinalIgnoreCase))
        {
            Settings.LanguageCode = _localization.Language;
            return false;
        }

        if (!switchLanguage)
        {
            return false;
        }

        if (_localization.SetLanguage(requested))
        {
            Settings.LanguageCode = _localization.Language;
            return true;
        }

        // The requested catalogue was unavailable; keep the settings in step with the live language.
        if (!string.IsNullOrWhiteSpace(_localization.Language))
        {
            Settings.LanguageCode = _localization.Language;
        }

        return false;
    }

    private void ApplyAudioVolumes()
    {
        _audio?.SetVolumes(Settings.MasterVolume, Settings.SfxVolume, Settings.AmbientVolume);
    }

    private void ApplyUiScale()
    {
        if (_viewportManager is not null)
        {
            _viewportManager.UiScaleMultiplier = Settings.UiScaleMultiplier;
        }
    }

    private void ApplyDarknessOffset()
    {
        if (_renderSystem is not null)
        {
            _renderSystem.DarknessBrightnessOffset = Settings.DarknessBrightnessOffset;
        }
    }

    private void ApplyLegendVisibility()
    {
        if (_hudRenderer is not null)
        {
            _hudRenderer.SetLegendVisible(Settings.ShowControlLegend);
        }
        else
        {
            _controlLegend?.SetLegendVisible(Settings.ShowControlLegend);
        }
    }

    private void ApplyTutorialHints()
    {
        _hudRenderer?.SetTutorialHintsEnabled(Settings.ShowTutorialHints);
    }

    private void ApplyComfortSettings()
    {
        ApplyCameraShake();
        ApplyFlashes();
        ApplyHighContrastTelegraphs();
        ApplyUiTextScale();
        ApplyAssistPreset();
    }

    private void ApplyCameraShake()
    {
        if (_camera is not null)
        {
            _camera.ShakeScale = Settings.ReduceCameraShake ? Camera2D.ReducedShakeScale : 1f;
        }
    }

    private void ApplyFlashes()
    {
        if (_renderSystem is not null)
        {
            _renderSystem.ReduceFlashes = Settings.ReduceFlashes;
        }

        _hudRenderer?.SetReduceFlashes(Settings.ReduceFlashes);
    }

    private void ApplyHighContrastTelegraphs()
    {
        if (_renderSystem is not null)
        {
            _renderSystem.HighContrastTelegraphs = Settings.HighContrastTelegraphs;
        }
    }

    private void ApplyUiTextScale()
    {
        HudRenderer.UiTextScale = Settings.UiTextScale;
    }

    private void ApplyAssistPreset()
    {
        _assistRuntime?.Apply(Settings.AssistPreset);
    }

    private void ApplyDisplay()
    {
        if (_displayApplier is null)
        {
            return;
        }

        try
        {
            _displayApplier(Settings);
        }
        catch (Exception exception)
        {
            _warningSink($"Display settings could not be applied: {exception.Message}");
        }
    }

    private static void DefaultWarningSink(string message)
    {
        System.Diagnostics.Debug.WriteLine("[SettingsService] " + message);
    }
}
