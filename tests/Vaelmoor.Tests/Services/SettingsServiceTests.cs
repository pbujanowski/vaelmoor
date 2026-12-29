using System.Text.Json;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class SettingsServiceTests : IDisposable
{
    private static readonly string[] _bloodpriceVows = ["Bloodprice"];

    private readonly string _directory;
    private readonly string _settingsPath;
    private readonly string _localizationDirectory;

    public SettingsServiceTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-settings-tests-" + Guid.NewGuid().ToString("N"));
        _settingsPath = Path.Combine(_directory, "settings.json");
        _localizationDirectory = Path.Combine(_directory, "Localization");
        Directory.CreateDirectory(_localizationDirectory);
        WriteLanguage("en", """{ "hud.legend.attack": "Attack", "hud.legend.guard": "Guard", "hud.legend.footwork": "Footwork", "hud.legend.lantern": "Lantern", "hud.legend.interact": "Interact" }""");
        WriteLanguage("pl", """{ "hud.legend.attack": "Atak", "hud.legend.guard": "Blok", "hud.legend.footwork": "Krok", "hud.legend.lantern": "Latarnia", "hud.legend.interact": "Uzyj" }""");
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void ConstructorRejectsNullSettings()
    {
        Assert.Throws<ArgumentNullException>(() => new SettingsService(null!, _settingsPath));
    }

    [Fact]
    public void DefaultSettingsPathLivesUnderLocalApplicationData()
    {
        string path = SettingsService.GetDefaultSettingsPath();

        Assert.Equal(SettingsService.SettingsFileName, Path.GetFileName(path));
        Assert.EndsWith(SettingsService.ApplicationFolderName, Path.GetDirectoryName(path));
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), path);
    }

    [Fact]
    public void LoadWithMissingFileUsesSafeDefaults()
    {
        SettingsService service = SettingsService.Load(_settingsPath);

        Assert.Equal("en", service.Settings.LanguageCode);
        Assert.Equal(1f, service.Settings.MasterVolume);
        Assert.Equal(1f, service.Settings.SfxVolume);
        Assert.Equal(1f, service.Settings.AmbientVolume);
        Assert.Equal(DisplayMode.Windowed, service.Settings.DisplayMode);
        Assert.Equal("1920x1080", service.Settings.WindowResolution);
        Assert.True(service.Settings.VSyncEnabled);
        Assert.Equal(0f, service.Settings.DarknessBrightnessOffset);
        Assert.True(service.Settings.ShowControlLegend);
        Assert.False(service.Settings.ReduceCameraShake);
        Assert.False(service.Settings.ReduceFlashes);
        Assert.False(service.Settings.HighContrastTelegraphs);
        Assert.Equal(GameSettings.MinUiTextScale, service.Settings.UiTextScale, 3);
        Assert.Equal(AssistPreset.Off, service.Settings.AssistPreset);
        Assert.False(service.Settings.IsAssistPresetActive);
    }

    [Fact]
    public void LoadWithCorruptJsonFallsBackToDefaultsWithoutThrowing()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(_settingsPath, "{ not valid json");

        SettingsService service = SettingsService.Load(_settingsPath);

        Assert.Equal("en", service.Settings.LanguageCode);
        Assert.Equal(1f, service.Settings.MasterVolume);
        Assert.Equal(0f, service.Settings.DarknessBrightnessOffset);
    }

    [Fact]
    public void SaveAndLoadRoundTripEveryPreference()
    {
        SettingsService service = SettingsService.Load(_settingsPath);
        service.SetLanguage("pl");
        service.SetVolumes(0.7f, 0.4f, 0.2f);
        service.SetDisplayMode(DisplayMode.BorderlessFullscreen);
        service.SetWindowResolution(1280, 720);
        service.SetVSync(false);
        service.SetUiScaleMultiplier(1.15f);
        service.SetDarknessBrightnessOffset(0.08f);
        service.SetShowControlLegend(false);

        GameSettings loaded = GameSettings.Load(_settingsPath);

        Assert.Equal("pl", loaded.LanguageCode);
        Assert.Equal(0.7f, loaded.MasterVolume, 3);
        Assert.Equal(0.4f, loaded.SfxVolume, 3);
        Assert.Equal(0.2f, loaded.AmbientVolume, 3);
        Assert.Equal(DisplayMode.BorderlessFullscreen, loaded.DisplayMode);
        Assert.Equal("1280x720", loaded.WindowResolution);
        Assert.False(loaded.VSyncEnabled);
        Assert.Equal(1.15f, loaded.UiScaleMultiplier, 3);
        Assert.Equal(0.08f, loaded.DarknessBrightnessOffset, 3);
        Assert.False(loaded.ShowControlLegend);
    }

    [Fact]
    public void LoadClampsOutOfRangeValuesAndUnknownLanguage()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(
            _settingsPath,
            """{ "LanguageCode": "xx", "MasterVolume": 5, "SfxVolume": -2, "AmbientVolume": 0.5, "UiScaleMultiplier": 9, "DarknessBrightnessOffset": 4, "DisplayMode": 99, "WindowResolution": "bad" }""");

        GameSettings loaded = GameSettings.Load(_settingsPath);

        Assert.Equal("en", loaded.LanguageCode);
        Assert.Equal(1f, loaded.MasterVolume);
        Assert.Equal(0f, loaded.SfxVolume);
        Assert.Equal(0.5f, loaded.AmbientVolume, 3);
        Assert.Equal(ViewportManager.MaxUiScaleMultiplier, loaded.UiScaleMultiplier, 3);
        Assert.Equal(GameSettings.MaxDarknessBrightnessOffset, loaded.DarknessBrightnessOffset, 3);
        Assert.Equal(DisplayMode.Windowed, loaded.DisplayMode);
        Assert.Equal("1920x1080", loaded.WindowResolution);
    }

    [Fact]
    public void SetLanguagePropagatesToLocalizationServiceAndPersists()
    {
        LocalizationService localization = LocalizationService.Load(_localizationDirectory, "en");
        SettingsService service = SettingsService.Load(_settingsPath, localization: localization);

        Assert.True(service.SetLanguage("pl"));

        Assert.Equal("pl", localization.Language);
        Assert.Equal("Atak", localization.Get("hud.legend.attack"));
        Assert.Equal("pl", GameSettings.Load(_settingsPath).LanguageCode);
    }

    [Fact]
    public void SetLanguageWithUnsupportedCodeFallsBackToDefault()
    {
        LocalizationService localization = LocalizationService.Load(_localizationDirectory, "en");
        SettingsService service = SettingsService.Load(_settingsPath, localization: localization);

        service.SetLanguage("de");

        Assert.Equal("en", service.Settings.LanguageCode);
        Assert.Equal("en", localization.Language);
    }

    [Fact]
    public void SetVolumesPropagatesToAudioServiceAndClamps()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeAudioOutput output = new();
        using AudioService audio = new(entities, events, output);
        SettingsService service = SettingsService.Load(_settingsPath, audio: audio);

        service.SetVolumes(0.6f, 0.3f, 0.15f);

        Assert.Equal(0.6f, audio.MasterVolume, 3);
        Assert.Equal(0.3f, audio.SfxVolume, 3);
        Assert.Equal(0.15f, audio.AmbientVolumeGain, 3);
        GameSettings loaded = GameSettings.Load(_settingsPath);
        Assert.Equal(0.6f, loaded.MasterVolume, 3);
        Assert.Equal(0.3f, loaded.SfxVolume, 3);
        Assert.Equal(0.15f, loaded.AmbientVolume, 3);

        service.SetMasterVolume(2f);
        service.SetSfxVolume(-1f);
        service.SetAmbientVolume(float.NaN);

        Assert.Equal(1f, service.Settings.MasterVolume);
        Assert.Equal(0f, service.Settings.SfxVolume);
        Assert.Equal(1f, service.Settings.AmbientVolume);
        Assert.Equal(1f, audio.MasterVolume);
        Assert.Equal(0f, audio.SfxVolume);
        Assert.Equal(1f, audio.AmbientVolumeGain);
    }

    [Fact]
    public void SetShowControlLegendPropagatesToLegendCacheAndPersists()
    {
        LocalizationService localization = LocalizationService.Load(_localizationDirectory, "en");
        using ControlLegendCache legend = new(localization);
        SettingsService service = SettingsService.Load(_settingsPath, localization: localization, controlLegend: legend);

        Assert.True(legend.IsLegendVisible);

        service.SetShowControlLegend(false);

        Assert.False(legend.IsLegendVisible);
        Assert.False(GameSettings.Load(_settingsPath).ShowControlLegend);

        service.SetShowControlLegend(true);

        Assert.True(legend.IsLegendVisible);
    }

    [Fact]
    public void LoadAppliesPersistedLegendVisibilityToLegendCache()
    {
        GameSettings settings = new() { ShowControlLegend = false };
        settings.Save(_settingsPath);
        LocalizationService localization = LocalizationService.Load(_localizationDirectory, "en");
        using ControlLegendCache legend = new(localization);

        SettingsService service = SettingsService.Load(_settingsPath, localization: localization, controlLegend: legend);

        Assert.False(legend.IsLegendVisible);
        Assert.False(service.Settings.ShowControlLegend);
    }

    [Fact]
    public void SetUiScaleMultiplierPropagatesToViewportManager()
    {
        using ViewportManager viewport = new(1280, 800);
        SettingsService service = SettingsService.Load(_settingsPath, viewportManager: viewport);

        service.SetUiScaleMultiplier(1.25f);

        Assert.Equal(1.25f, viewport.UiScaleMultiplier, 3);
        Assert.Equal(1.25f, GameSettings.Load(_settingsPath).UiScaleMultiplier, 3);

        service.SetUiScaleMultiplier(5f);

        Assert.Equal(ViewportManager.MaxUiScaleMultiplier, viewport.UiScaleMultiplier, 3);
    }

    [Fact]
    public void DarknessOffsetIsClampedToSafeRange()
    {
        SettingsService service = SettingsService.Load(_settingsPath);

        service.SetDarknessBrightnessOffset(1f);
        Assert.Equal(GameSettings.MaxDarknessBrightnessOffset, service.Settings.DarknessBrightnessOffset, 3);

        service.SetDarknessBrightnessOffset(-1f);
        Assert.Equal(GameSettings.MinDarknessBrightnessOffset, service.Settings.DarknessBrightnessOffset, 3);

        service.SetDarknessBrightnessOffset(float.NaN);
        Assert.Equal(0f, service.Settings.DarknessBrightnessOffset);
    }

    [Fact]
    public void DisplayChangesInvokeCallbackAndReportFailuresAsWarnings()
    {
        int applied = 0;
        List<string> warnings = new();
        SettingsService service = SettingsService.Load(
            _settingsPath,
            displayApplier: _ => applied++,
            warningSink: warnings.Add);

        service.SetDisplayMode(DisplayMode.ExclusiveFullscreen);
        service.SetWindowResolution(1600, 900);
        service.SetVSync(false);

        Assert.Equal(4, applied); // one apply on load, then one per changed display preference
        Assert.Empty(warnings);

        SettingsService failing = new(
            new GameSettings(),
            _settingsPath,
            displayApplier: _ => throw new InvalidOperationException("boom"),
            warningSink: warnings.Add);

        failing.SetDisplayMode(DisplayMode.BorderlessFullscreen);

        Assert.Single(warnings);
        Assert.Contains("boom", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidDisplayValuesNormalizeToSafeDefaults()
    {
        SettingsService service = SettingsService.Load(_settingsPath);

        service.SetDisplayMode((DisplayMode)42);
        service.SetWindowResolution(-10, 0);

        Assert.Equal(DisplayMode.Windowed, service.Settings.DisplayMode);
        Assert.Equal(new Point(GameSettings.DefaultWidth, GameSettings.DefaultHeight), service.Settings.Resolution);
    }

    [Fact]
    public void ComfortSettingsClampAndRoundTrip()
    {
        SettingsService service = SettingsService.Load(_settingsPath);
        service.SetReduceCameraShake(true);
        service.SetReduceFlashes(true);
        service.SetHighContrastTelegraphs(true);
        service.SetUiTextScale(9f);
        service.SetAssistPreset(AssistPreset.PilgrimsMercy);

        Assert.Equal(GameSettings.MaxUiTextScale, service.Settings.UiTextScale, 3);
        Assert.True(service.Settings.IsAssistPresetActive);

        GameSettings loaded = GameSettings.Load(_settingsPath);
        Assert.True(loaded.ReduceCameraShake);
        Assert.True(loaded.ReduceFlashes);
        Assert.True(loaded.HighContrastTelegraphs);
        Assert.Equal(GameSettings.MaxUiTextScale, loaded.UiTextScale, 3);
        Assert.Equal(AssistPreset.PilgrimsMercy, loaded.AssistPreset);
        Assert.True(loaded.IsAssistPresetActive);

        GameSettings clamped = new()
        {
            UiTextScale = 0.1f,
            AssistPreset = (AssistPreset)99,
        };
        Assert.Equal(GameSettings.MinUiTextScale, clamped.UiTextScale, 3);
        Assert.Equal(AssistPreset.Off, clamped.AssistPreset);

        clamped.UiTextScale = float.NaN;
        Assert.Equal(GameSettings.MinUiTextScale, clamped.UiTextScale, 3);
    }

    [Fact]
    public void LoadNormalizesOutOfRangeComfortSettingsAndReadableAssistAliases()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(
            _settingsPath,
            """{ "UiTextScale": 99, "AssistPreset": "Pilgrim's Mercy" }""");

        GameSettings loaded = GameSettings.Load(_settingsPath);

        Assert.Equal(GameSettings.MaxUiTextScale, loaded.UiTextScale, 3);
        Assert.Equal(AssistPreset.PilgrimsMercy, loaded.AssistPreset);

        File.WriteAllText(_settingsPath, """{ "UiTextScale": -5, "AssistPreset": "Unknown" }""");
        GameSettings fallback = GameSettings.Load(_settingsPath);

        Assert.Equal(GameSettings.MinUiTextScale, fallback.UiTextScale, 3);
        Assert.Equal(AssistPreset.Off, fallback.AssistPreset);
    }

    [Fact]
    public void ComfortSettingsApplyLiveWithoutRestart()
    {
        Camera2D camera = new(1920, 1080);
        AssistRuntime assist = new(DataLoader.CombatDefaults);
        SettingsService service = SettingsService.Load(_settingsPath, camera: camera, assistRuntime: assist);

        Assert.Equal(1f, camera.ShakeScale, 3);
        Assert.False(assist.IsEnabled);

        service.SetReduceCameraShake(true);
        Assert.Equal(Camera2D.ReducedShakeScale, camera.ShakeScale, 3);
        camera.Shake(10f, 1f);
        camera.UpdateShake(0.5f);
        Assert.True(camera.ShakeOffset.Length() <= 5.01f);

        service.SetAssistPreset(AssistPreset.PilgrimsMercy);
        Assert.True(assist.IsEnabled);
        Assert.Equal(0.75f, assist.EnemyDamageMultiplier, 3);
        Assert.Equal(1.2f, assist.TelegraphWindowMultiplier, 3);
        Assert.Equal(0.75f, assist.DreadGainMultiplier, 3);

        service.SetReduceFlashes(true);
        service.SetHighContrastTelegraphs(true);
        Assert.True(service.Settings.ReduceFlashes);
        Assert.True(service.Settings.HighContrastTelegraphs);

        try
        {
            service.SetUiTextScale(1.15f);
            Assert.Equal(1.15f, HudRenderer.UiTextScale, 3);
            Assert.True(HudRenderer.LineHeight > 27);
            Assert.True(HudRenderer.GlyphAdvance > 18);
            Assert.True(HudRenderer.MeasureTextWidth("ABC") > 3 * 18 - 3);
        }
        finally
        {
            HudRenderer.UiTextScale = GameSettings.MinUiTextScale;
        }
    }

    [Fact]
    public void LocalizationCataloguesCarryTheSameSettingsKeys()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        Dictionary<string, string> english = ReadJson(Path.Combine(localizationDirectory, "en.json"));
        Dictionary<string, string> polish = ReadJson(Path.Combine(localizationDirectory, "pl.json"));

        Assert.Equal(english.Keys.OrderBy(key => key, StringComparer.Ordinal), polish.Keys.OrderBy(key => key, StringComparer.Ordinal));

        string[] newKeys =
        {
            "settings.reduceCameraShake",
            "settings.reduceFlashes",
            "settings.highContrastTelegraphs",
            "settings.uiTextScale",
            "settings.assistPreset",
            "settings.assist.off",
            "settings.assist.pilgrimsMercy",
        };

        foreach (string key in newKeys)
        {
            Assert.True(english.TryGetValue(key, out string? en) && !string.IsNullOrWhiteSpace(en), key);
            Assert.True(polish.TryGetValue(key, out string? pl) && !string.IsNullOrWhiteSpace(pl), key);
        }
    }

    [Fact]
    public void AssistPresetUsesTuningAndDreadPathsAndStaysDistinctFromVows()
    {
        AssistRuntime assist = new(DataLoader.CombatDefaults);
        assist.Apply(AssistPreset.PilgrimsMercy);

        Assert.True(assist.IsEnabled);
        Assert.Equal(0.75f, assist.EnemyDamageMultiplier, 3);
        Assert.Equal(1.2f, assist.TelegraphWindowMultiplier, 3);
        Assert.Equal(0.75f, assist.DreadGainMultiplier, 3);
        Assert.Equal(7.5f, assist.ScaleEnemyDamage(10f), 3);
        Assert.Equal(1.2f, assist.ScaleTelegraphWindow(1f), 3);
        Assert.Equal(4.5f, assist.ScaleDreadGain(6f), 3);

        VowEffects bloodprice = VowCatalog.Evaluate(VowLoader.LoadVows(), _bloodpriceVows);
        Assert.Equal(1.25f, bloodprice.EnemyDamageMultiplier, 3);

        assist.Apply(AssistPreset.PilgrimsMercy);
        Assert.Equal(1.25f, bloodprice.EnemyDamageMultiplier, 3);
        Assert.True(assist.IsEnabled);
        Assert.NotEqual(bloodprice.EnemyDamageMultiplier, assist.EnemyDamageMultiplier);

        EntityManager entities = new();
        InputService input = new(new FakeInputSource());
        StealthSystem stealth = new(entities, input) { Assist = assist };
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new VelocityComponent(180f));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        entities.AddComponent(player, new StatsComponent("Stalker", DefensiveStyle.Shadowstep)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
            CurrentDread = 0f,
        });
        entities.AddComponent(player, new StealthComponent(isLanternLit: false));
        entities.AddComponent(player, new ZoneComponent(
            "CursedWoods",
            ZoneKind.Dark,
            "zone/woods/ground",
            "world/wall",
            "ambient/woods"));

        input.Update();
        stealth.Update(1f);

        Assert.Equal(StealthSystem.DreadRisePerSecond * 0.75f, entities.GetPool<StatsComponent>().Get(player).CurrentDread, 3);
    }

    private static Dictionary<string, string> ReadJson(string path)
    {
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new();
    }

    private void WriteLanguage(string language, string json)
    {
        File.WriteAllText(Path.Combine(_localizationDirectory, language + ".json"), json);
    }

    private sealed class FakeInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }

        public MouseState Mouse { get; set; }

        public GamePadState GamePad { get; set; }

        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = Keyboard,
                Mouse = Mouse,
                GamePad = GamePad,
            };
        }
    }

    private sealed class FakeAudioOutput : IAudioOutput
    {
        public void Play(string key, float volume, float pitch)
        {
        }

        public void StartLoop(string key, float volume)
        {
        }

        public void SetLoopVolume(string key, float volume)
        {
        }

        public void StopLoop(string key)
        {
        }

        public void StopAll()
        {
        }

        public void Dispose()
        {
        }
    }
}
