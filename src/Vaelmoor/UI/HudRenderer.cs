using System.Globalization;
using System.Text;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;

namespace Vaelmoor.UI;

/// <summary>
/// Minimal greybox HUD (T4.4). Draws the health, stamina and Dread bars, the lantern indicator, the level and
/// localized class name, the active quest tracker in the top-right corner and the interactive inventory overlay
/// that opens with Tab or I.
/// <para>
/// The HUD owns its <see cref="SpriteBatch"/> and one 1x1 pixel texture. Bars, panels and letters are drawn as
/// rectangles, so the HUD needs no font asset and never crashes when content is missing (AGENTS.md fallback rule).
/// All labels come from <see cref="LocalizationService"/>; every label is resolved in the constructor or from the
/// cached data definitions, so neither <see cref="Update"/> nor <see cref="Draw"/> builds strings.
/// </para>
/// <para>
/// The inventory overlay is simple text: the vertical move axis selects a row, and the interact key equips or uses
/// the selected item through <see cref="InventoryService"/>. Selection logic lives in static helpers so it is
/// unit-testable without a graphics device.
/// </para>
/// </summary>
public sealed class HudRenderer : IDisposable
{
    /// <summary>UI scale factor applied for the 1080p HD virtual viewport (T7.1).</summary>
    public const float UiScale = 1.5f;

    /// <summary>Reference virtual viewport width at 1080p.</summary>
    public const int VirtualWidth = Camera2D.VirtualWidth;

    /// <summary>Reference virtual viewport height at 1080p.</summary>
    public const int VirtualHeight = Camera2D.VirtualHeight;

    /// <summary>Width of every vitals bar in 1080p screen pixels (200 * 1.5).</summary>
    public const int BarWidth = 300;

    /// <summary>Height of every vitals bar in 1080p screen pixels (14 * 1.5).</summary>
    public const int BarHeight = 21;

    /// <summary>Height of the thin lantern fuel bar drawn under the Dread bar (T6.4, scaled 1.5x).</summary>
    public const int LanternFuelBarHeight = 8;

    /// <summary>Gap in pixels between the Dread bar and the lantern fuel bar (T6.4, scaled 1.5x).</summary>
    public const int LanternFuelBarGap = 3;

    /// <summary>Radians per second of the crimson Dread pulse at Rattled and Terrified (T6.4).</summary>
    public const float DreadPulseSpeed = 4f;

    /// <summary>Vertical gap between two vitals bars in 1080p screen pixels (8 * 1.5).</summary>
    public const int BarGap = 12;

    /// <summary>Distance of the HUD from the screen edges in 1080p screen pixels (16 * 1.5).</summary>
    public const int Margin = 24;

    /// <summary>Side length of the square lantern indicator in 1080p screen pixels (14 * 1.5).</summary>
    public const int LanternIconSize = 21;

    /// <summary>Width of the active quest tracker panel in 1080p screen pixels (340 * 1.5).</summary>
    public const int QuestPanelWidth = 510;

    /// <summary>Maximum number of active quests shown by the tracker.</summary>
    public const int MaxTrackedQuests = 2;

    /// <summary>Width of the inventory overlay panel in 1080p screen pixels (460 * 1.5).</summary>
    public const int InventoryPanelWidth = 690;

    /// <summary>Maximum number of inventory rows the overlay shows at once.</summary>
    public const int MaxVisibleInventoryRows = 8;

    /// <summary>Pixel scale of the built-in debug font at 1080p (2 * 1.5 = 3).</summary>
    public const int TextScale = 3;

    private static float _uiTextScale = GameSettings.MinUiTextScale;

    /// <summary>
    /// Live HUD/overlay text scale, clamped to <c>1.0..1.15</c> (T24.3). Layout helpers read this value so panels,
    /// line heights and glyph advances grow together without overlapping at 1080p.
    /// </summary>
    public static float UiTextScale
    {
        get => _uiTextScale;
        set => _uiTextScale = GameSettings.ClampUiTextScale(value);
    }

    /// <summary>Width of one glyph cell in font pixels.</summary>
    public const int GlyphWidth = 5;

    /// <summary>Height of one glyph cell in font pixels.</summary>
    public const int GlyphHeight = 7;

    /// <summary>Horizontal gap between two glyph cells in font pixels.</summary>
    public const int GlyphSpacing = 1;

    /// <summary>Seconds the selection waits before it repeats while the vertical axis stays pushed.</summary>
    public const float SelectionRepeatDelay = 0.25f;

    /// <summary>Vertical axis magnitude below which the selection does not move.</summary>
    public const float SelectionDeadZone = 0.5f;

    /// <summary>Horizontal padding inside one legend key badge in 1080p screen pixels (4 * 1.5).</summary>
    public const int LegendBadgePadding = 6;

    /// <summary>Vertical padding inside one legend key badge in 1080p screen pixels (2 * 1.5).</summary>
    public const int LegendBadgeVerticalPadding = 3;

    /// <summary>Gap between the key badge and its action label in 1080p screen pixels (6 * 1.5).</summary>
    public const int LegendColumnGap = 9;

    /// <summary>Vertical gap between two legend rows in 1080p screen pixels (3 * 1.5).</summary>
    public const int LegendRowGap = 4;

    /// <summary>Number of actions on the victory summary screen (T8.5).</summary>
    public const int VictoryActionCount = 2;

    /// <summary>Victory action index that starts the next Ashen Pilgrimage cycle (T8.5).</summary>
    public const int VictoryActionNewGamePlus = 0;

    /// <summary>Victory action index that returns to the menu (T8.5).</summary>
    public const int VictoryActionReturnToMenu = 1;

    private const int PanelPadding = 18;
    private const int BorderThickness = 2;

    private static readonly Color _healthColor = new(206, 58, 58);
    private static readonly Color _staminaColor = new(74, 198, 92);
    private static readonly Color _dreadColor = new(148, 78, 206);
    private static readonly Color _dreadRattledColor = new(206, 74, 72);
    private static readonly Color _dreadTerrifiedColor = new(240, 44, 36);
    private static readonly Color _lanternFuelColor = new(226, 158, 48);
    private static readonly Color _barTrackColor = new(24, 20, 30, 220);
    private static readonly Color _panelColor = new(12, 10, 18, 215);
    private static readonly Color _panelBorderColor = new(120, 112, 136);
    private static readonly Color _selectionColor = new(64, 56, 84, 230);
    private static readonly Color _labelColor = new(226, 222, 232);
    private static readonly Color _hintColor = new(160, 156, 170);
    private static readonly Color _lanternLitColor = new(252, 226, 112);
    private static readonly Color _lanternUnlitColor = new(78, 72, 88);
    private static readonly Color _gameOverVeilColor = new(0, 0, 0, 170);
    private static readonly Color _gameOverTitleColor = new(206, 58, 58);
    private static readonly Color _victoryTitleColor = new(250, 226, 150);
    private static readonly Color _legendBackingColor = new(18, 16, 22, 200);
    private static readonly Color _legendBorderColor = new(70, 64, 78, 220);
    private static readonly Color _legendBadgeColor = new(207, 198, 180);
    private static readonly Color _legendLabelColor = new(131, 120, 104);
    private static readonly Color _onboardingTitleColor = new(238, 214, 158);

    private static readonly Dictionary<char, string[]> _glyphs = CreateGlyphs();

    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<BossComponent> _bosses;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<StealthComponent> _stealth;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly ComponentPool<EquipmentComponent> _equipment;
    private readonly Func<string, Texture2D?>? _getTexture;
    private readonly LocalizationService _localization;
    private readonly EventBus _events;
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items;
    private readonly InventoryService _inventoryService;
    private readonly QuestService _quests;
    private readonly ZoneDefinition[] _zoneArray;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<NPCComponent> _npcs;
    private readonly ComponentPool<CampfireComponent> _campfires;
    private readonly ComponentPool<WorldDropComponent> _drops;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly ComponentPool<PlayerProfileComponent> _profiles;
    private readonly ControlLegendCache _legend;
    private readonly OnboardingDirector _onboarding;
    private readonly Action<InputDeviceChangedEvent> _inputDeviceHandler;
    private readonly Action<ZoneChangedEvent> _zoneHandler;
    private readonly Action<CampaignVictoryEvent> _victoryHandler;
    private readonly Action<EnemyAttackWindupEvent> _enemyWindupHandler;
    private readonly Action<ParrySuccessEvent> _parryHandler;
    private readonly Action<NpcInteractedEvent> _npcInteractedHandler;
    private readonly Action<CampfireRestedEvent> _campfireRestedHandler;
    private readonly Action<BossEncounterStartedEvent> _bossEncounterHandler;
    private readonly IntroCardDirector _introCards = new();
    private bool _guidanceSuppressed;
    private readonly GraphicsDevice _graphicsDevice;
    private readonly ViewportManager? _viewportManager;
    private readonly SpriteBatch _spriteBatch;
    private readonly Texture2D _pixel;

    private string _healthLabel = string.Empty;
    private string _staminaLabel = string.Empty;
    private string _dreadLabel = string.Empty;
    private string _lanternLabel = string.Empty;
    private string _levelLabel = string.Empty;
    private string _questHeaderLabel = string.Empty;
    private string _bossWeakPointLabel = string.Empty;
    private string _questNoneLabel = string.Empty;
    private string _questStateInProgressLabel = string.Empty;
    private string _questStateReadyLabel = string.Empty;
    private string _questStateCompletedLabel = string.Empty;
    private string _questStateLockedLabel = string.Empty;
    private string _questStateAvailableLabel = string.Empty;
    private bool _hasWayfinding;
    private Vector2 _wayfindingDirection;
    private string _inventoryTitleLabel = string.Empty;
    private string _mainHandSlotLabel = string.Empty;
    private string _offHandSlotLabel = string.Empty;
    private string _armorSlotLabel = string.Empty;
    private string _relicSlotLabel = string.Empty;
    private string _inventoryEmptyLabel = string.Empty;
    private string _inventoryHintLabel = string.Empty;
    private string _inventoryCloseLabel = string.Empty;
    private string _relicTitleLabel = string.Empty;
    private string _relicNoneLabel = string.Empty;
    private string _relicBlessingLabel = string.Empty;
    private string _relicCurseLabel = string.Empty;
    private string _relicTitleLine = string.Empty;
    private string _relicBlessingLine = string.Empty;
    private string _relicCurseLine = string.Empty;
    private string _cachedRelicId = string.Empty;
    private bool _relicLinesCached;
    private string _cachedGearMainHandId = string.Empty;
    private string _cachedGearOffHandId = string.Empty;
    private string _cachedGearRelicId = string.Empty;
    private bool _cachedGearLanternLit;
    private bool _gearLabelsCached;
    private string _activeGearMainHandLabel = string.Empty;
    private string _activeGearOffHandLabel = string.Empty;
    private string _activeGearRelicLabel = string.Empty;
    private string _gameOverTitleLabel = string.Empty;
    private string _gameOverXpLostLabel = string.Empty;
    private string _gameOverRespawnLabel = string.Empty;
    private string _victoryTitleLabel = string.Empty;
    private string _victoryCycleLabel = string.Empty;
    private string _victoryEnemiesLabel = string.Empty;
    private string _victoryParriesLabel = string.Empty;
    private string _victoryTimeLabel = string.Empty;
    private string _victoryDeathsLabel = string.Empty;
    private string _victoryDamageTakenLabel = string.Empty;
    private string _victoryZoneTimesLabel = string.Empty;
    private string _victoryBranchesLabel = string.Empty;
    private string _victoryFlagsLabel = string.Empty;
    private string _victoryActionNewGamePlusLabel = string.Empty;
    private string _victoryActionMenuLabel = string.Empty;
    private string _victoryCycleLine = string.Empty;
    private string _victoryEnemiesLine = string.Empty;
    private string _victoryParriesLine = string.Empty;
    private string _victoryTimeLine = string.Empty;
    private string _victoryDeathsLine = string.Empty;
    private string _victoryDamageTakenLine = string.Empty;
    private string _victoryZoneTimesLine = string.Empty;
    private string _victoryBranchesLine = string.Empty;
    private string _victoryFlagsLine = string.Empty;
    private string _victoryEndingTitle = string.Empty;
    private string _victoryEndingSummary = string.Empty;
    private string _summaryTimeLabel = string.Empty;
    private string _summaryKillsLabel = string.Empty;
    private string _summaryDamageDealtLabel = string.Empty;
    private string _summaryDamageTakenLabel = string.Empty;
    private string _summaryGoldLabel = string.Empty;
    private string _summaryVowsLabel = string.Empty;
    private string _summaryVowsNoneLabel = string.Empty;
    private string _summaryCycleLabel = string.Empty;
    private string _summaryZoneLabel = string.Empty;
    private string _summaryBestTimeLabel = string.Empty;
    private string _summaryMostKillsLabel = string.Empty;
    private string _summaryHighestCycleLabel = string.Empty;
    private string _summaryNewRecordLabel = string.Empty;
    private readonly List<string> _gameOverSummaryLines = new();
    private readonly List<string> _victorySummaryLines = new();
    private RunSummary? _runSummary;
    private PersonalRecordSaveData? _runRecord;
    private PersonalRecordUpdate _runRecordUpdate;

    private int _victoryCycle;
    private int _victoryEnemies;
    private int _victoryParries;
    private float _victoryPlayTime;
    private int _victoryDeaths;
    private float _victoryDamageTaken;
    private int _victoryBranches;
    private string _victoryZoneTimes = string.Empty;
    private int _victoryFlags;
    private bool _hasVictoryData;
    private float _victoryRepeatTimer;
    private float _selectionRepeatTimer;
    private float _elapsedSeconds;
    private bool _reduceFlashes;
    private string _campfireRestedBannerLabel = string.Empty;
    private float _campfireRestedBannerTimer;

    public HudRenderer(
        EntityManager entities,
        GraphicsDevice graphicsDevice,
        LocalizationService localization,
        IReadOnlyDictionary<string, ItemDefinition> items,
        InventoryService inventoryService,
        QuestService quests,
        EventBus events,
        ViewportManager? viewportManager = null,
        IReadOnlyDictionary<string, ZoneDefinition>? zones = null,
        Func<string, Texture2D?>? getTexture = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(graphicsDevice);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(inventoryService);
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(events);

        _stats = entities.GetPool<StatsComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _stealth = entities.GetPool<StealthComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _equipment = entities.GetPool<EquipmentComponent>();
        _localization = localization;
        _events = events;
        _items = items;
        _inventoryService = inventoryService;
        _quests = quests;
        List<ZoneDefinition> zoneList = new();

        if (zones is not null)
        {
            foreach (KeyValuePair<string, ZoneDefinition> pair in zones)
            {
                zoneList.Add(pair.Value);
            }
        }

        _zoneArray = zoneList.ToArray();
        _transforms = entities.GetPool<TransformComponent>();
        _npcs = entities.GetPool<NPCComponent>();
        _bosses = entities.GetPool<BossComponent>();
        _campfires = entities.GetPool<CampfireComponent>();
        _drops = entities.GetPool<WorldDropComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _profiles = entities.GetPool<PlayerProfileComponent>();

        // The legend caches its five badge and label strings on construction and on every real state change (T7.3).
        _legend = new ControlLegendCache(localization);
        _onboarding = new OnboardingDirector(localization);
        _inputDeviceHandler = OnInputDeviceChanged;
        _zoneHandler = OnLegendZoneChanged;
        _victoryHandler = OnCampaignVictory;
        _enemyWindupHandler = OnEnemyAttackWindup;
        _parryHandler = OnParrySuccess;
        _npcInteractedHandler = OnNpcInteracted;
        _campfireRestedHandler = OnCampfireRested;
        _bossEncounterHandler = OnBossEncounterStarted;
        events.Subscribe(_inputDeviceHandler);
        events.Subscribe(_zoneHandler);
        events.Subscribe(_victoryHandler);
        events.Subscribe(_enemyWindupHandler);
        events.Subscribe(_parryHandler);
        events.Subscribe(_npcInteractedHandler);
        events.Subscribe(_campfireRestedHandler);
        events.Subscribe(_bossEncounterHandler);

        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _getTexture = getTexture;
        _spriteBatch = new SpriteBatch(graphicsDevice);
        _pixel = new Texture2D(graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });

        RefreshStaticLabels();
        _localization.Changed += OnLocalizationChanged;
    }

    /// <summary>State and string cache of the input-aware control legend (T7.3).</summary>
    public ControlLegendCache Legend => _legend;

    /// <summary>Whether the HUD control legend is currently shown (T7.3); synced with persisted settings (T8.6).</summary>
    public bool IsLegendVisible => _legend.IsLegendVisible;

    /// <summary>Shows or hides the HUD control legend (T8.6 settings sync).</summary>
    public void SetLegendVisible(bool visible)
    {
        _legend.SetLegendVisible(visible);
    }

    /// <summary>First-run contextual hint director (T11.4).</summary>
    public OnboardingDirector Onboarding => _onboarding;

    /// <summary>Zone entry and boss intro card state (T26.7).</summary>
    public IntroCardDirector IntroCards => _introCards;

    /// <summary>Clears the per-run intro card flags for a new run or NG+ cycle (T26.7).</summary>
    public void ResetEntryCards() => _introCards.ResetRun();

    /// <summary>Pre-cached campfire rest summary banner text (T16.3).</summary>
    public string CampfireRestedBannerLabel => _campfireRestedBannerLabel;

    /// <summary>Remaining seconds the campfire rest summary banner stays visible (T16.3).</summary>
    public float CampfireRestedBannerTimer => _campfireRestedBannerTimer;

    /// <summary>Whether the campfire rest summary banner is currently visible (T16.3).</summary>
    public bool IsCampfireRestedBannerVisible => _campfireRestedBannerTimer > 0f;

    /// <summary>Persisted first-run hint step index (T11.4).</summary>
    public int OnboardingStep => _onboarding.StepIndex;

    /// <summary>Restores the persisted first-run hint step (T11.4).</summary>
    public void SetOnboardingStep(int stepIndex)
    {
        _onboarding.SetStep(stepIndex);
    }

    /// <summary>Restores the persisted first-run opening flag (T24.1); false starts the opening.</summary>
    public void SetIntroSeen(bool seen)
    {
        _onboarding.SetIntroSeen(seen);
    }

    /// <summary>Routes confirm/back input to the active first-run opening beat (T24.1).</summary>
    public void UpdateIntro(InputService input)
    {
        _onboarding.UpdateIntro(input);
    }

    /// <summary>Shows or hides the first-run hints from the persisted settings (T11.4).</summary>
    public void SetTutorialHintsEnabled(bool enabled)
    {
        _onboarding.SetHintsEnabled(enabled);
    }

    /// <summary>Dims full-screen veils and pulsing danger cues when the reduced-flash comfort setting is on (T24.3).</summary>
    public void SetReduceFlashes(bool reduceFlashes)
    {
        _reduceFlashes = reduceFlashes;
    }

    /// <summary>Hides the hint prompt while an overlay, shop, dialogue or menu owns the screen (T11.4).</summary>
    public void SetGuidanceSuppressed(bool suppressed)
    {
        _guidanceSuppressed = suppressed;
    }

    /// <summary>True while the interactive inventory overlay is shown.</summary>
    public bool IsInventoryOpen { get; private set; }

    /// <summary>Highlighted action of the victory summary screen (T8.5).</summary>
    public int VictorySelectedAction { get; private set; }

    /// <summary>Selected inventory row; always clamped to the current item count.</summary>
    public int SelectedInventorySlot { get; private set; }

    /// <summary>
    /// Height of an active bottom-right banner in UI-layout pixels (T14.5); the control legend shifts up by this
    /// height plus a gap so the two never intersect. Zero when no banner is active.
    /// </summary>
    public int BottomRightBannerHeight { get; set; }

    /// <summary>Height of one text line in 1080p screen pixels, including the gap to the next line.</summary>
    public static int LineHeight => (int)MathF.Round(GlyphHeight * TextScale * _uiTextScale) + ScaleUi(4);

    /// <summary>Screen advance of one glyph cell, including its spacing.</summary>
    public static int GlyphAdvance => (int)MathF.Round((GlyphWidth + GlyphSpacing) * TextScale * _uiTextScale);

    private static int GlyphTrailing => (int)MathF.Round(GlyphSpacing * TextScale * _uiTextScale);

    /// <summary>Height of one glyph cell in 1080p screen pixels at the current text scale (T24.3).</summary>
    public static int ScaledGlyphHeight => (int)MathF.Round(GlyphHeight * TextScale * _uiTextScale);

    private static int ScaledQuestPanelWidth => (int)MathF.Round(QuestPanelWidth * _uiTextScale);

    private static int ScaledInventoryPanelWidth => (int)MathF.Round(InventoryPanelWidth * _uiTextScale);

    /// <summary>Top Y of the onboarding tutorial prompt in 1080p screen pixels (T14.5), below the quest tracker.</summary>
    public const int TutorialPromptY = 84;

    /// <summary>Seconds the campfire rest summary banner stays visible (T16.3).</summary>
    public const float CampfireRestedBannerDuration = 2.5f;

    /// <summary>Gap between a bottom-right banner and the control legend in 1080p screen pixels (T14.5).</summary>
    public const int ControlLegendBannerGap = 12;

    /// <summary>Scales a pre-1080p pixel value by <see cref="UiScale"/> (1.5x at 1080p); non-finite scales yield 0.</summary>
    public static int ScaleUi(int basePixels, float scale = UiScale)
    {
        return float.IsFinite(scale)
            ? (int)MathF.Round(basePixels * MathF.Max(scale, 0f))
            : 0;
    }

    /// <summary>
    /// Full-screen veil rectangle in virtual UI units. Covers the whole virtual canvas at any viewport, so a
    /// `1920x1080` canvas is fully veiled even when the window is resized to a pillarboxed aspect ratio.
    /// </summary>
    public static Rectangle GetFullScreenRect(Point virtualViewport)
    {
        // A degenerate axis collapses the veil to nothing instead of a half-covering strip.
        if (virtualViewport.X <= 0 || virtualViewport.Y <= 0)
        {
            return Rectangle.Empty;
        }

        return new Rectangle(0, 0, virtualViewport.X, virtualViewport.Y);
    }

    /// <summary>
    /// Responsive viewport scale factor relative to the <c>1920x1080</c> virtual reference. Returns <c>1.0</c> at
    /// native <c>1080p</c> so 1080p-scaled HUD widgets render pixel-for-pixel without resampling.
    /// </summary>
    public static float GetViewportScale(int viewportWidth, int viewportHeight)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return 1f;
        }

        return Math.Clamp(
            MathF.Min(viewportWidth / (float)VirtualWidth, viewportHeight / (float)VirtualHeight),
            0.5f,
            2f);
    }

    /// <summary>Computes the virtual UI canvas size in 1080p-scaled units for the active viewport (T7.7 aspect-aware).</summary>
    public static Point GetVirtualViewportSize(int viewportWidth, int viewportHeight)
    {
        return ViewportManager.GetVirtualSize(viewportWidth, viewportHeight);
    }

    /// <summary>Anchors a panel rectangle to the top-right corner of the virtual viewport.</summary>
    public static Rectangle AnchorTopRight(int virtualWidth, int width, int height, int margin)
    {
        return new Rectangle(virtualWidth - margin - width, margin, width, height);
    }

    /// <summary>Anchors a panel rectangle to the bottom-right corner of the virtual viewport.</summary>
    public static Rectangle AnchorBottomRight(int virtualWidth, int virtualHeight, int width, int height, int margin)
    {
        return new Rectangle(virtualWidth - margin - width, virtualHeight - margin - height, width, height);
    }

    /// <summary>
    /// True when two centers are within <paramref name="range"/> of each other. A negative or non-finite range is
    /// never in reach, so a bad data value cannot light up the contextual legend row (T7.3).
    /// </summary>
    public static bool IsWithinRange(Vector2 a, Vector2 b, float range)
    {
        if (!float.IsFinite(range) || range < 0f)
        {
            return false;
        }

        return Vector2.DistanceSquared(a, b) <= range * range;
    }

    /// <summary>
    /// Anchors a panel to the bottom-center of the virtual viewport and clamps it inside the canvas, so the hint
    /// panel stays within 16:9 and 16:10 viewports (T11.4).
    /// </summary>
    public static Rectangle AnchorBottomCenter(int virtualWidth, int virtualHeight, int width, int height, int margin)
    {
        if (virtualWidth <= 0 || virtualHeight <= 0)
        {
            return Rectangle.Empty;
        }

        int clampedWidth = Math.Clamp(width, 0, virtualWidth);
        int clampedHeight = Math.Clamp(height, 0, virtualHeight);
        int x = Math.Clamp((virtualWidth - clampedWidth) / 2, 0, virtualWidth - clampedWidth);
        int y = Math.Clamp(virtualHeight - margin - clampedHeight, 0, virtualHeight - clampedHeight);
        return new Rectangle(x, y, clampedWidth, clampedHeight);
    }

    /// <summary>Anchors a panel rectangle to the geometric center of the virtual viewport.</summary>
    public static Rectangle AnchorCenter(int virtualWidth, int virtualHeight, int width, int height)
    {
        return new Rectangle((virtualWidth - width) / 2, (virtualHeight - height) / 2, width, height);
    }

    /// <summary>Anchors a panel to the top-center of the virtual viewport at <paramref name="y"/> (T14.5).</summary>
    public static Rectangle AnchorTopCenter(int virtualWidth, int width, int height, int y)
    {
        if (virtualWidth <= 0)
        {
            return Rectangle.Empty;
        }

        int clampedWidth = Math.Clamp(width, 0, virtualWidth);
        return new Rectangle((virtualWidth - clampedWidth) / 2, y, clampedWidth, height);
    }

    /// <summary>Bounds of the onboarding tutorial prompt at <see cref="TutorialPromptY"/> (T14.5).</summary>
    public static Rectangle GetTutorialPromptBounds(Point virtualViewport, int width, int height)
    {
        if (virtualViewport.X <= 0 || virtualViewport.Y <= 0)
        {
            return Rectangle.Empty;
        }

        return AnchorTopCenter(virtualViewport.X, width, height, TutorialPromptY);
    }

    /// <summary>
    /// Bounds of the bottom-right control legend (T14.5). An active bottom-right banner of
    /// <paramref name="bottomBannerHeight"/> shifts the legend upward by the banner height plus a gap.
    /// </summary>
    public static Rectangle GetControlLegendBounds(Point virtualViewport, int width, int height, int bottomBannerHeight = 0)
    {
        if (virtualViewport.X <= 0 || virtualViewport.Y <= 0)
        {
            return Rectangle.Empty;
        }

        int shift = bottomBannerHeight > 0 ? bottomBannerHeight + ScaleUi(ControlLegendBannerGap) : 0;
        return new Rectangle(
            virtualViewport.X - Margin - width,
            virtualViewport.Y - Margin - height - shift,
            width,
            height);
    }

    /// <summary>Squared pixel width of a text run drawn with the built-in debug font.</summary>
    public static int MeasureTextWidth(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        return (text.Length * GlyphAdvance) - GlyphTrailing;
    }

    /// <summary>
    /// Draws a text run with the built-in pixel font into any <see cref="SpriteBatch"/> batch that is already begun.
    /// The shop overlay uses it so both overlays share one glyph table and need no font asset (T7.5).
    /// </summary>
    public static int DrawOverlayText(SpriteBatch spriteBatch, Texture2D pixel, string? text, int x, int y, Color color)
    {
        ArgumentNullException.ThrowIfNull(spriteBatch);
        ArgumentNullException.ThrowIfNull(pixel);

        if (string.IsNullOrEmpty(text))
        {
            return x;
        }

        for (int i = 0; i < text.Length; i++)
        {
            DrawOverlayGlyph(spriteBatch, pixel, text[i], x, y, color);
            x += GlyphAdvance;
        }

        return x - GlyphTrailing;
    }

    /// <summary>Draws a slice of an existing string without allocating a substring (T14.5).</summary>
    public static int DrawOverlayText(SpriteBatch spriteBatch, Texture2D pixel, string? text, int start, int length, int x, int y, Color color)
    {
        ArgumentNullException.ThrowIfNull(spriteBatch);
        ArgumentNullException.ThrowIfNull(pixel);

        if (string.IsNullOrEmpty(text) || length <= 0 || start < 0 || start >= text.Length)
        {
            return x;
        }

        int end = Math.Min(text.Length, start + length);

        for (int i = start; i < end; i++)
        {
            DrawOverlayGlyph(spriteBatch, pixel, text[i], x, y, color);
            x += GlyphAdvance;
        }

        return x - GlyphTrailing;
    }

    /// <summary>Draws a signed integer with the built-in pixel font without allocating a string.</summary>
    public static int DrawOverlayNumber(SpriteBatch spriteBatch, Texture2D pixel, int value, int x, int y, Color color)
    {
        ArgumentNullException.ThrowIfNull(spriteBatch);
        ArgumentNullException.ThrowIfNull(pixel);

        Span<char> digits = stackalloc char[12];

        if (!value.TryFormat(digits, out int written, default, CultureInfo.InvariantCulture))
        {
            return x;
        }

        for (int i = 0; i < written; i++)
        {
            DrawOverlayGlyph(spriteBatch, pixel, digits[i], x, y, color);
            x += GlyphAdvance;
        }

        return x - GlyphTrailing;
    }

    private static void DrawOverlayGlyph(SpriteBatch spriteBatch, Texture2D pixel, char glyph, int x, int y, Color color)
    {
        if (!_glyphs.TryGetValue(NormalizeGlyph(glyph), out string[]? rows))
        {
            return;
        }

        for (int row = 0; row < GlyphHeight; row++)
        {
            string bits = rows[row];

            for (int column = 0; column < GlyphWidth; column++)
            {
                if (bits[column] != '#')
                {
                    continue;
                }

                int left = x + (int)MathF.Round(column * TextScale * _uiTextScale);
                int right = x + (int)MathF.Round((column + 1) * TextScale * _uiTextScale);
                int top = y + (int)MathF.Round(row * TextScale * _uiTextScale);
                int bottom = y + (int)MathF.Round((row + 1) * TextScale * _uiTextScale);
                spriteBatch.Draw(
                    pixel,
                    new Rectangle(left, top, Math.Max(right - left, 1), Math.Max(bottom - top, 1)),
                    color);
            }
        }
    }

    /// <summary>
    /// Fill fraction of a bar, clamped to <c>0..1</c>. A non-positive or non-finite maximum, or a non-finite
    /// current value, yields an empty bar instead of a crash or a NaN rectangle.
    /// </summary>
    public static float GetBarFraction(float current, float max)
    {
        if (!float.IsFinite(current) || !float.IsFinite(max) || max <= 0f)
        {
            return 0f;
        }

        return Math.Clamp(current / max, 0f, 1f);
    }

    /// <summary>Clipped fill rectangle of a bar, anchored on its left edge.</summary>
    public static Rectangle GetBarFill(Rectangle bar, float fraction)
    {
        float clamped = float.IsFinite(fraction) ? Math.Clamp(fraction, 0f, 1f) : 0f;
        return new Rectangle(bar.X, bar.Y, (int)MathF.Round(bar.Width * clamped), bar.Height);
    }

    /// <summary>
    /// Moves a list selection by <paramref name="delta"/> and wraps it into <c>0..count-1</c>. An empty list always
    /// reports row zero, and a zero delta only clamps the current row.
    /// </summary>
    public static int WrapSelection(int current, int count, int delta)
    {
        if (count <= 0)
        {
            return 0;
        }

        if (delta == 0)
        {
            return Math.Clamp(current, 0, count - 1);
        }

        int wrapped = (current + delta) % count;
        return wrapped < 0 ? wrapped + count : wrapped;
    }

    /// <summary>Clamps a row index into <c>0..count-1</c>; an empty list reports row zero.</summary>
    public static int ClampSelection(int current, int count)
    {
        return count <= 0 ? 0 : Math.Clamp(current, 0, count - 1);
    }

    /// <summary>
    /// Localization key of a class display name, for example <c>class.vanguard.name</c>. An unknown or empty class
    /// id returns an empty key, so the caller can fall back to the raw id.
    /// </summary>
    public static string GetClassLocalizationKey(string? classId)
    {
        return classId switch
        {
            "Vanguard" => "class.vanguard.name",
            "Stalker" => "class.stalker.name",
            "WitchHunter" => "class.witchHunter.name",
            _ => string.Empty,
        };
    }

    /// <summary>
    /// Localization key of a quest kill target, for example <c>quest.target.beast</c>. An unknown target id returns
    /// an empty key, so the caller falls back to the raw data id.
    /// </summary>
    public static string GetObjectiveTargetKey(string? targetId)
    {
        return targetId switch
        {
            "Beast" => "quest.target.beast",
            "Human" => "quest.target.human",
            "Monster" => "quest.target.monster",
            _ => string.Empty,
        };
    }

    /// <summary>Indicator color of the off-hand lantern: warm yellow while lit, dim grey while unlit.</summary>
    public static Color GetLanternColor(bool isLanternLit)
    {
        return isLanternLit ? _lanternLitColor : _lanternUnlitColor;
    }

    /// <summary>
    /// Color of the Dread bar (T6.4). Composed keeps the calm purple; Rattled and Terrified pulse toward crimson at
    /// <see cref="DreadPulseSpeed"/>, so <paramref name="timeSeconds"/> only shifts the phase of the pulse.
    /// </summary>
    public static Color GetDreadBarColor(DreadThreshold threshold, float timeSeconds)
    {
        if (threshold == DreadThreshold.Composed)
        {
            return _dreadColor;
        }

        Color danger = threshold == DreadThreshold.Terrified ? _dreadTerrifiedColor : _dreadRattledColor;
        float phase = float.IsFinite(timeSeconds) ? timeSeconds : 0f;
        float pulse = 0.5f + (0.5f * MathF.Sin(phase * DreadPulseSpeed * MathF.Tau));
        return Color.Lerp(_dreadColor, danger, pulse);
    }

    /// <summary>Turns the inventory overlay on or off; opening always starts on the first row.</summary>
    public void ToggleInventory()
    {
        IsInventoryOpen = !IsInventoryOpen;
        SelectedInventorySlot = 0;
        _selectionRepeatTimer = 0f;
    }

    /// <summary>
    /// Drives the HUD: the inventory toggle, the row selection with a repeat delay and the equip/use command.
    /// Gameplay keeps running underneath, so only the overlay reacts to these inputs.
    /// </summary>
    public void Update(float dt, InputService input)
    {
        ArgumentNullException.ThrowIfNull(input);

        _elapsedSeconds += MathF.Max(dt, 0f);
        _introCards.Update(MathF.Max(dt, 0f), input.IsConfirmPressed);
        if (_campfireRestedBannerTimer > 0f)
        {
            _campfireRestedBannerTimer = MathF.Max(_campfireRestedBannerTimer - MathF.Max(dt, 0f), 0f);
        }
        RefreshRelicLinesIfNeeded();
        RefreshGearLabelsIfNeeded();
        UpdateWayfinding();
        UpdateOnboarding(dt, input);

        // The legend toggle must work even while the inventory overlay owns the other inputs.
        if (input.IsLegendTogglePressed)
        {
            _legend.ToggleLegendVisible();
        }

        UpdateLegendState(input.ActiveDevice);

        if (input.IsInventoryPressed)
        {
            ToggleInventory();
        }

        if (!IsInventoryOpen)
        {
            return;
        }

        HandleSelection(MathF.Max(dt, 0f), input.MoveDirection.Y);

        if (input.IsInteractPressed)
        {
            TryUseSelectedItem();
        }
    }

    /// <summary>Moves the selection with the repeat delay while the vertical axis stays pushed.</summary>
    public void HandleSelection(float dt, float verticalAxis)
    {
        if (MathF.Abs(verticalAxis) < SelectionDeadZone)
        {
            _selectionRepeatTimer = 0f;
            return;
        }

        if (_selectionRepeatTimer > 0f)
        {
            _selectionRepeatTimer -= dt;

            if (_selectionRepeatTimer > 0f)
            {
                return;
            }
        }

        int count = GetSelectedInventory(out InventoryComponent? inventory) && inventory is not null
            ? inventory.Items.Count
            : 0;
        SelectedInventorySlot = WrapSelection(SelectedInventorySlot, count, verticalAxis > 0f ? 1 : -1);
        _selectionRepeatTimer = SelectionRepeatDelay;
    }

    /// <summary>
    /// Equips or uses the item in the selected row. Consumables are used, weapons, armor and off-hands are equipped,
    /// and quest items are ignored. Returns <see langword="true"/> when the action changed the player.
    /// </summary>
    public bool TryUseSelectedItem()
    {
        if (!IsInventoryOpen || !GetSelectedInventory(out InventoryComponent? inventory))
        {
            return false;
        }

        int player = FindPlayer();

        if (player < 0 || inventory is null || inventory.Items.Count == 0)
        {
            return false;
        }

        SelectedInventorySlot = ClampSelection(SelectedInventorySlot, inventory.Items.Count);
        InventorySlot slot = inventory.Items[SelectedInventorySlot];

        EquipmentComponent equipment = default;
        bool hasEquipment = _equipment.TryGet(player, out equipment);
        bool isEquipped = hasEquipment && IsEquipped(equipment, inventory, slot.ItemId);

        bool applied = isEquipped
            ? _inventoryService.UnequipItem(player, slot.ItemId)
            : TryUseOrEquip(_inventoryService, player, slot.ItemId, _items);

        // Using the last item of a stack removes the row, so the selection has to follow the shorter list.
        SelectedInventorySlot = ClampSelection(SelectedInventorySlot, inventory.Items.Count);
        return applied;
    }

    /// <summary>
    /// Applies one item command through the inventory service: consumables are used, equippable items are equipped,
    /// quest items and unknown ids are ignored. Static so the command is testable without a graphics device.
    /// </summary>
    public static bool TryUseOrEquip(
        InventoryService inventoryService,
        int entityId,
        string? itemId,
        IReadOnlyDictionary<string, ItemDefinition> items)
    {
        ArgumentNullException.ThrowIfNull(inventoryService);
        ArgumentNullException.ThrowIfNull(items);

        if (string.IsNullOrWhiteSpace(itemId) || !items.TryGetValue(itemId, out ItemDefinition? item))
        {
            return false;
        }

        return item.Type switch
        {
            ItemType.Consumable => inventoryService.UseConsumable(entityId, item.Id),
            ItemType.Weapon or ItemType.OffHand or ItemType.Armor => inventoryService.EquipItem(entityId, item.Id),
            _ => false,
        };
    }

    /// <summary>Slots of the equipped-gear paperdoll (T14.6).</summary>
    public enum EquipSlot
    {
        None = 0,
        MainHand = 1,
        OffHand = 2,
        Armor = 3,
        Relic = 4,
    }

    /// <summary>Lantern state shown by the active-gear widget (T14.6).</summary>
    public enum LanternGearState
    {
        NotEquipped = 0,
        EquippedUnlit = 1,
        EquippedLit = 2,
    }

    /// <summary>Resolves which equipped slot owns <paramref name="itemId"/> (T14.6).</summary>
    public static EquipSlot ResolveEquippedSlot(EquipmentComponent equipment, InventoryComponent? inventory, string? itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return EquipSlot.None;
        }

        if (string.Equals(equipment.MainHandItemId, itemId, StringComparison.OrdinalIgnoreCase))
        {
            return EquipSlot.MainHand;
        }

        if (string.Equals(equipment.OffHandItemId, itemId, StringComparison.OrdinalIgnoreCase))
        {
            return EquipSlot.OffHand;
        }

        if (string.Equals(equipment.ArmorItemId, itemId, StringComparison.OrdinalIgnoreCase))
        {
            return EquipSlot.Armor;
        }

        if (inventory is not null && string.Equals(inventory.EquippedRelicId, itemId, StringComparison.OrdinalIgnoreCase))
        {
            return EquipSlot.Relic;
        }

        return EquipSlot.None;
    }

    /// <summary>Alias for <see cref="ResolveEquippedSlot"/> (T14.6).</summary>
    public static EquipSlot GetEquippedSlot(EquipmentComponent equipment, InventoryComponent? inventory, string? itemId)
        => ResolveEquippedSlot(equipment, inventory, itemId);

    /// <summary>Alias for <see cref="ResolveEquippedSlot"/> (T14.6).</summary>
    public static EquipSlot GetEquippedSlot(EquipmentComponent equipment, string? itemId)
        => ResolveEquippedSlot(equipment, null, itemId);

    /// <summary>True when <paramref name="itemId"/> is currently equipped in any slot (T14.6).</summary>
    public static bool IsEquipped(EquipmentComponent equipment, InventoryComponent? inventory, string? itemId)
        => ResolveEquippedSlot(equipment, inventory, itemId) != EquipSlot.None;

    /// <summary>True when <paramref name="itemId"/> is currently equipped in any slot (T14.6).</summary>
    public static bool IsEquipped(EquipmentComponent equipment, string? itemId)
        => IsEquipped(equipment, null, itemId);

    /// <summary>Alias: equipped-item check (T14.6).</summary>
    public static bool IsItemEquipped(EquipmentComponent equipment, InventoryComponent? inventory, string? itemId)
        => IsEquipped(equipment, inventory, itemId);

    /// <summary>Alias: equipped-item check (T14.6).</summary>
    public static bool IsItemEquipped(EquipmentComponent equipment, string? itemId)
        => IsEquipped(equipment, null, itemId);

    /// <summary>Equipped item id for the main hand (T14.6).</summary>
    public static string GetMainHandItemId(EquipmentComponent equipment)
        => equipment.MainHandItemId ?? string.Empty;

    /// <summary>Equipped item id for the off hand (T14.6).</summary>
    public static string GetOffHandItemId(EquipmentComponent equipment)
        => equipment.OffHandItemId ?? string.Empty;

    /// <summary>Equipped item id for armor (T14.6).</summary>
    public static string GetArmorItemId(EquipmentComponent equipment)
        => equipment.ArmorItemId ?? string.Empty;

    /// <summary>Equipped relic id (T14.6).</summary>
    public static string GetEquippedRelicId(InventoryComponent? inventory)
        => inventory?.EquippedRelicId ?? string.Empty;

    /// <summary>Localized equipped tag for the bag list (T14.6).</summary>
    public static string GetEquippedTag(LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        return localization.Get("ui.equip.equippedTag");
    }

    /// <summary>Localized equipped tag for the bag list, or empty when not equipped (T14.6).</summary>
    public static string GetEquippedTag(LocalizationService localization, bool isEquipped)
    {
        if (!isEquipped)
        {
            return string.Empty;
        }

        return GetEquippedTag(localization);
    }

    /// <summary>Constant equipped tags used by the bag list (T14.6).</summary>
    public const string EquippedTagEn = "[E]";
    public const string EquippedTagPl = "[ZAŁ.]";

    /// <summary>True when a bag entry is the equipped item (tag matching) (T14.6).</summary>
    public static bool IsEquippedTag(string? tag)
    {
        return string.Equals(tag, EquippedTagEn, StringComparison.Ordinal)
            || string.Equals(tag, EquippedTagPl, StringComparison.Ordinal)
            || string.Equals(tag, "[E]", StringComparison.Ordinal)
            || string.Equals(tag, "[ZAŁ.]", StringComparison.Ordinal);
    }

    /// <summary>Resolves the lantern gear state for the active-gear widget (T14.6).</summary>
    public static LanternGearState GetLanternGearState(EquipmentComponent equipment, StealthComponent stealth)
    {
        if (string.IsNullOrWhiteSpace(equipment.OffHandItemId)
            || !string.Equals(equipment.OffHandItemId, "Lantern", StringComparison.OrdinalIgnoreCase))
        {
            // Off-hand may store a different lantern id; treat any item whose id contains Lantern as a lantern.
            if (string.IsNullOrWhiteSpace(equipment.OffHandItemId)
                || !equipment.OffHandItemId.Contains("Lantern", StringComparison.OrdinalIgnoreCase))
            {
                return LanternGearState.NotEquipped;
            }
        }

        return stealth.IsLanternLit ? LanternGearState.EquippedLit : LanternGearState.EquippedUnlit;
    }

    /// <summary>Alias for <see cref="GetLanternGearState"/> (T14.6).</summary>
    public static LanternGearState GetLanternState(EquipmentComponent equipment, StealthComponent stealth)
        => GetLanternGearState(equipment, stealth);

    /// <summary>Alias for <see cref="GetLanternGearState"/> (T14.6).</summary>
    public static LanternGearState ResolveLanternState(EquipmentComponent equipment, StealthComponent stealth)
        => GetLanternGearState(equipment, stealth);

    /// <summary>
    /// Main menu option under the class picker, for example <c>Continue</c> when a save slot exists (T5.3).
    /// </summary>
    public void DrawMenuOption(string label)
    {
        if (string.IsNullOrEmpty(label))
        {
            return;
        }

        BeginUiBatch(out Point viewport);

        int width = MeasureTextWidth(label) + (PanelPadding * 2);
        int height = LineHeight + (PanelPadding * 2);
        Rectangle panel = new(
            (viewport.X - width) / 2,
            (viewport.Y / 2) + ScaleUi(80),
            width,
            height);

        DrawPanel(panel);
        DrawText(label, panel.X + PanelPadding, panel.Y + PanelPadding, _labelColor);

        _spriteBatch.End();
    }

    /// <summary>Draws the whole HUD in screen space. Call once per frame while the world is visible.</summary>
    public void Draw()
    {
        BeginUiBatch(out Point viewport);

        int player = FindPlayer();

        if (player >= 0)
        {
            DrawVitals(player);
            DrawActiveGearWidget(player, viewport);
        }

        DrawQuestTracker(viewport.X);
        DrawBossBar(viewport);
        DrawIntroCard(viewport);
        DrawControlLegend(viewport);
        DrawOnboardingPrompt(viewport);

        if (_campfireRestedBannerTimer > 0f && !string.IsNullOrEmpty(_campfireRestedBannerLabel))
        {
            int bannerWidth = MeasureTextWidth(_campfireRestedBannerLabel);
            int bannerX = (viewport.X - bannerWidth) / 2;
            DrawText(_campfireRestedBannerLabel, bannerX, 60, _labelColor);
        }

        if (IsInventoryOpen)
        {
            DrawInventory(player, viewport);
        }

        _spriteBatch.End();
    }

    /// <summary>
    /// Death overlay (T5.2): a dark veil, the death title, the lost experience and the respawn hint. Drawn by the
    /// game on top of the world while <see cref="Systems.PlayerDeathSystem.IsPlayerDead"/> is true.
    /// </summary>
    public void DrawGameOver(int lostXp)
    {
        BeginUiBatch(out Point viewport);

        int widest = Math.Max(MeasureTextWidth(_gameOverTitleLabel), MeasureTextWidth(_gameOverRespawnLabel));
        int summaryLines = _gameOverSummaryLines.Count;

        for (int i = 0; i < summaryLines; i++)
        {
            widest = Math.Max(widest, MeasureTextWidth(_gameOverSummaryLines[i]));
        }

        int panelWidth = Math.Max(widest + (PanelPadding * 2), ScaleUi(260));
        int panelHeight = (PanelPadding * 2) + (LineHeight * (3 + summaryLines)) + ScaleUi(12);
        Rectangle panel = AnchorCenter(viewport.X, viewport.Y, panelWidth, panelHeight);

        _spriteBatch.Draw(_pixel, GetFullScreenRect(viewport), GetVeilColor());
        DrawPanel(panel);

        int y = panel.Y + PanelPadding;
        DrawText(_gameOverTitleLabel, panel.X + ((panelWidth - MeasureTextWidth(_gameOverTitleLabel)) / 2), y, _gameOverTitleColor);

        y += LineHeight + ScaleUi(4);
        int x = DrawText(_gameOverXpLostLabel, panel.X + PanelPadding, y, _hintColor);
        DrawNumber(lostXp, x + ScaleUi(6), y, _labelColor);

        for (int i = 0; i < summaryLines; i++)
        {
            y += LineHeight;
            string line = _gameOverSummaryLines[i];
            DrawText(line, panel.X + ((panelWidth - MeasureTextWidth(line)) / 2), y, _labelColor);
        }

        y += LineHeight + ScaleUi(4);
        DrawText(_gameOverRespawnLabel, panel.X + ((panelWidth - MeasureTextWidth(_gameOverRespawnLabel)) / 2), y, _labelColor);

        _spriteBatch.End();
    }

    /// <summary>
    /// Victory summary screen (T8.5): a dark veil over the frozen world, the localized title, the Ashen Pilgrimage
    /// cycle, the pre-formatted run summary lines and the two actions. Every string was formatted once when
    /// <see cref="CampaignVictoryEvent"/> fired, so drawing allocates nothing.
    /// </summary>
    public void DrawVictory()
    {
        BeginUiBatch(out Point viewport);

        int widest = Math.Max(MeasureTextWidth(_victoryTitleLabel), MeasureTextWidth(_victoryCycleLine));
        widest = Math.Max(widest, MeasureTextWidth(_victoryEndingTitle));
        widest = Math.Max(widest, MeasureTextWidth(_victoryEndingSummary));
        widest = Math.Max(widest, MeasureTextWidth(_victoryEnemiesLine));
        widest = Math.Max(widest, MeasureTextWidth(_victoryParriesLine));
        widest = Math.Max(widest, MeasureTextWidth(_victoryTimeLine));
        widest = Math.Max(widest, MeasureTextWidth(_victoryDeathsLine));
        widest = Math.Max(widest, MeasureTextWidth(_victoryDamageTakenLine));
        widest = Math.Max(widest, MeasureTextWidth(_victoryZoneTimesLine));
        widest = Math.Max(widest, MeasureTextWidth(_victoryBranchesLine));
        widest = Math.Max(widest, MeasureTextWidth(_victoryFlagsLine));
        widest = Math.Max(widest, MeasureTextWidth(_victoryActionNewGamePlusLabel));
        widest = Math.Max(widest, MeasureTextWidth(_victoryActionMenuLabel));

        int summaryLines = _victorySummaryLines.Count;

        for (int i = 0; i < summaryLines; i++)
        {
            widest = Math.Max(widest, MeasureTextWidth(_victorySummaryLines[i]));
        }

        int panelWidth = Math.Max(widest + (PanelPadding * 2), ScaleUi(360));
        int endingLines = _victoryEndingTitle.Length > 0 ? 2 : 0;
        int panelHeight = (PanelPadding * 2) + (LineHeight * (13 + endingLines + summaryLines)) + ScaleUi(16);
        Rectangle panel = AnchorCenter(viewport.X, viewport.Y, panelWidth, panelHeight);

        _spriteBatch.Draw(_pixel, GetFullScreenRect(viewport), GetVeilColor());
        DrawPanel(panel);

        int y = panel.Y + PanelPadding;
        DrawText(_victoryTitleLabel, panel.X + ((panelWidth - MeasureTextWidth(_victoryTitleLabel)) / 2), y, _victoryTitleColor);
        y += LineHeight + ScaleUi(4);
        DrawText(_victoryCycleLine, panel.X + ((panelWidth - MeasureTextWidth(_victoryCycleLine)) / 2), y, _hintColor);

        if (_victoryEndingTitle.Length > 0)
        {
            y += LineHeight + ScaleUi(4);
            DrawText(_victoryEndingTitle, panel.X + ((panelWidth - MeasureTextWidth(_victoryEndingTitle)) / 2), y, _victoryTitleColor);
            y += LineHeight;
            DrawText(_victoryEndingSummary, panel.X + ((panelWidth - MeasureTextWidth(_victoryEndingSummary)) / 2), y, _labelColor);
        }

        y += LineHeight + ScaleUi(8);
        DrawText(_victoryEnemiesLine, panel.X + PanelPadding, y, _labelColor);
        y += LineHeight;
        DrawText(_victoryParriesLine, panel.X + PanelPadding, y, _labelColor);
        y += LineHeight;
        DrawText(_victoryTimeLine, panel.X + PanelPadding, y, _labelColor);
        y += LineHeight;
        DrawText(_victoryDeathsLine, panel.X + PanelPadding, y, _labelColor);
        y += LineHeight;
        DrawText(_victoryDamageTakenLine, panel.X + PanelPadding, y, _labelColor);
        y += LineHeight;
        DrawText(_victoryZoneTimesLine, panel.X + PanelPadding, y, _labelColor);
        y += LineHeight;
        DrawText(_victoryBranchesLine, panel.X + PanelPadding, y, _labelColor);
        y += LineHeight;
        DrawText(_victoryFlagsLine, panel.X + PanelPadding, y, _labelColor);

        for (int i = 0; i < summaryLines; i++)
        {
            y += LineHeight;
            string line = _victorySummaryLines[i];
            DrawText(line, panel.X + ((panelWidth - MeasureTextWidth(line)) / 2), y, _labelColor);
        }

        y += LineHeight + ScaleUi(8);
        DrawVictoryAction(panel, panelWidth, y, VictoryActionNewGamePlus, _victoryActionNewGamePlusLabel);
        y += LineHeight + ScaleUi(4);
        DrawVictoryAction(panel, panelWidth, y, VictoryActionReturnToMenu, _victoryActionMenuLabel);

        _spriteBatch.End();
    }

    /// <summary>
    /// Sets the post-run summary shown by the death or victory screen (T26.5). The lines are formatted once here,
    /// so <see cref="DrawGameOver"/> and <see cref="DrawVictory"/> still allocate nothing.
    /// </summary>
    public void SetRunSummary(RunSummary summary, PersonalRecordSaveData? record, PersonalRecordUpdate recordUpdate)
    {
        _runSummary = summary ?? throw new ArgumentNullException(nameof(summary));
        _runRecord = record;
        _runRecordUpdate = recordUpdate;
        RebuildRunSummaryLines();
    }

    /// <summary>
    /// Drives the victory summary selection (T8.5). Returns the chosen action index on the interact or attack press,
    /// or <c>-1</c> when nothing was chosen this frame.
    /// </summary>
    public int UpdateVictory(float dt, InputService input)
    {
        ArgumentNullException.ThrowIfNull(input);

        float step = MathF.Max(dt, 0f);
        _elapsedSeconds += step;
        HandleVictorySelection(step, input.MoveDirection.Y);

        if (input.IsInteractPressed || input.IsAttackPressed)
        {
            return VictorySelectedAction;
        }

        return -1;
    }

    /// <summary>Moves the victory selection with the same repeat delay as the inventory overlay.</summary>
    public void HandleVictorySelection(float dt, float verticalAxis)
    {
        if (MathF.Abs(verticalAxis) < SelectionDeadZone)
        {
            _victoryRepeatTimer = 0f;
            return;
        }

        if (_victoryRepeatTimer > 0f)
        {
            _victoryRepeatTimer -= dt;

            if (_victoryRepeatTimer > 0f)
            {
                return;
            }
        }

        VictorySelectedAction = WrapSelection(VictorySelectedAction, VictoryActionCount, verticalAxis > 0f ? 1 : -1);
        _victoryRepeatTimer = SelectionRepeatDelay;
    }

    private static readonly int[] _romanValues = { 1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1 };
    private static readonly string[] _romanSymbols = { "M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I" };

    /// <summary>Roman numeral of a cycle number, for example <c>1</c> -> <c>I</c>; zero and negatives report <c>0</c>.</summary>
    public static string GetRomanNumeral(int value)
    {
        if (value <= 0)
        {
            return "0";
        }

        if (value >= 4000)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        StringBuilder builder = new();
        int remaining = value;

        for (int i = 0; i < _romanValues.Length; i++)
        {
            while (remaining >= _romanValues[i])
            {
                builder.Append(_romanSymbols[i]);
                remaining -= _romanValues[i];
            }
        }

        return builder.ToString();
    }

    private void DrawVictoryAction(Rectangle panel, int panelWidth, int y, int action, string label)
    {
        Rectangle row = new(panel.X + PanelPadding, y - ScaleUi(2), panelWidth - (PanelPadding * 2), LineHeight);

        if (VictorySelectedAction == action)
        {
            _spriteBatch.Draw(_pixel, row, _selectionColor);
        }

        DrawText(label, panel.X + ((panelWidth - MeasureTextWidth(label)) / 2), y, _labelColor);
    }

    private void OnCampaignVictory(CampaignVictoryEvent evt)
    {
        _victoryCycle = Math.Max(evt.NewGamePlusCycle, 0);
        _victoryEnemies = Math.Max(evt.EnemiesSlain, 0);
        _victoryParries = Math.Max(evt.ParriesLanded, 0);
        _victoryPlayTime = float.IsFinite(evt.PlayTimeSeconds) && evt.PlayTimeSeconds > 0f ? evt.PlayTimeSeconds : 0f;
        _victoryDeaths = Math.Max(evt.Deaths, 0);
        _victoryDamageTaken = float.IsFinite(evt.DamageTaken) && evt.DamageTaken > 0f ? evt.DamageTaken : 0f;
        _victoryBranches = Math.Max(evt.QuestBranches, 0);
        _victoryZoneTimes = evt.ZoneTimeSummary ?? string.Empty;
        _victoryFlags = _quests.WorldFlags.Count;
        ResolveVictoryEnding();
        _hasVictoryData = true;
        VictorySelectedAction = 0;
        _victoryRepeatTimer = 0f;
        FormatVictoryLines();
    }

    /// <summary>Picks the localized ending banner of the chosen finale branch (T19.3); empty when none was chosen.</summary>
    private void ResolveVictoryEnding()
    {
        if (_quests.HasWorldFlag("ending_rekindle"))
        {
            _victoryEndingTitle = _localization.Get("ui.victory.ending.rekindle.title");
            _victoryEndingSummary = _localization.Get("ui.victory.ending.rekindle.summary");
            return;
        }

        if (_quests.HasWorldFlag("ending_embrace_ash"))
        {
            _victoryEndingTitle = _localization.Get("ui.victory.ending.embraceAsh.title");
            _victoryEndingSummary = _localization.Get("ui.victory.ending.embraceAsh.summary");
            return;
        }

        _victoryEndingTitle = string.Empty;
        _victoryEndingSummary = string.Empty;
    }

    private void RebuildRunSummaryLines()
    {
        _gameOverSummaryLines.Clear();
        _victorySummaryLines.Clear();

        if (_runSummary is null)
        {
            return;
        }

        RunSummary summary = _runSummary;
        List<string> target = summary.IsVictory ? _victorySummaryLines : _gameOverSummaryLines;

        if (!summary.IsVictory)
        {
            target.Add(_summaryTimeLabel + ": " + FormatPlayTime(summary.PlayTimeSeconds));
        }

        target.Add(FormatKillsLine(summary));
        target.Add(_summaryDamageDealtLabel + ": " + ((int)MathF.Round(summary.DamageDealt)).ToString(CultureInfo.InvariantCulture));

        if (!summary.IsVictory)
        {
            target.Add(_summaryDamageTakenLabel + ": " + ((int)MathF.Round(summary.DamageTaken)).ToString(CultureInfo.InvariantCulture));
        }

        target.Add(_summaryGoldLabel + ": " + summary.GoldEarned.ToString(CultureInfo.InvariantCulture));
        target.Add(_summaryVowsLabel + ": " + FormatActiveVows(summary));
        target.Add(_summaryCycleLabel + ": " + summary.NewGamePlusCycle.ToString(CultureInfo.InvariantCulture));
        target.Add(_summaryZoneLabel + ": " + FormatZoneReached(summary.ZoneReached));

        PersonalRecordSaveData? record = _runRecord;

        if (record is not null)
        {
            target.Add(_summaryBestTimeLabel + ": " + FormatRecordTime(record.BestTimeSeconds) + NewRecordSuffix(_runRecordUpdate.NewBestTime));
            target.Add(_summaryMostKillsLabel + ": " + Math.Max(record.MostKills, 0).ToString(CultureInfo.InvariantCulture) + NewRecordSuffix(_runRecordUpdate.NewMostKills));
            target.Add(_summaryHighestCycleLabel + ": " + Math.Max(record.HighestNewGamePlusCycle, 0).ToString(CultureInfo.InvariantCulture) + NewRecordSuffix(_runRecordUpdate.NewHighestCycle));
        }

        AddWrappedSummaryLine(target, _localization.Get(summary.ClosingLineKey));
    }

    private string NewRecordSuffix(bool improved)
    {
        return improved ? " (" + _summaryNewRecordLabel + ")" : string.Empty;
    }

    private static string FormatRecordTime(float seconds)
    {
        return float.IsFinite(seconds) && seconds > 0f ? FormatPlayTime(seconds) : "--:--";
    }

    private string FormatKillsLine(RunSummary summary)
    {
        StringBuilder builder = new();
        builder.Append(_summaryKillsLabel);
        builder.Append(": ");
        builder.Append(Math.Max(summary.EnemiesSlain, 0).ToString(CultureInfo.InvariantCulture));
        IReadOnlyList<EnemyKillCount> kills = summary.KillsByEnemy;

        if (kills.Count == 0)
        {
            return builder.ToString();
        }

        List<EnemyKillCount> ranked = new(kills.Count);

        for (int i = 0; i < kills.Count; i++)
        {
            if (kills[i].Count > 0)
            {
                ranked.Add(kills[i]);
            }
        }

        if (ranked.Count == 0)
        {
            return builder.ToString();
        }

        ranked.Sort((left, right) => right.Count.CompareTo(left.Count));
        builder.Append(" (");
        int shown = Math.Min(ranked.Count, 3);

        for (int i = 0; i < shown; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            builder.Append(ranked[i].EnemyId);
            builder.Append(' ');
            builder.Append(ranked[i].Count.ToString(CultureInfo.InvariantCulture));
        }

        builder.Append(')');
        return builder.ToString();
    }

    private string FormatActiveVows(RunSummary summary)
    {
        if (!summary.HasActiveVows)
        {
            return _summaryVowsNoneLabel;
        }

        StringBuilder builder = new();

        for (int i = 0; i < summary.ActiveVows.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            string vowId = summary.ActiveVows[i];
            builder.Append(VowCatalog.TryGet(null, vowId, out VowDefinition vow)
                ? _localization.Get(vow.NameKey)
                : vowId);
        }

        return builder.ToString();
    }

    private string FormatZoneReached(string zoneId)
    {
        return string.IsNullOrWhiteSpace(zoneId) ? _summaryVowsNoneLabel : _localization.Get("zone." + zoneId);
    }

    private static void AddWrappedSummaryLine(List<string> target, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        const int maxWidth = 520;
        int lineStart = 0;
        int lastSpace = -1;

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == ' ')
            {
                lastSpace = i;
            }

            if (MeasureTextWidth(text.AsSpan(lineStart, i - lineStart + 1).ToString()) <= maxWidth || lastSpace <= lineStart)
            {
                continue;
            }

            target.Add(text.Substring(lineStart, lastSpace - lineStart));
            lineStart = lastSpace + 1;
        }

        if (lineStart < text.Length)
        {
            target.Add(text.Substring(lineStart));
        }
    }

    private void FormatVictoryLines()
    {
        _victoryCycleLine = _victoryCycleLabel + " " + GetRomanNumeral(_victoryCycle + 1);
        _victoryEnemiesLine = _victoryEnemiesLabel + ": " + _victoryEnemies.ToString(CultureInfo.InvariantCulture);
        _victoryParriesLine = _victoryParriesLabel + ": " + _victoryParries.ToString(CultureInfo.InvariantCulture);
        _victoryTimeLine = _victoryTimeLabel + ": " + FormatPlayTime(_victoryPlayTime);
        _victoryDeathsLine = _victoryDeathsLabel + ": " + _victoryDeaths.ToString(CultureInfo.InvariantCulture);
        _victoryDamageTakenLine = _victoryDamageTakenLabel + ": " + ((int)MathF.Round(_victoryDamageTaken)).ToString(CultureInfo.InvariantCulture);
        _victoryZoneTimesLine = _victoryZoneTimesLabel + ": " + _victoryZoneTimes;
        _victoryBranchesLine = _victoryBranchesLabel + ": " + _victoryBranches.ToString(CultureInfo.InvariantCulture);
        _victoryFlagsLine = _victoryFlagsLabel + ": " + _victoryFlags.ToString(CultureInfo.InvariantCulture);
    }

    private static string FormatPlayTime(float seconds)
    {
        int total = (int)MathF.Floor(MathF.Max(seconds, 0f));
        int minutes = total / 60;
        int remainder = total % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{minutes:00}:{remainder:00}");
    }

    /// <summary>Draws the wide bottom-center boss health bar when a boss is alive (T8.3).</summary>
    private void DrawBossBar(Point viewport)
    {
        int bossEntity = -1;
        ReadOnlySpan<int> bosses = _bosses.Entities;

        for (int i = 0; i < bosses.Length; i++)
        {
            int candidate = bosses[i];

            if (!_stats.Contains(candidate))
            {
                continue;
            }

            if (_stats.Get(candidate).CurrentHealth > 0f)
            {
                bossEntity = candidate;
                break;
            }
        }

        if (bossEntity < 0)
        {
            return;
        }

        BossComponent boss = _bosses.Get(bossEntity);
        StatsComponent stats = _stats.Get(bossEntity);
        int barWidth = ScaleUi(400);
        int barHeight = ScaleUi(18);
        int x = (viewport.X - barWidth) / 2;
        int y = viewport.Y - ScaleUi(72);
        Rectangle track = new(x, y, barWidth, barHeight);

        _spriteBatch.Draw(_pixel, track, _barTrackColor);

        float fraction = GetBarFraction(stats.CurrentHealth, stats.MaxHealth);
        Rectangle fill = GetBarFill(track, fraction);
        Color fillColor = boss.IsWeakPointExposed ? _lanternLitColor : _healthColor;
        _spriteBatch.Draw(_pixel, fill, fillColor);

        int notchX = x + (barWidth / 2);
        _spriteBatch.Draw(_pixel, new Rectangle(notchX, y, Math.Max(ScaleUi(2), 1), barHeight), _labelColor);

        if (boss.IsWeakPointExposed)
        {
            int textWidth = MeasureTextWidth(_bossWeakPointLabel);
            DrawText(_bossWeakPointLabel, (viewport.X - textWidth) / 2, y - LineHeight, _lanternLitColor);
        }
    }

    private void BeginUiBatch(out Point virtualViewport)
    {
        if (_viewportManager is not null)
        {
            // The HUD draws into the virtual backbuffer; the UI scale multiplier enlarges panels and fonts (T7.7).
            float multiplier = _viewportManager.UiScaleMultiplier;
            virtualViewport = _viewportManager.UiLayoutSize;
            Matrix uiTransform = multiplier == 1f ? Matrix.Identity : Matrix.CreateScale(multiplier, multiplier, 1f);
            _spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: uiTransform);
            return;
        }

        Viewport current = _graphicsDevice.Viewport;
        float scale = GetViewportScale(current.Width, current.Height);
        virtualViewport = GetVirtualViewportSize(current.Width, current.Height);
        Matrix transform = scale == 1f ? Matrix.Identity : Matrix.CreateScale(scale, scale, 1f);
        _spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: transform);
    }

    public void Dispose()
    {
        _localization.Changed -= OnLocalizationChanged;
        _legend?.Dispose();
        _onboarding?.Dispose();
        _events?.Unsubscribe(_inputDeviceHandler);
        _events?.Unsubscribe(_zoneHandler);
        _events?.Unsubscribe(_victoryHandler);
        _events?.Unsubscribe(_enemyWindupHandler);
        _events?.Unsubscribe(_parryHandler);
        _events?.Unsubscribe(_npcInteractedHandler);
        _events?.Unsubscribe(_campfireRestedHandler);
        _events?.Unsubscribe(_bossEncounterHandler);
        _spriteBatch.Dispose();
        _pixel.Dispose();
    }

    /// <summary>Re-resolves every cached HUD label in the active language (T7.3).</summary>
    private void RefreshStaticLabels()
    {
        _healthLabel = _localization.Get("hud.health");
        _staminaLabel = _localization.Get("hud.stamina");
        _dreadLabel = _localization.Get("hud.dread");
        _lanternLabel = _localization.Get("hud.lantern");
        _levelLabel = _localization.Get("hud.level");
        _questHeaderLabel = _localization.Get("hud.quest.header");
        _bossWeakPointLabel = _localization.Get("hud.boss.weakPoint");
        _questNoneLabel = _localization.Get("hud.quest.none");
        _questStateInProgressLabel = _localization.Get("hud.quest.state.inProgress");
        _questStateReadyLabel = _localization.Get("hud.quest.state.ready");
        _questStateCompletedLabel = _localization.Get("hud.quest.state.completed");
        _questStateLockedLabel = _localization.Get("hud.quest.state.locked");
        _questStateAvailableLabel = _localization.Get("hud.quest.state.available");
        _inventoryTitleLabel = _localization.Get("hud.inventory.title");
        _inventoryEmptyLabel = _localization.Get("hud.inventory.empty");
        _inventoryHintLabel = _localization.Get("hud.inventory.hint");
        _inventoryCloseLabel = _localization.Get("hud.inventory.close");
        _mainHandSlotLabel = _localization.Get("ui.equip.mainHand");
        _offHandSlotLabel = _localization.Get("ui.equip.offHand");
        _armorSlotLabel = _localization.Get("ui.equip.armor");
        _relicSlotLabel = _localization.Get("ui.equip.relic");
        _relicTitleLabel = _localization.Get("hud.relic.title");
        _relicNoneLabel = _localization.Get("hud.relic.none");
        _relicBlessingLabel = _localization.Get("hud.relic.blessing");
        _relicCurseLabel = _localization.Get("hud.relic.curse");
        _gameOverTitleLabel = _localization.Get("hud.gameOver.title");
        _gameOverXpLostLabel = _localization.Get("hud.gameOver.xpLost");
        _gameOverRespawnLabel = _localization.Get("hud.gameOver.respawn");
        _victoryTitleLabel = _localization.Get("ui.victory.title");
        _victoryCycleLabel = _localization.Get("ui.victory.cycle");
        _victoryEnemiesLabel = _localization.Get("ui.victory.enemiesSlain");
        _victoryParriesLabel = _localization.Get("ui.victory.parriesLanded");
        _victoryTimeLabel = _localization.Get("ui.victory.time");
        _victoryDeathsLabel = _localization.Get("ui.victory.deaths");
        _victoryDamageTakenLabel = _localization.Get("ui.victory.damageTaken");
        _victoryZoneTimesLabel = _localization.Get("ui.victory.zoneTimes");
        _victoryBranchesLabel = _localization.Get("ui.victory.questBranches");
        _victoryFlagsLabel = _localization.Get("ui.victory.worldFlags");
        _victoryActionNewGamePlusLabel = _localization.Get("ui.victory.action.newGamePlus");
        _victoryActionMenuLabel = _localization.Get("ui.victory.action.returnToMenu");
        _summaryTimeLabel = _localization.Get("ui.runSummary.time");
        _summaryKillsLabel = _localization.Get("ui.runSummary.kills");
        _summaryDamageDealtLabel = _localization.Get("ui.runSummary.damageDealt");
        _summaryDamageTakenLabel = _localization.Get("ui.runSummary.damageTaken");
        _summaryGoldLabel = _localization.Get("ui.runSummary.gold");
        _summaryVowsLabel = _localization.Get("ui.runSummary.vows");
        _summaryVowsNoneLabel = _localization.Get("ui.runSummary.vowsNone");
        _summaryCycleLabel = _localization.Get("ui.runSummary.cycle");
        _summaryZoneLabel = _localization.Get("ui.runSummary.zone");
        _summaryBestTimeLabel = _localization.Get("ui.runSummary.record.bestTime");
        _summaryMostKillsLabel = _localization.Get("ui.runSummary.record.mostKills");
        _summaryHighestCycleLabel = _localization.Get("ui.runSummary.record.highestCycle");
        _summaryNewRecordLabel = _localization.Get("ui.runSummary.record.new");

        if (_runSummary is not null)
        {
            RebuildRunSummaryLines();
        }

        if (_hasVictoryData && _victoryEndingTitle.Length > 0)
        {
            ResolveVictoryEnding();
        }
        _campfireRestedBannerLabel = _localization.Get("world.campfire.rested");

        if (_hasVictoryData)
        {
            FormatVictoryLines();
        }

        _relicLinesCached = false;
        RefreshRelicLinesIfNeeded();
    }

    /// <summary>
    /// Rewrites the relic lines only when the equipped relic changed, so drawing the inventory never builds strings
    /// on the frame path (AGENTS.md zero-allocation rule).
    /// </summary>
    private void RefreshRelicLinesIfNeeded()
    {
        int player = FindPlayer();
        string relicId = player >= 0 && _inventories.TryGet(player, out InventoryComponent inventory)
            && !string.IsNullOrWhiteSpace(inventory.EquippedRelicId)
                ? inventory.EquippedRelicId!
                : string.Empty;

        if (_relicLinesCached && string.Equals(_cachedRelicId, relicId, StringComparison.Ordinal))
        {
            return;
        }

        _relicLinesCached = true;
        _cachedRelicId = relicId;

        if (RelicCatalog.TryGet(null, relicId, out RelicDefinition relic))
        {
            _relicTitleLine = _relicTitleLabel + " " + _localization.Get(relic.NameKey);
            _relicBlessingLine = _relicBlessingLabel + " " + _localization.Get(relic.BlessingKey);
            _relicCurseLine = _relicCurseLabel + " " + _localization.Get(relic.CurseKey);
            return;
        }

        _relicTitleLine = _relicTitleLabel + " " + _relicNoneLabel;
        _relicBlessingLine = string.Empty;
        _relicCurseLine = string.Empty;
    }

    private void RefreshGearLabelsIfNeeded()
    {
        int player = FindPlayer();
        string mainHandId = string.Empty;
        string offHandId = string.Empty;
        string relicId = string.Empty;
        bool lanternLit = false;

        if (player >= 0)
        {
            if (_equipment.TryGet(player, out EquipmentComponent equipment))
            {
                mainHandId = equipment.MainHandItemId ?? string.Empty;
                offHandId = equipment.OffHandItemId ?? string.Empty;
            }

            if (_inventories.TryGet(player, out InventoryComponent inventory))
            {
                relicId = inventory.EquippedRelicId ?? string.Empty;
            }

            if (_stealth.TryGet(player, out StealthComponent stealth))
            {
                lanternLit = stealth.IsLanternLit;
            }
        }

        if (_gearLabelsCached
            && string.Equals(_cachedGearMainHandId, mainHandId, StringComparison.Ordinal)
            && string.Equals(_cachedGearOffHandId, offHandId, StringComparison.Ordinal)
            && string.Equals(_cachedGearRelicId, relicId, StringComparison.Ordinal)
            && _cachedGearLanternLit == lanternLit)
        {
            return;
        }

        _gearLabelsCached = true;
        _cachedGearMainHandId = mainHandId;
        _cachedGearOffHandId = offHandId;
        _cachedGearRelicId = relicId;
        _cachedGearLanternLit = lanternLit;

        _activeGearMainHandLabel = mainHandId.Length > 0 ? mainHandId : _localization.Get("ui.hud.lanternNotEquipped");
        // Off-hand label reflects lantern state.
        if (offHandId.Contains("Lantern", StringComparison.OrdinalIgnoreCase))
        {
            _activeGearOffHandLabel = lanternLit ? "[LIT]" : "[UNLIT]";
        }
        else if (offHandId.Length > 0)
        {
            _activeGearOffHandLabel = offHandId;
        }
        else
        {
            _activeGearOffHandLabel = _localization.Get("ui.hud.lanternNotEquipped");
        }

        _activeGearRelicLabel = relicId.Length > 0 ? relicId : string.Empty;
    }

    /// <summary>Refreshes the HUD labels and the legend after a language switch (T7.3).</summary>
    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        RefreshStaticLabels();
        _gearLabelsCached = false;
        RefreshGearLabelsIfNeeded();
        _legend.Refresh();

        if (_introCards.IsVisible && _introCards.TitleKey.Length > 0)
        {
            _introCards.RefreshText(
                _localization.Get(_introCards.TitleKey),
                _localization.Get(_introCards.SubtitleKey));
        }
    }

    /// <summary>
    /// Re-reads the lantern, zone and interactable state and refreshes the legend strings only when one of them
    /// really changed, so the frame path stays allocation free (T7.3).
    /// </summary>
    private void UpdateLegendState(InputDeviceType activeDevice)
    {
        int player = FindPlayer();
        bool isLanternLit = player >= 0 && _stealth.TryGet(player, out StealthComponent stealth) && stealth.IsLanternLit;

        // Without a player the camp rules apply, so a fresh run starts with a fully lit legend.
        bool isZoneSafe = player < 0 || (_zones.TryGet(player, out ZoneComponent zone) && zone.IsSafe);
        bool isInteractableInRange = player >= 0 && IsInteractableInRange(player);

        bool changed = _legend.SetDevice(activeDevice);
        changed |= _legend.SetLanternLit(isLanternLit);
        changed |= _legend.SetZoneSafe(isZoneSafe);
        changed |= _legend.SetInteractableInRange(isInteractableInRange);

        if (changed)
        {
            _legend.Refresh();
        }
    }

    /// <summary>True when an NPC, campfire or world drop is inside its own interact range of the player.</summary>
    private bool IsInteractableInRange(int player)
    {
        if (!_transforms.TryGet(player, out TransformComponent playerTransform))
        {
            return false;
        }

        Vector2 position = playerTransform.Position;
        ReadOnlySpan<int> npcs = _npcs.Entities;

        for (int i = 0; i < npcs.Length; i++)
        {
            if (_transforms.TryGet(npcs[i], out TransformComponent transform)
                && _npcs.TryGet(npcs[i], out NPCComponent npc)
                && IsWithinRange(position, transform.Position, npc.InteractRange))
            {
                return true;
            }
        }

        ReadOnlySpan<int> campfires = _campfires.Entities;

        for (int i = 0; i < campfires.Length; i++)
        {
            if (_transforms.TryGet(campfires[i], out TransformComponent transform)
                && _campfires.TryGet(campfires[i], out CampfireComponent campfire)
                && IsWithinRange(position, transform.Position, campfire.InteractRange))
            {
                return true;
            }
        }

        ReadOnlySpan<int> drops = _drops.Entities;

        for (int i = 0; i < drops.Length; i++)
        {
            if (_transforms.TryGet(drops[i], out TransformComponent transform)
                && _drops.TryGet(drops[i], out WorldDropComponent drop)
                && IsWithinRange(position, transform.Position, drop.PickupRadius * WorldDropComponent.InteractRadiusMultiplier))
            {
                return true;
            }
        }

        return false;
    }

    private void UpdateOnboarding(float dt, InputService input)
    {
        int player = FindPlayer();

        if (player >= 0 && _profiles.TryGet(player, out PlayerProfileComponent profile))
        {
            _onboarding.SetPlayerProfile(profile.PlayerName, profile.Gender);
        }

        bool isZoneSafe = player < 0 || (_zones.TryGet(player, out ZoneComponent zone) && zone.IsSafe);
        bool isCampfireInRange = player >= 0 && IsCampfireInRange(player);
        _onboarding.SetSuppressed(IsInventoryOpen || _guidanceSuppressed);
        _onboarding.Update(dt, input, isZoneSafe, isCampfireInRange);
    }

    private bool IsCampfireInRange(int player)
    {
        if (!_transforms.TryGet(player, out TransformComponent playerTransform))
        {
            return false;
        }

        Vector2 position = playerTransform.Position;
        ReadOnlySpan<int> campfires = _campfires.Entities;

        for (int i = 0; i < campfires.Length; i++)
        {
            if (_transforms.TryGet(campfires[i], out TransformComponent transform)
                && _campfires.TryGet(campfires[i], out CampfireComponent campfire)
                && IsWithinRange(position, transform.Position, campfire.InteractRange))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Draws the cached first-run hint panel at the top-center of the viewport (T11.4, T14.5), clear of the
    /// bottom-right control legend. Body text wraps to the panel width with <see cref="UiTextLayout"/>, so no string
    /// is built and nothing allocates.
    /// </summary>
    private void DrawOnboardingPrompt(Point virtualViewport)
    {
        if (IsInventoryOpen || !_onboarding.IsPromptVisible)
        {
            return;
        }

        string title = _onboarding.Title;
        ReadOnlySpan<string> lines = _onboarding.BodyLines;
        // Keep the centered prompt clear of the top-right quest tracker: the right edge must stay left of its panel.
        int trackerLeft = virtualViewport.X - Margin - ScaledQuestPanelWidth - ScaleUi(12);
        int centeredMax = 2 * (trackerLeft - (virtualViewport.X / 2));
        int maxPanelWidth = Math.Min(virtualViewport.X - (Margin * 2), centeredMax);
        maxPanelWidth = Math.Max(PanelPadding * 2, maxPanelWidth);
        int maxTextWidth = Math.Max(1, maxPanelWidth - (PanelPadding * 2));
        int contentWidth = Math.Min(MeasureTextWidth(title), maxTextWidth);

        for (int i = 0; i < lines.Length; i++)
        {
            contentWidth = Math.Max(contentWidth, Math.Min(MeasureTextWidth(lines[i]), maxTextWidth));
        }

        int panelWidth = contentWidth + (PanelPadding * 2);
        Span<TextLineSlice> titleLines = stackalloc TextLineSlice[8];
        int titleCount = UiTextLayout.WrapText(title, maxTextWidth, 1f, titleLines);
        titleCount = Math.Min(titleCount, titleLines.Length);
        int bodyCount = 0;

        for (int i = 0; i < lines.Length; i++)
        {
            bodyCount += UiTextLayout.WrapText(lines[i], maxTextWidth, 1f, Span<TextLineSlice>.Empty);
        }

        int panelHeight = (PanelPadding * 2) + ((titleCount + bodyCount + 1) * LineHeight) + ScaleUi(2);
        Rectangle panel = GetTutorialPromptBounds(virtualViewport, panelWidth, panelHeight);

        DrawPanel(panel);
        int y = panel.Y + PanelPadding;

        for (int i = 0; i < titleCount; i++)
        {
            TextLineSlice slice = titleLines[i];
            int x = panel.X + ((panel.Width - UiTextLayout.MeasureLineWidth(slice)) / 2);
            DrawOverlayText(_spriteBatch, _pixel, title, slice.Start, slice.Length, x, y, _onboardingTitleColor);
            y += LineHeight;
        }

        Span<TextLineSlice> bodyLines = stackalloc TextLineSlice[32];

        for (int i = 0; i < lines.Length; i++)
        {
            int count = UiTextLayout.WrapText(lines[i], maxTextWidth, 1f, bodyLines);
            int stored = Math.Min(count, bodyLines.Length);

            for (int j = 0; j < stored; j++)
            {
                TextLineSlice slice = bodyLines[j];
                int x = panel.X + ((panel.Width - UiTextLayout.MeasureLineWidth(slice)) / 2);
                DrawOverlayText(_spriteBatch, _pixel, lines[i], slice.Start, slice.Length, x, y, _labelColor);
                y += LineHeight;
            }
        }
    }

    private void OnEnemyAttackWindup(EnemyAttackWindupEvent evt)
    {
        _onboarding.NotifyEnemyTelegraph();
    }

    private void OnParrySuccess(ParrySuccessEvent evt)
    {
        int player = FindPlayer();

        if (player < 0 || evt.DefenderId == player)
        {
            _onboarding.NotifyParry();
        }
    }

    private void OnNpcInteracted(NpcInteractedEvent evt)
    {
        int player = FindPlayer();

        if (player < 0 || evt.PlayerId == player)
        {
            _onboarding.NotifyNpcInteracted();
        }
    }

    private void OnCampfireRested(CampfireRestedEvent evt)
    {
        int player = FindPlayer();

        if (player < 0 || evt.PlayerId == player)
        {
            _onboarding.NotifyCampfireRested();
            _campfireRestedBannerTimer = CampfireRestedBannerDuration;
        }
    }

    private void OnInputDeviceChanged(InputDeviceChangedEvent evt)
    {
        if (_legend.SetDevice(evt.NewDevice))
        {
            _legend.Refresh();
        }
    }

    private void OnLegendZoneChanged(ZoneChangedEvent evt)
    {
        // The zone id only changes the dimming, which UpdateLegendState applies; a refresh keeps the cached strings in step.
        _legend.Refresh();

        if (!string.IsNullOrWhiteSpace(evt.ZoneId))
        {
            _introCards.TryShowZone(
                evt.ZoneId,
                _localization.Get(IntroCardDirector.GetZoneTitleKey(evt.ZoneId)),
                _localization.Get(IntroCardDirector.GetZoneSubtitleKey(evt.ZoneId)));
        }
    }

    private void OnBossEncounterStarted(BossEncounterStartedEvent evt)
    {
        if (string.IsNullOrWhiteSpace(evt.BossNameKey))
        {
            return;
        }

        _introCards.TryShowBoss(
            evt.BossNameKey,
            _localization.Get(evt.BossNameKey),
            _localization.Get(IntroCardDirector.GetBossEpithetKey(evt.BossNameKey)));
    }

    /// <summary>Multiplies a cached color's opacity by a 0..1 card fade, without allocating (T26.7).</summary>
    public static Color WithAlpha(Color color, float alpha)
    {
        float clamped = alpha < 0f ? 0f : (alpha > 1f ? 1f : alpha);
        return new Color(color.R, color.G, color.B, (byte)MathF.Round(color.A * clamped));
    }

    /// <summary>
    /// Draws the active zone or boss intro card into the already-begun HUD batch (T26.7). Zone cards sit near the
    /// bottom edge, boss cards near the top; both use only the cached strings and built-in font, so the path allocates nothing.
    /// </summary>
    private void DrawIntroCard(Point viewport)
    {
        if (!_introCards.IsVisible)
        {
            return;
        }

        float alpha = _introCards.Alpha;

        if (alpha <= 0f)
        {
            return;
        }

        string title = _introCards.Title;
        string subtitle = _introCards.Subtitle;
        int contentWidth = Math.Max(MeasureTextWidth(title), MeasureTextWidth(subtitle));
        int width = contentWidth + (PanelPadding * 2);
        int height = (LineHeight * 2) + PanelPadding;
        Rectangle panel = _introCards.IsBossCard
            ? AnchorTopCenter(viewport.X, width, height, ScaleUi(96))
            : AnchorBottomCenter(viewport.X, viewport.Y, width, height, ScaleUi(132));

        _spriteBatch.Draw(_pixel, panel, WithAlpha(_panelColor, alpha));
        _spriteBatch.Draw(
            _pixel,
            new Rectangle(panel.X, panel.Y, panel.Width, BorderThickness),
            WithAlpha(_panelBorderColor, alpha));
        _spriteBatch.Draw(
            _pixel,
            new Rectangle(panel.X, panel.Bottom - BorderThickness, panel.Width, BorderThickness),
            WithAlpha(_panelBorderColor, alpha));

        int titleX = panel.X + ((panel.Width - MeasureTextWidth(title)) / 2);
        int subtitleX = panel.X + ((panel.Width - MeasureTextWidth(subtitle)) / 2);
        int textY = panel.Y + (PanelPadding / 2);
        DrawText(title, titleX, textY, WithAlpha(_labelColor, alpha));
        DrawText(subtitle, subtitleX, textY + LineHeight, WithAlpha(_hintColor, alpha));
    }

    /// <summary>
    /// Compact control legend pill-bar in the bottom-right corner: five rows of a bordered key badge and a muted
    /// action label, all from the cache, so no string is built here (T7.3).
    /// </summary>
    private void DrawControlLegend(Point virtualViewport)
    {
        if (!_legend.IsLegendVisible)
        {
            return;
        }

        ReadOnlySpan<string> badges = _legend.Badges;
        ReadOnlySpan<string> labels = _legend.Labels;
        int textHeight = ScaledGlyphHeight;
        int badgeHeight = textHeight + (LegendBadgeVerticalPadding * 2);
        int badgeTextWidth = 0;
        int labelTextWidth = 0;

        for (int i = 0; i < ControlLegendCache.SlotCount; i++)
        {
            badgeTextWidth = Math.Max(badgeTextWidth, MeasureTextWidth(badges[i]));
            labelTextWidth = Math.Max(labelTextWidth, MeasureTextWidth(labels[i]));
        }

        int rowCount = _legend.VisibleSlotCount;
        int badgeWidth = badgeTextWidth + (LegendBadgePadding * 2);
        int panelWidth = (PanelPadding * 2) + badgeWidth + LegendColumnGap + labelTextWidth;
        int panelHeight = (PanelPadding * 2) + (rowCount * badgeHeight)
            + ((rowCount - 1) * LegendRowGap);
        Rectangle panel = GetControlLegendBounds(virtualViewport, panelWidth, panelHeight, BottomRightBannerHeight);

        float alpha = _legend.Alpha;
        _spriteBatch.Draw(_pixel, panel, _legendBackingColor * alpha);
        DrawBorder(panel, BorderThickness, _legendBorderColor * alpha);

        int y = panel.Y + PanelPadding;

        for (int i = 0; i < rowCount; i++)
        {
            Rectangle badge = new(panel.X + PanelPadding, y, badgeWidth, badgeHeight);
            DrawBorder(badge, BorderThickness, _legendBadgeColor * alpha);

            int badgeTextX = badge.X + ((badgeWidth - MeasureTextWidth(badges[i])) / 2);
            DrawText(badges[i], badgeTextX, badge.Y + LegendBadgeVerticalPadding, _legendBadgeColor * alpha);

            DrawText(
                labels[i],
                badge.Right + LegendColumnGap,
                badge.Y + LegendBadgeVerticalPadding,
                _legendLabelColor * alpha);

            y += badgeHeight + LegendRowGap;
        }
    }

    /// <summary>Health, stamina and Dread bars plus the lantern indicator and the level/class line.</summary>
    private void DrawVitals(int player)
    {
        bool hasStats = _stats.TryGet(player, out StatsComponent stats);
        int labelOffsetX = ScaleUi(8);
        int labelOffsetY = -ScaleUi(1);

        int top = Margin;
        Rectangle healthBar = new(Margin, top, BarWidth, BarHeight);
        DrawBar(healthBar, hasStats ? GetBarFraction(stats.CurrentHealth, stats.MaxHealth) : 0f, _healthColor);
        DrawText(_healthLabel, healthBar.Right + labelOffsetX, top + labelOffsetY, _labelColor);

        int staminaTop = top + BarHeight + BarGap;
        Rectangle staminaBar = new(Margin, staminaTop, BarWidth, BarHeight);
        DrawBar(staminaBar, hasStats ? GetBarFraction(stats.CurrentStamina, stats.MaxStamina) : 0f, _staminaColor);
        DrawText(_staminaLabel, staminaBar.Right + labelOffsetX, staminaTop + labelOffsetY, _labelColor);

        int dreadTop = staminaTop + BarHeight + BarGap;
        Rectangle dreadBar = new(Margin, dreadTop, BarWidth, BarHeight);
        DreadThreshold threshold = hasStats ? StealthSystem.GetDreadThreshold(stats.CurrentDread) : DreadThreshold.Composed;
        Color dreadColor = GetDreadBarColor(threshold, _elapsedSeconds);
        if (_reduceFlashes)
        {
            dreadColor = DimColor(dreadColor, 0.5f);
        }

        DrawBar(dreadBar, hasStats ? GetBarFraction(stats.CurrentDread, StatsComponent.MaxDread) : 0f, dreadColor);
        DrawText(_dreadLabel, dreadBar.Right + labelOffsetX, dreadTop + labelOffsetY, _labelColor);

        // Thin amber oil gauge directly under the Dread bar (T6.4).
        int fuelTop = dreadTop + BarHeight + LanternFuelBarGap;
        Rectangle fuelBar = new(Margin, fuelTop, BarWidth, LanternFuelBarHeight);
        DrawBar(fuelBar, hasStats ? GetBarFraction(stats.LanternFuel, StatsComponent.MaxLanternFuel) : 0f, _lanternFuelColor);

        int lanternTop = fuelTop + LanternFuelBarHeight + BarGap;
        bool isLanternLit = _stealth.TryGet(player, out StealthComponent stealth) && stealth.IsLanternLit;
        Rectangle lanternIcon = new(Margin, lanternTop, LanternIconSize, LanternIconSize);
        _spriteBatch.Draw(_pixel, lanternIcon, GetLanternColor(isLanternLit));
        DrawBorder(lanternIcon, BorderThickness, _panelBorderColor);
        DrawText(_lanternLabel, lanternIcon.Right + labelOffsetX, lanternTop + labelOffsetY, _labelColor);

        // Level and localized class name sit under the bars.
        int levelTop = lanternTop + LanternIconSize + labelOffsetX;
        int x = Margin;
        x = DrawText(_levelLabel, x, levelTop, _hintColor);
        x = DrawNumber(hasStats ? stats.Level : 1, x + ScaleUi(6), levelTop, _labelColor);

        string classLabel = GetClassLabel(hasStats ? stats.ClassId : null);

        if (classLabel.Length > 0)
        {
            DrawText(classLabel, x + ScaleUi(12), levelTop, _labelColor);
        }
    }

    /// <summary>Active quest tracker panel in the top-right corner, with one line per objective.</summary>
    private void DrawQuestTracker(int virtualWidth)
    {
        IReadOnlyList<ActiveQuest> active = _quests.ActiveQuests;
        int questCount = Math.Min(active.Count, MaxTrackedQuests);
        int lineCount = 0;

        for (int i = 0; i < questCount; i++)
        {
            lineCount += 2 + active[i].Definition.Objectives.Count;
        }

        if (lineCount == 0)
        {
            lineCount = 1;
        }

        int panelHeight = (PanelPadding * 2) + (LineHeight * (lineCount + 1));
        Rectangle panel = AnchorTopRight(virtualWidth, ScaledQuestPanelWidth, panelHeight, Margin);

        DrawPanel(panel);
        DrawText(_questHeaderLabel, panel.X + PanelPadding, panel.Y + PanelPadding, _hintColor);

        if (_hasWayfinding)
        {
            float angle = MathF.Atan2(_wayfindingDirection.Y, _wayfindingDirection.X);
            Vector2 arrowCenter = new(panel.Right - PanelPadding - ScaleUi(10), panel.Y + PanelPadding + (LineHeight / 2));
            _spriteBatch.Draw(_pixel, arrowCenter, null, _hintColor, angle, new Vector2(0.5f, 0.5f), new Vector2(ScaleUi(14), ScaleUi(3)), SpriteEffects.None, 0f);
        }

        int y = panel.Y + PanelPadding + LineHeight;

        if (questCount == 0)
        {
            DrawText(_questNoneLabel, panel.X + PanelPadding, y, _labelColor);
            return;
        }

        for (int i = 0; i < questCount; i++)
        {
            ActiveQuest quest = active[i];
            IReadOnlyList<QuestObjectiveDefinition> objectives = quest.Definition.Objectives;

            DrawText(_localization.Get(quest.Definition.TitleKey), panel.X + PanelPadding, y, _labelColor);
            y += LineHeight;
            DrawText(GetQuestStateLabel(quest.State), panel.X + PanelPadding + ScaleUi(8), y, _hintColor);
            y += LineHeight;

            for (int j = 0; j < objectives.Count; j++)
            {
                QuestObjectiveDefinition objective = objectives[j];
                int x = DrawText(GetObjectiveLabel(objective), panel.X + PanelPadding + ScaleUi(8), y, _hintColor);
                x = DrawNumber(quest.GetObjectiveProgress(j), x + ScaleUi(6), y, _labelColor);
                x = DrawGlyph('/', x + ScaleUi(4), y, _hintColor);
                DrawNumber(objective.RequiredCount, x + ScaleUi(4), y, _labelColor);
                y += LineHeight;
            }
        }
    }

    /// <summary>Text-only inventory overlay: item rows, a highlighted selection and the equip/use hints.</summary>
    private void DrawActiveGearWidget(int player, Point viewport)
    {
        // Compact equipped-gear paperdoll anchored under the vitals bars (top-left).
        const int iconSize = 48;
        int x = Margin;
        int y = Margin + (BarHeight * 4) + (BarGap * 3) + (LanternIconSize * 2) + ScaleUi(12);

        int textX;
        Rectangle icon;

        // Main hand
        icon = new(x, y, iconSize, iconSize);
        DrawGearIcon(icon, _cachedGearMainHandId);
        textX = icon.Right + ScaleUi(6);
        DrawText(_mainHandSlotLabel, textX, y, _hintColor);
        DrawText(_cachedGearMainHandId.Length > 0 ? _cachedGearMainHandId : "-", textX, y + LineHeight, _labelColor);
        y += iconSize + ScaleUi(4);

        // Off hand
        icon = new(x, y, iconSize, iconSize);
        DrawGearIcon(icon, _cachedGearOffHandId);
        textX = icon.Right + ScaleUi(6);
        DrawText(_offHandSlotLabel, textX, y, _hintColor);
        DrawText(_activeGearOffHandLabel.Length > 0 ? _activeGearOffHandLabel : "-", textX, y + LineHeight, _labelColor);
        y += iconSize + ScaleUi(4);

        // Armor
        icon = new(x, y, iconSize, iconSize);
        DrawGearIcon(icon, GetArmorLabel(player));
        textX = icon.Right + ScaleUi(6);
        DrawText(_armorSlotLabel, textX, y, _hintColor);
        DrawText(GetArmorLabel(player), textX, y + LineHeight, _labelColor);
        y += iconSize + ScaleUi(4);

        // Relic
        icon = new(x, y, iconSize, iconSize);
        DrawGearIcon(icon, _cachedGearRelicId);
        textX = icon.Right + ScaleUi(6);
        DrawText(_relicSlotLabel, textX, y, _hintColor);
        DrawText(_activeGearRelicLabel.Length > 0 ? _activeGearRelicLabel : "-", textX, y + LineHeight, _labelColor);
        y += iconSize + ScaleUi(4);
    }

    private string GetArmorLabel(int player)
    {
        EquipmentComponent equipment = default;
        if (player >= 0 && _equipment.TryGet(player, out equipment) && !string.IsNullOrWhiteSpace(equipment.ArmorItemId))
        {
            return equipment.ArmorItemId;
        }

        return "-";
    }

    private void DrawGearIcon(Rectangle destination, string? itemId)
    {
        Texture2D? texture = null;
        string iconKey = EquipmentVisualRules.ResolveIconTextureKey(itemId);

        if (_getTexture is not null && iconKey.Length > 0)
        {
            texture = _getTexture(iconKey);
        }

        if (texture is not null)
        {
            _spriteBatch.Draw(texture, destination, Color.White);
            DrawBorder(destination, BorderThickness, _panelBorderColor);
            return;
        }

        _spriteBatch.Draw(_pixel, destination, _barTrackColor);
        DrawBorder(destination, BorderThickness, _panelBorderColor);
    }

    private void DrawInventory(int player, Point virtualViewport)
    {
        InventoryComponent? inventory = null;
        bool hasInventory = player >= 0 && _inventories.TryGet(player, out inventory);
        int itemCount = hasInventory && inventory is not null ? inventory.Items.Count : 0;
        int visibleRows = Math.Min(itemCount, MaxVisibleInventoryRows);
        int bodyRows = Math.Max(visibleRows, 1);

        int panelHeight = (PanelPadding * 3) + (LineHeight * (bodyRows + 7));
        Rectangle panel = AnchorCenter(virtualViewport.X, virtualViewport.Y, ScaledInventoryPanelWidth, panelHeight);

        DrawPanel(panel);
        DrawText(_inventoryTitleLabel, panel.X + PanelPadding, panel.Y + PanelPadding, _labelColor);

        int y = panel.Y + PanelPadding + LineHeight + ScaleUi(4);

        if (!hasInventory || itemCount == 0)
        {
            DrawText(_inventoryEmptyLabel, panel.X + PanelPadding, y, _hintColor);
        }
        else
        {
            SelectedInventorySlot = ClampSelection(SelectedInventorySlot, itemCount);
            int firstRow = GetFirstVisibleRow(SelectedInventorySlot, itemCount, MaxVisibleInventoryRows);

            for (int i = 0; i < visibleRows; i++)
            {
                int index = firstRow + i;
                InventorySlot slot = inventory!.Items[index];
                Rectangle row = new(panel.X + PanelPadding, y - ScaleUi(2), ScaledInventoryPanelWidth - (PanelPadding * 2), LineHeight);

                if (index == SelectedInventorySlot)
                {
                    _spriteBatch.Draw(_pixel, row, _selectionColor);
                }

                int iconSize = ScaleUi(16);
                Rectangle rowIcon = new(panel.X + PanelPadding + ScaleUi(2), y - ScaleUi(1), iconSize, iconSize);
                DrawGearIcon(rowIcon, slot.ItemId);
                int x = DrawText(GetItemLabel(slot.ItemId), rowIcon.Right + ScaleUi(6), y, _labelColor);

                EquipmentComponent equipment = default;
                bool hasEquipment = player >= 0 && _equipment.TryGet(player, out equipment);
                bool isEquipped = hasEquipment && IsEquipped(equipment, hasInventory ? inventory : null, slot.ItemId);
                if (isEquipped)
                {
                    DrawText(_localization.Get("ui.equip.equippedTag"), x + ScaleUi(8), y, _hintColor);
                }

                if (slot.Quantity > 1)
                {
                    x = DrawText("x", x + ScaleUi(8), y, _hintColor);
                    DrawNumber(slot.Quantity, x + ScaleUi(4), y, _labelColor);
                }

                y += LineHeight;
            }
        }

        y = panel.Bottom - PanelPadding - (LineHeight * 5);
        DrawRelicSlot(inventory, panel.X + PanelPadding, ref y);
        y = panel.Bottom - PanelPadding - (LineHeight * 2);
        DrawText(_inventoryHintLabel, panel.X + PanelPadding, y, _hintColor);
        DrawText(_inventoryCloseLabel, panel.X + PanelPadding, y + LineHeight, _hintColor);
    }

    /// <summary>Draws the dedicated cursed relic slot with its blessing and curse trade-off (T8.4).</summary>
    private void DrawRelicSlot(InventoryComponent? inventory, int x, ref int y)
    {
        string? relicId = inventory?.EquippedRelicId;

        if (RelicCatalog.TryGet(null, relicId, out _))
        {
            int iconSize = ScaleUi(24);
            DrawGearIcon(new Rectangle(x, y, iconSize, iconSize), relicId);
            int textX = x + iconSize + ScaleUi(6);
            DrawText(_relicTitleLine, textX, y, _labelColor);
            y += LineHeight;
            DrawText(_relicBlessingLine, textX, y, _labelColor);
            y += LineHeight;
            DrawText(_relicCurseLine, textX, y, _hintColor);
            y += LineHeight;
        }
        else
        {
            DrawText(_relicTitleLine, x, y, _hintColor);
            y += LineHeight * 3;
        }
    }

    /// <summary>
    /// First row drawn when the selection is outside the visible window; keeps the selected row on screen.
    /// </summary>
    public static int GetFirstVisibleRow(int selected, int count, int visibleRows)
    {
        if (count <= visibleRows || visibleRows <= 0)
        {
            return 0;
        }

        int clampedSelected = ClampSelection(selected, count);
        return Math.Clamp(clampedSelected - visibleRows + 1, 0, count - visibleRows);
    }

    private string GetClassLabel(string? classId)
    {
        string key = GetClassLocalizationKey(classId);

        if (key.Length > 0)
        {
            return _localization.Get(key);
        }

        return classId ?? string.Empty;
    }

    private string GetQuestStateLabel(QuestState state)
    {
        return state switch
        {
            QuestState.InProgress => _questStateInProgressLabel,
            QuestState.ReadyToTurnIn => _questStateReadyLabel,
            QuestState.Completed => _questStateCompletedLabel,
            QuestState.Locked => _questStateLockedLabel,
            _ => _questStateAvailableLabel,
        };
    }

    /// <summary>
    /// Direction toward the portal that leads to the current active quest's objective zone, or hidden when the
    /// player already stands in that zone (T11.5). Reads plain arrays and pools only, so it never allocates.
    /// </summary>
    private void UpdateWayfinding()
    {
        _hasWayfinding = false;

        if (_zoneArray.Length == 0)
        {
            return;
        }

        IReadOnlyList<ActiveQuest> active = _quests.ActiveQuests;

        if (active.Count == 0)
        {
            return;
        }

        int player = FindPlayer();

        if (player < 0 || !_transforms.TryGet(player, out TransformComponent transform) || !_players.TryGet(player, out _))
        {
            return;
        }

        string currentZoneId = _zones.TryGet(player, out ZoneComponent zoneComponent)
            ? zoneComponent.ZoneId
            : string.Empty;
        QuestDefinition definition = active[0].Definition;
        string targetZoneId = FindObjectiveZoneId(definition);

        if (targetZoneId.Length == 0 || string.Equals(targetZoneId, currentZoneId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        for (int i = 0; i < _zoneArray.Length; i++)
        {
            ZoneDefinition zone = _zoneArray[i];

            if (!string.Equals(zone.Id, currentZoneId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            for (int p = 0; p < zone.Portals.Count; p++)
            {
                ZonePortalDefinition portal = zone.Portals[p];
                bool direct = string.Equals(portal.TargetZoneId, targetZoneId, StringComparison.OrdinalIgnoreCase);

                if (!direct && !HasPortalToZone(portal.TargetZoneId, targetZoneId))
                {
                    continue;
                }

                Vector2 portalPosition = new(
                    (portal.TileX + 0.5f) * ZoneLoaderService.MapTileSize,
                    (portal.TileY + 0.5f) * ZoneLoaderService.MapTileSize);
                Vector2 delta = portalPosition - transform.Position;

                if (delta.LengthSquared() <= 0.0001f)
                {
                    return;
                }

                _wayfindingDirection = Vector2.Normalize(delta);
                _hasWayfinding = true;
                return;
            }

            return;
        }
    }

    private bool HasPortalToZone(string fromZoneId, string targetZoneId)
    {
        for (int i = 0; i < _zoneArray.Length; i++)
        {
            ZoneDefinition zone = _zoneArray[i];

            if (!string.Equals(zone.Id, fromZoneId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            for (int p = 0; p < zone.Portals.Count; p++)
            {
                if (string.Equals(zone.Portals[p].TargetZoneId, targetZoneId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private string FindObjectiveZoneId(QuestDefinition definition)
    {
        if (definition.Objectives.Count == 0)
        {
            return FindGiverZoneId(definition.Id);
        }

        QuestObjectiveDefinition objective = definition.Objectives[0];

        if (objective.Type == QuestObjectiveType.KillArchetype
            && Enum.TryParse(objective.TargetId, ignoreCase: true, out EnemyArchetype archetype))
        {
            string zoneId = FindZoneWithArchetype(archetype, string.Empty);

            if (zoneId.Length > 0)
            {
                return zoneId;
            }
        }
        else if (objective.Type == QuestObjectiveType.KillEnemy)
        {
            string zoneId = FindZoneWithEnemy(objective.TargetId);

            if (zoneId.Length > 0)
            {
                return zoneId;
            }
        }
        else if (objective.Type == QuestObjectiveType.CollectItem)
        {
            for (int i = 0; i < _zoneArray.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(_zoneArray[i].BossEnemyId))
                {
                    return _zoneArray[i].Id;
                }
            }
        }

        return FindGiverZoneId(definition.Id);
    }

    private string FindZoneWithArchetype(EnemyArchetype archetype, string currentZoneId)
    {
        for (int i = 0; i < _zoneArray.Length; i++)
        {
            ZoneDefinition zone = _zoneArray[i];

            if (zone.EnemyWeights.TryGetValue(archetype, out int weight) && weight > 0
                && !string.Equals(zone.Id, currentZoneId, StringComparison.OrdinalIgnoreCase))
            {
                return zone.Id;
            }
        }

        return string.Empty;
    }

    private string FindZoneWithEnemy(string enemyId)
    {
        for (int i = 0; i < _zoneArray.Length; i++)
        {
            if (string.Equals(_zoneArray[i].BossEnemyId, enemyId, StringComparison.OrdinalIgnoreCase))
            {
                return _zoneArray[i].Id;
            }
        }

        return string.Empty;
    }

    private string FindGiverZoneId(string questId)
    {
        for (int i = 0; i < _zoneArray.Length; i++)
        {
            ZoneDefinition zone = _zoneArray[i];

            for (int n = 0; n < zone.Npcs.Count; n++)
            {
                string chainId = zone.Npcs[n].QuestId;

                for (int depth = 0; depth < 16 && !string.IsNullOrWhiteSpace(chainId); depth++)
                {
                    if (string.Equals(chainId, questId, StringComparison.OrdinalIgnoreCase))
                    {
                        return zone.Id;
                    }

                    chainId = _quests.GetFollowingQuestId(chainId);
                }
            }
        }

        return string.Empty;
    }

    private string GetObjectiveLabel(QuestObjectiveDefinition objective)
    {
        string key = GetObjectiveTargetKey(objective.TargetId);

        if (key.Length > 0)
        {
            return _localization.Get(key);
        }

        if (_items.TryGetValue(objective.TargetId, out ItemDefinition? item))
        {
            return _localization.Get(item.NameKey);
        }

        return objective.TargetId;
    }

    private string GetItemLabel(string itemId)
    {
        return _items.TryGetValue(itemId, out ItemDefinition? item)
            ? _localization.Get(item.NameKey)
            : itemId;
    }

    private bool GetSelectedInventory(out InventoryComponent? inventory)
    {
        inventory = null;
        int player = FindPlayer();

        return player >= 0 && _inventories.TryGet(player, out inventory);
    }

    /// <summary>First player entity, or <c>-1</c> when the run did not start yet.</summary>
    private int FindPlayer()
    {
        ReadOnlySpan<int> players = _players.Entities;
        return players.Length > 0 ? players[0] : -1;
    }

    private void DrawBar(Rectangle bar, float fraction, Color color)
    {
        _spriteBatch.Draw(_pixel, bar, _barTrackColor);
        _spriteBatch.Draw(_pixel, GetBarFill(bar, fraction), color);
        DrawBorder(bar, BorderThickness, _panelBorderColor);
    }

    private Color GetVeilColor()
    {
        return _reduceFlashes ? DimColor(_gameOverVeilColor, 0.5f) : _gameOverVeilColor;
    }

    private static Color DimColor(Color color, float factor)
    {
        float clamped = float.IsFinite(factor) ? Math.Clamp(factor, 0f, 1f) : 1f;
        return new Color(color.R, color.G, color.B, (byte)MathF.Round(color.A * clamped));
    }

    private void DrawPanel(Rectangle panel)
    {
        _spriteBatch.Draw(_pixel, panel, _panelColor);
        DrawBorder(panel, BorderThickness, _panelBorderColor);
    }

    private void DrawBorder(Rectangle box, int thickness, Color color)
    {
        _spriteBatch.Draw(_pixel, new Rectangle(box.Left, box.Top, box.Width, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(box.Left, box.Bottom - thickness, box.Width, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(box.Left, box.Top, thickness, box.Height), color);
        _spriteBatch.Draw(_pixel, new Rectangle(box.Right - thickness, box.Top, thickness, box.Height), color);
    }

    /// <summary>Draws a text run and returns the x coordinate just past its last glyph.</summary>
    private int DrawText(string? text, int x, int y, Color color)
    {
        if (string.IsNullOrEmpty(text))
        {
            return x;
        }

        for (int i = 0; i < text.Length; i++)
        {
            DrawGlyph(text[i], x, y, color);
            x += GlyphAdvance;
        }

        return x - GlyphTrailing;
    }

    /// <summary>Draws a signed integer without allocating a string.</summary>
    private int DrawNumber(int value, int x, int y, Color color)
    {
        Span<char> digits = stackalloc char[12];

        if (!value.TryFormat(digits, out int written, default, CultureInfo.InvariantCulture))
        {
            return x;
        }

        for (int i = 0; i < written; i++)
        {
            DrawGlyph(digits[i], x, y, color);
            x += GlyphAdvance;
        }

        return x - GlyphTrailing;
    }

    private int DrawGlyph(char glyph, int x, int y, Color color)
    {
        if (!_glyphs.TryGetValue(NormalizeGlyph(glyph), out string[]? rows))
        {
            return x;
        }

        for (int row = 0; row < GlyphHeight; row++)
        {
            string bits = rows[row];

            for (int column = 0; column < GlyphWidth; column++)
            {
                if (bits[column] != '#')
                {
                    continue;
                }

                int left = x + (int)MathF.Round(column * TextScale * _uiTextScale);
                int right = x + (int)MathF.Round((column + 1) * TextScale * _uiTextScale);
                int top = y + (int)MathF.Round(row * TextScale * _uiTextScale);
                int bottom = y + (int)MathF.Round((row + 1) * TextScale * _uiTextScale);
                _spriteBatch.Draw(
                    _pixel,
                    new Rectangle(left, top, Math.Max(right - left, 1), Math.Max(bottom - top, 1)),
                    color);
            }
        }

        return x + GlyphAdvance;
    }

    /// <summary>Returns whether the bitmap font has a dedicated or case-folded glyph for <paramref name="glyph"/>.</summary>
    public static bool HasGlyph(char glyph)
    {
        return _glyphs.ContainsKey(char.ToUpperInvariant(glyph));
    }

    /// <summary>
    /// Maps a character to the uppercase font cell. Lowercase letters share the uppercase glyph and any diacritic
    /// without a dedicated glyph folds to its base letter. Unknown characters become '?'.
    /// </summary>
    private static char NormalizeGlyph(char glyph)
    {
        char upper = char.ToUpperInvariant(glyph);

        if (_glyphs.ContainsKey(upper))
        {
            return upper;
        }

        return upper switch
        {
            'Ą' => 'A',
            'Ć' => 'C',
            'Ę' => 'E',
            'Ł' => 'L',
            'Ń' => 'N',
            'Ó' => 'O',
            'Ś' => 'S',
            'Ź' or 'Ż' => 'Z',
            _ => _glyphs.ContainsKey(upper) ? upper : '?',
        };
    }

    private static Dictionary<char, string[]> CreateGlyphs()
    {
        Dictionary<char, string[]> glyphs = new(64);
        Add(glyphs, ' ', ".....", ".....", ".....", ".....", ".....", ".....", ".....");
        Add(glyphs, 'A', ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
        Add(glyphs, 'B', "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####.");
        Add(glyphs, 'C', ".###.", "#...#", "#....", "#....", "#....", "#...#", ".###.");
        Add(glyphs, 'D', "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####.");
        Add(glyphs, 'E', "#####", "#....", "#....", "####.", "#....", "#....", "#####");
        Add(glyphs, 'F', "#####", "#....", "#....", "####.", "#....", "#....", "#....");
        Add(glyphs, 'G', ".###.", "#...#", "#....", "#.###", "#...#", "#...#", ".####");
        Add(glyphs, 'H', "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
        Add(glyphs, 'I', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####");
        Add(glyphs, 'J', "..###", "...#.", "...#.", "...#.", "...#.", "#..#.", ".##..");
        Add(glyphs, 'K', "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#");
        Add(glyphs, 'L', "#....", "#....", "#....", "#....", "#....", "#....", "#####");
        Add(glyphs, 'M', "#...#", "##.##", "#.#.#", "#.#.#", "#...#", "#...#", "#...#");
        Add(glyphs, 'N', "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#");
        Add(glyphs, 'O', ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
        Add(glyphs, 'P', "####.", "#...#", "#...#", "####.", "#....", "#....", "#....");
        Add(glyphs, 'Q', ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#");
        Add(glyphs, 'R', "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#");
        Add(glyphs, 'S', ".####", "#....", "#....", ".###.", "....#", "....#", "####.");
        Add(glyphs, 'T', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#..");
        Add(glyphs, 'U', "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
        Add(glyphs, 'V', "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#..");
        Add(glyphs, 'W', "#...#", "#...#", "#...#", "#.#.#", "#.#.#", "##.##", "#...#");
        Add(glyphs, 'X', "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#");
        Add(glyphs, 'Y', "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#..");
        Add(glyphs, 'Z', "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####");
        Add(glyphs, '0', ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###.");
        Add(glyphs, '1', "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###.");
        Add(glyphs, '2', ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####");
        Add(glyphs, '3', "####.", "....#", "....#", ".###.", "....#", "....#", "####.");
        Add(glyphs, '4', "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#.");
        Add(glyphs, '5', "#####", "#....", "#....", "####.", "....#", "....#", "####.");
        Add(glyphs, '6', ".###.", "#....", "#....", "####.", "#...#", "#...#", ".###.");
        Add(glyphs, '7', "#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#...");
        Add(glyphs, '8', ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###.");
        Add(glyphs, '9', ".###.", "#...#", "#...#", ".####", "....#", "....#", ".###.");
        Add(glyphs, '.', ".....", ".....", ".....", ".....", ".....", ".##..", ".##..");
        Add(glyphs, ',', ".....", ".....", ".....", ".....", ".##..", "..#..", ".#...");
        Add(glyphs, ':', ".....", ".##..", ".##..", ".....", ".##..", ".##..", ".....");
        Add(glyphs, '/', "....#", "...#.", "...#.", "..#..", ".#...", ".#...", "#....");
        Add(glyphs, '-', ".....", ".....", ".....", "#####", ".....", ".....", ".....");
        Add(glyphs, '+', ".....", "..#..", "..#..", "#####", "..#..", "..#..", ".....");
        Add(glyphs, '!', "..#..", "..#..", "..#..", "..#..", "..#..", ".....", "..#..");
        Add(glyphs, '?', ".###.", "#...#", "....#", "...#.", "..#..", ".....", "..#..");
        Add(glyphs, '\'', "..#..", "..#..", ".....", ".....", ".....", ".....", ".....");
        Add(glyphs, '(', "...#.", "..#..", ".#...", ".#...", ".#...", "..#..", "...#.");
        Add(glyphs, ')', ".#...", "..#..", "...#.", "...#.", "...#.", "..#..", ".#...");
        Add(glyphs, '%', "##..#", "##.#.", "...#.", "..#..", ".#...", ".#.##", "#..##");
        Add(glyphs, '*', ".....", "#.#.#", ".###.", "#####", ".###.", "#.#.#", ".....");
        Add(glyphs, '_', ".....", ".....", ".....", ".....", ".....", ".....", "#####");
        Add(glyphs, '|', "..#..", "..#..", "..#..", "..#..", "..#..", "..#..", "..#..");
        Add(glyphs, '=', ".....", ".....", "#####", ".....", "#####", ".....", ".....");
        Add(glyphs, '<', "...#.", "..#..", ".#...", "#....", ".#...", "..#..", "...#.");
        Add(glyphs, '>', ".#...", "..#..", "...#.", "....#", "...#.", "..#..", ".#...");
        Add(glyphs, '[', ".##..", ".#...", ".#...", ".#...", ".#...", ".#...", ".##..");
        Add(glyphs, ']', ".##..", "..#..", "..#..", "..#..", "..#..", "..#..", ".##..");
        Add(glyphs, ';', ".....", "..#..", "..#..", ".....", ".##..", "..#..", ".#...");
        Add(glyphs, '{', "...#.", "..#..", "..#..", ".#...", "..#..", "..#..", "...#.");
        Add(glyphs, '}', ".#...", "..#..", "..#..", "...#.", "..#..", "..#..", ".#...");
        Add(glyphs, 'Ą', ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "..#..");
        Add(glyphs, 'Ć', "...#.", ".###.", "#...#", "#....", "#....", "#...#", ".###.");
        Add(glyphs, 'Ę', "#####", "#....", "####.", "#....", "#....", "#####", "..#..");
        Add(glyphs, 'Ł', "#....", "#..#.", "#.#..", "##...", "#....", "#....", "#####");
        Add(glyphs, 'Ń', "...#.", "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#");
        Add(glyphs, 'Ó', "...#.", ".###.", "#...#", "#...#", "#...#", "#...#", ".###.");
        Add(glyphs, 'Ś', "...#.", ".####", "#....", ".###.", "....#", "....#", "####.");
        Add(glyphs, 'Ź', "...#.", "#####", "....#", "...#.", "..#..", ".#...", "#####");
        Add(glyphs, 'Ż', "..#..", "#####", "....#", "...#.", "..#..", ".#...", "#####");
        Add(glyphs, 'ą', glyphs['Ą']);
        Add(glyphs, 'ć', glyphs['Ć']);
        Add(glyphs, 'ę', glyphs['Ę']);
        Add(glyphs, 'ł', glyphs['Ł']);
        Add(glyphs, 'ń', glyphs['Ń']);
        Add(glyphs, 'ó', glyphs['Ó']);
        Add(glyphs, 'ś', glyphs['Ś']);
        Add(glyphs, 'ź', glyphs['Ź']);
        Add(glyphs, 'ż', glyphs['Ż']);
        return glyphs;
    }

    private static void Add(Dictionary<char, string[]> glyphs, char glyph, params string[] rows)
    {
        glyphs[glyph] = rows;
    }
}
