using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.UI;

namespace Vaelmoor;

/// <summary>
/// Root MonoGame application. Builds the world in the deterministic AGENTS.md order through
/// <see cref="GameplaySystemPipeline"/> (Input -> AI -> Boss -> Stealth -> Hallucination -> ActionState -> Movement ->
/// Collision -> WorldProp -> Combat -> Defense -> Projectiles -> Loot -> Progression -> RunTelemetry -> Campfire ->
/// Interaction -> ZoneTransition -> PlayerDeath -> Animation -> FloatingText -> Cleanup), loads
/// the data-driven zones and routes update and draw through <see cref="GameStateManager"/>: class picker, gameplay, pause,
/// plus the F1 debug overlay. The player entity is built from the picked class in <c>classes.json</c> and owns the
/// inventory that <see cref="LootSystem"/> fills from the data-driven drop tables. <see cref="ZoneTransitionService"/>
/// owns the active zone, its walls, enemies, NPCs, campfires and portals, so no zone content is hardcoded here.
/// </summary>
public sealed class VaelmoorGame : Game, IGameStateRouter
{
    private const float PlayerSpeed = 180f;

    private const int PlayerColliderWidth = 28;
    private const int PlayerColliderHeight = 22;

    private const string LocalizationFolderName = "Localization";

    /// <summary>Zone a new game starts in; the entry point comes from <c>zones.json</c>.</summary>
    private const string StartZoneId = "VaelmoorCamp";

    /// <summary>Entry tag used when a zone is loaded without a specific arrival point.</summary>
    private const string DefaultEntryTag = "default";

    /// <summary>Ambient loop that backs the main menu campfire diorama (T10.3).</summary>
    private const string MainMenuAmbientKey = "ambient_camp";

    private static readonly Color _backgroundColor = new(18, 16, 22);

    private readonly GraphicsDeviceManager _graphics;
    private readonly GameSettings _settings;
    private readonly bool _hasSavedSettings;

    private ViewportManager _viewportManager = null!;
    private World _world = null!;
    private InputService _input = null!;
    private Camera2D _camera = null!;
    private RenderSystem _renderer = null!;
    private DebugRenderSystem _debugRenderer = null!;
    private GameStateManager _states = null!;
    private EntityCleanupSystem _cleanup = null!;
    private CampfireSystem _campfire = null!;
    private PlayerDeathSystem _death = null!;
    private LootSystem _loot = null!;
    private ProgressionSystem _progression = null!;
    private QuestService _quests = null!;
    private BestiaryService _bestiary = null!;
    private InventoryService _inventory = null!;
    private ShopService _shopService = null!;
    private ShrineService _shrines = null!;
    private ShopOverlay _shopOverlay = null!;
    private DialogueRenderer _dialogueRenderer = null!;
    private InteractionSystem _interaction = null!;
    private TrialOfAshService _trialOfAsh = null!;
    private CampTrainingService _campTraining = null!;
    private BestiaryOverlay _bestiaryOverlay = null!;
    private JournalOverlay _journalOverlay = null!;
    private SaveService _save = null!;
    private SettingsService _settingsService = null!;
    private AssistRuntime _assistRuntime = null!;
    private MainMenuOverlay _mainMenu = null!;
    private PauseMenuOverlay _pauseMenu = null!;
    private GameState _lastRoutedState = GameState.MainMenu;
    private RunTelemetry _telemetry = null!;
    private ZoneEcologyService _ecology = null!;
    private ZoneSetPieceService _setPieces = null!;
    private ZoneTransitionService _zoneTransitions = null!;
    private WorldPropSystem _worldProps = null!;
    private LocalizationService _localization = null!;
    private AssetManager _assets = null!;
    private AudioService _audio = null!;
    private HudRenderer _hud = null!;
    private FloatingTextSystem _floatingText = null!;
    private SpriteBatch _ui = null!;
    private Texture2D _pixel = null!;

    private IReadOnlyDictionary<string, ClassDefinition> _classes = new Dictionary<string, ClassDefinition>();
    private IReadOnlyDictionary<string, EnemyDefinition> _enemies = new Dictionary<string, EnemyDefinition>();
    private IReadOnlyDictionary<string, ZoneDefinition> _zones = new Dictionary<string, ZoneDefinition>();
    private IReadOnlyDictionary<string, DropTableDefinition> _dropTables = new Dictionary<string, DropTableDefinition>();
    private IReadOnlyDictionary<string, QuestDefinition> _questDefinitions = new Dictionary<string, QuestDefinition>();
    private IReadOnlyDictionary<string, ItemDefinition> _items = new Dictionary<string, ItemDefinition>();
    private IReadOnlyDictionary<string, ShopDefinition> _shops = new Dictionary<string, ShopDefinition>();
    private SkillCatalog _skills = SkillCatalog.Empty;
    private VowRunState _vows = new();

    // True when the next spawned player starts a brand-new snapshot whose stats do not carry the vow effects yet
    // (fresh run or an Ashen Pilgrimage start). A continued save already stores them in its stat block (T22.1).
    private bool _pendingApplyVows;

    // The player entity is created on the first Playing frame, once the class picker decided the class.
    private PlayerClass? _spawnedClass;

    // Snapshot loaded from the save slot and applied once the continued player exists (T5.3).
    private SaveData? _pendingSave;

    // Zone of the last rested campfire, stored in every save.
    private string _lastCampfireZoneId = StartZoneId;

    // Set when the active zone must be reloaded on the next Playing frame, for example after returning to the menu
    // or continuing a save whose Ashen Pilgrimage cycle differs from the zone loaded at boot (T8.5).
    private bool _zoneReloadRequired;

    /// <summary>Room kept free for the window title bar and the desktop taskbar, so the bottom HUD row stays on screen.</summary>
    private const int DisplayHeightAllowance = 100;

    public VaelmoorGame()
    {
        _hasSavedSettings = File.Exists(SettingsFilePath);
        _settings = GameSettings.Load(SettingsFilePath);
        Point resolution = _settings.Resolution;
        Point window = _settings.DisplayMode == Models.DisplayMode.Windowed
            ? GetInitialWindowSize(resolution.X, resolution.Y)
            : resolution;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = window.X,
            PreferredBackBufferHeight = window.Y,
            SynchronizeWithVerticalRetrace = _settings.VSyncEnabled,
        };

        // Keep the camera viewport in step with the back buffer so a resized window recentres the world
        // instead of drawing through a stale 1920x1080 view (T7.1 responsive anchoring).
        Window.ClientSizeChanged += OnClientSizeChanged;

        Content.RootDirectory = "Content";
        IsMouseVisible = true;
    }

    /// <summary>
    /// Window size at startup: the 1080p reference size, shrunk when it would not fit the active display
    /// (including room for the title bar and taskbar). A non-positive display size keeps the desired size.
    /// </summary>
    public static Point GetInitialWindowSize(int desiredWidth, int desiredHeight)
    {
        Microsoft.Xna.Framework.Graphics.DisplayMode? mode = GraphicsAdapter.DefaultAdapter?.CurrentDisplayMode;
        return FitToDisplay(desiredWidth, desiredHeight, mode?.Width ?? 0, mode?.Height ?? 0);
    }

    /// <summary>Clamps a desired window client size to a display, keeping room for the title bar and taskbar.</summary>
    public static Point FitToDisplay(int desiredWidth, int desiredHeight, int displayWidth, int displayHeight)
    {
        if (desiredWidth <= 0 || desiredHeight <= 0)
        {
            return new Point(Math.Max(desiredWidth, 1), Math.Max(desiredHeight, 1));
        }

        int width = displayWidth > 0 ? Math.Min(desiredWidth, displayWidth) : desiredWidth;
        int height = displayHeight > DisplayHeightAllowance
            ? Math.Min(desiredHeight, displayHeight - DisplayHeightAllowance)
            : desiredHeight;

        return new Point(width, height);
    }

    /// <summary>Path of the persisted settings file under <c>LocalApplicationData/Vaelmoor/settings.json</c> (T8.6).</summary>
    public static string SettingsFilePath => SettingsService.GetDefaultSettingsPath();

    protected override void LoadContent()
    {
        ApplyDisplaySettings();
        Point clientSize = GetWindowClientSize();
        float initialUiScale = _hasSavedSettings
            ? _settings.UiScaleMultiplier
            : ViewportManager.DefaultUiScaleMultiplier(clientSize.X, clientSize.Y);

        if (!_hasSavedSettings)
        {
            _settings.UiScaleMultiplier = initialUiScale;
        }

        _viewportManager = new ViewportManager(GraphicsDevice, clientSize.X, clientSize.Y)
        {
            UiScaleMultiplier = initialUiScale,
        };
        _world = new World();
        _input = new InputService(_world.Events);
        _camera = new Camera2D(_viewportManager.VirtualWidth, _viewportManager.VirtualHeight);

        _classes = DataLoader.LoadClasses(Warn);
        _enemies = DataLoader.LoadEnemies(Warn);
        _zones = ZoneLoaderService.LoadZones(Warn);
        _dropTables = DropTableLoader.LoadDropTables(Warn);
        _questDefinitions = QuestLoader.LoadQuests(Warn);
        _skills = SkillLoader.LoadSkills(Warn);
        _items = ItemLoader.LoadItems(Warn);
        _shops = ShopService.LoadShops(Warn);
        _vows = new VowRunState(VowLoader.LoadVows(Warn));
        _localization = LocalizationService.Load(
            Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, LocalizationFolderName),
            _settings.LanguageCode,
            warningSink: Warn);

        // Raw art and audio drop straight into Content/Raw; the manifest maps the logical keys to the files.
        AssetManifest manifest = AssetManifest.LoadFromDirectory(
            Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, AssetManifest.AssetsFolderName),
            Warn);
        _assets = new AssetManager(manifest, AssetManager.GetDefaultRawContentDirectory(), GraphicsDevice, Warn);

        _quests = new QuestService(_world.Entities, _world.Events, _questDefinitions, _enemies);
        _ecology = new ZoneEcologyService(_world.Entities, _zones, _world.Events, _quests);

        // The zone service owns every wall, enemy, NPC, campfire and portal; VaelmoorGame only starts the first zone.
        _zoneTransitions = new ZoneTransitionService(
            _world.Entities,
            _world.Events,
            _zones,
            _enemies,
            ZoneTransitionService.CreatePngLayoutLoader(GraphicsDevice, Warn),
            Warn,
            _quests,
            _ecology);

        if (!_zoneTransitions.LoadZone(StartZoneId, DefaultEntryTag, EntityManager.InvalidEntity))
        {
            Warn($"The start zone '{StartZoneId}' could not be loaded; the player starts in an empty world.");
        }

        FocusMainMenuCamera();

        _bestiary = new BestiaryService(_world.Entities, _world.Events);
        _loot = new LootSystem(_world.Entities, _world.Events, _enemies, _dropTables, _input, items: _items);
        _progression = new ProgressionSystem(_world.Entities, _world.Events, _enemies, _skills);
        _shrines = new ShrineService(_world.Entities, _world.Events, _zones, _progression, _items);
        _inventory = new InventoryService(_world.Entities, _items, RelicCatalog.Default, _world.Events);
        _shopService = new ShopService(_world.Entities, _world.Events, _shops, _items, _quests);
        _telemetry = new RunTelemetry(_world.Entities, _world.Events, _quests);
        _worldProps = new WorldPropSystem(_world.Entities, _world.Events, _input, _bestiary);
        _setPieces = new ZoneSetPieceService(
            _world.Entities,
            _zones,
            _enemies,
            _items,
            _world.Events,
            _input,
            _quests,
            Warn);
        _campfire = new CampfireSystem(_world.Entities, _world.Events, _input);
        _death = new PlayerDeathSystem(_world.Entities, _world.Events, _input);
        _trialOfAsh = new TrialOfAshService(_world.Entities, _world.Events, _enemies, _zoneTransitions, _quests);
        _campTraining = new CampTrainingService(_world.Entities, _world.Events, _enemies, _zoneTransitions);
        _save = new SaveService(
            _world.Entities,
            _quests,
            _inventory,
            warningSink: Warn,
            worldProps: _worldProps,
            bestiary: _bestiary,
            telemetry: _telemetry,
            events: _world.Events,
            ecology: _ecology,
            shrines: _shrines);

        _assistRuntime = new AssistRuntime(DataLoader.CombatDefaults);

        // Deterministic order lives in one shared pipeline: Input (polled in Update) -> AI -> Boss -> Stealth ->
        // Hallucination -> ActionState -> Movement -> Collision -> WorldProp -> Combat -> Defense -> Projectiles ->
        // Loot -> Progression -> RunTelemetry -> Campfire -> Interaction -> ZoneTransition -> PlayerDeath ->
        // Animation -> FloatingText -> Cleanup.
        GameplayPipelineResult pipeline = GameplaySystemPipeline.Register(
            _world,
            _input,
            _camera,
            _items,
            _enemies,
            _dropTables,
            _skills,
            _bestiary,
            _quests,
            _progression,
            _worldProps,
            _loot,
            _telemetry,
            _campfire,
            _zoneTransitions,
            _death,
            GraphicsDevice,
            _localization,
            _trialOfAsh,
            setPieces: _setPieces,
            assist: _assistRuntime,
            shrines: _shrines,
            campTraining: _campTraining);
        _floatingText = pipeline.FloatingText;
        _cleanup = pipeline.Cleanup;
        _interaction = pipeline.Interaction;

        // Campfire hub side effects stay event-driven: the zone reload, respawn and save system subscribe.
        _world.Events.Subscribe<CampfireRestedEvent>(OnCampfireRested);
        _world.Events.Subscribe<PlayerDiedEvent>(OnPlayerDied);
        _world.Events.Subscribe<PlayerRespawnedEvent>(OnPlayerRespawned);
        _world.Events.Subscribe<AutoSaveRequestedEvent>(OnAutoSaveRequested);
        _world.Events.Subscribe<QuestCompletedEvent>(OnQuestCompleted);
        _world.Events.Subscribe<ShopOpenRequestedEvent>(OnShopRequested);
        _world.Events.Subscribe<CampaignVictoryEvent>(OnCampaignVictory);

        _hud = new HudRenderer(_world.Entities, GraphicsDevice, _localization, _items, _inventory, _quests, _world.Events, _viewportManager, _zones, _assets.GetTexture);
        _hud.Onboarding.AttachDialogue(_interaction.Dialogue);
        _renderer = new RenderSystem(_world.Entities, GraphicsDevice, _camera, _assets.GetTexture, events: _world.Events, localization: _localization, input: _input)
        {
            FloorLayer = _zoneTransitions.ActiveFloorLayer,
        };
        // The renderer must hear every zone change, including the walk-over portals of ZoneTransitionSystem (T6.1).
        _world.Events.Subscribe<ZoneChangedEvent>(OnZoneChanged);
        _debugRenderer = new DebugRenderSystem(_world.Entities, GraphicsDevice, _camera);
        _audio = new AudioService(_world.Entities, _world.Events, new SoundEffectOutput(_assets, Warn));
        _settingsService = new SettingsService(
            _settings,
            SettingsFilePath,
            _localization,
            _audio,
            _viewportManager,
            _renderer,
            _hud,
            displayApplier: _ => ApplyDisplaySettings(),
            warningSink: Warn,
            camera: _camera,
            assistRuntime: _assistRuntime);
        _settingsService.ApplyAll(applyDisplay: false);
        _input.Settings = _settingsService;
        EnsureMenuAmbient();
        _states = new GameStateManager(this, _input)
        {
            PauseToggleGuard = () => (_pauseMenu is null || !_pauseMenu.IsSubPanelOpen)
                && (_journalOverlay is null || !_journalOverlay.IsOpen)
                && (_shopOverlay is null || !_shopOverlay.IsOpen)
                && (_interaction is null || !_interaction.Dialogue.IsVisible),
        };
        _states.SetCanContinue(_save.HasSave);
        _mainMenu = new MainMenuOverlay(_localization, GraphicsDevice, _viewportManager, _save, _settingsService, _classes);
        _pauseMenu = new PauseMenuOverlay(_localization, GraphicsDevice, _viewportManager, _settingsService);
        _pauseMenu.SetLastRestZone(_lastCampfireZoneId);

        _ui = new SpriteBatch(GraphicsDevice);
        _pixel = new Texture2D(GraphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });
        _shopOverlay = new ShopOverlay(
            _world.Entities,
            GraphicsDevice,
            _localization,
            _shopService,
            _items,
            _inventory,
            _world.Events,
            _input,
            _viewportManager,
            _assets.GetTexture);
        _dialogueRenderer = new DialogueRenderer(
            _interaction.Dialogue,
            _world.Entities,
            GraphicsDevice,
            _localization,
            _viewportManager);
        _bestiaryOverlay = new BestiaryOverlay(_bestiary, GraphicsDevice, _localization, _viewportManager);
        _journalOverlay = new JournalOverlay(
            _quests,
            _localization,
            _zones,
            _zoneTransitions,
            _worldProps,
            _bestiary,
            _items,
            _world.Entities,
            GraphicsDevice,
            _viewportManager,
            vows: _vows,
            ecology: _ecology);

        base.LoadContent();
    }

    protected override void Update(GameTime gameTime)
    {
        float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
        _input.Update(dt);

        if (_input.IsDebugTogglePressed)
        {
            _debugRenderer.Toggle();
        }

        _states.Update(dt);

        base.Update(gameTime);
    }

    protected override void UnloadContent()
    {
        Window.ClientSizeChanged -= OnClientSizeChanged;
        _world.Events.Unsubscribe<CampfireRestedEvent>(OnCampfireRested);
        _world.Events.Unsubscribe<PlayerDiedEvent>(OnPlayerDied);
        _world.Events.Unsubscribe<PlayerRespawnedEvent>(OnPlayerRespawned);
        _world.Events.Unsubscribe<ZoneChangedEvent>(OnZoneChanged);
        _world.Events.Unsubscribe<AutoSaveRequestedEvent>(OnAutoSaveRequested);
        _world.Events.Unsubscribe<QuestCompletedEvent>(OnQuestCompleted);
        _world.Events.Unsubscribe<ShopOpenRequestedEvent>(OnShopRequested);
        _world.Events.Unsubscribe<CampaignVictoryEvent>(OnCampaignVictory);
        _ecology.Dispose();
        _telemetry.Dispose();
        _save.Dispose();
        _mainMenu.Dispose();
        _pauseMenu.Dispose();
        _shopOverlay.Dispose();
        _dialogueRenderer.Dispose();
        _bestiaryOverlay.Dispose();
        _journalOverlay.Dispose();
        _death.Dispose();
        _trialOfAsh.Dispose();
        _campTraining.Dispose();
        _audio.Dispose();
        _assets.Dispose();
        _loot.Dispose();
        _progression.Dispose();
        _quests.Dispose();
        _bestiary.Dispose();
        _cleanup.Dispose();
        _floatingText.Dispose();
        _hud.Dispose();
        _debugRenderer.Dispose();
        _renderer.Dispose();
        _ui.Dispose();
        _pixel.Dispose();
        _viewportManager.Dispose();
        _input.StopRumble();
        _input.Dispose();
        _settingsService?.Save();
        base.UnloadContent();
    }

    /// <summary>
    /// Applies the persisted display mode, window resolution and VSync to the graphics device (T7.7).
    /// </summary>
    private void ApplyDisplaySettings()
    {
        Point resolution = _settings.Resolution;
        Microsoft.Xna.Framework.Graphics.DisplayMode? display = GraphicsAdapter.DefaultAdapter?.CurrentDisplayMode;
        int displayWidth = display?.Width ?? 0;
        int displayHeight = display?.Height ?? 0;
        Point appliedSize = resolution;
        _graphics.SynchronizeWithVerticalRetrace = _settings.VSyncEnabled;

        switch (_settings.DisplayMode)
        {
            case Models.DisplayMode.BorderlessFullscreen:
                Window.IsBorderless = true;
                _graphics.IsFullScreen = false;
                appliedSize = new Point(
                    displayWidth > 0 ? displayWidth : resolution.X,
                    displayHeight > 0 ? displayHeight : resolution.Y);
                _graphics.PreferredBackBufferWidth = appliedSize.X;
                _graphics.PreferredBackBufferHeight = appliedSize.Y;
                break;

            case Models.DisplayMode.ExclusiveFullscreen:
                Window.IsBorderless = false;
                _graphics.HardwareModeSwitch = false;
                _graphics.IsFullScreen = true;
                _graphics.PreferredBackBufferWidth = resolution.X;
                _graphics.PreferredBackBufferHeight = resolution.Y;
                break;

            default:
                // Fit the window to the display with room for the title bar and taskbar, so the window
                // manager never clamps it and the backbuffer always matches the real client area (T7.7).
                Point window = FitToDisplay(resolution.X, resolution.Y, displayWidth, displayHeight);
                appliedSize = window;
                Window.IsBorderless = false;
                _graphics.IsFullScreen = false;
                _graphics.PreferredBackBufferWidth = window.X;
                _graphics.PreferredBackBufferHeight = window.Y;
                break;
        }

        _graphics.ApplyChanges();

        // ApplyChanges can resize the window without raising ClientSizeChanged reliably, so sync the virtual
        // canvas right away; otherwise the stale present destination crops the UI after a resolution change.
        if (_viewportManager is not null)
        {
            RefreshViewportSize(appliedSize);
        }
    }

    /// <summary>Rebuilds the virtual canvas and camera for <paramref name="clientSize"/> when it changed.</summary>
    private void RefreshViewportSize(Point clientSize)
    {
        if (_viewportManager is null || clientSize.X <= 0 || clientSize.Y <= 0)
        {
            return;
        }

        if (_viewportManager.WindowWidth == clientSize.X && _viewportManager.WindowHeight == clientSize.Y)
        {
            return;
        }

        _viewportManager.Resize(clientSize.X, clientSize.Y);
        _camera?.SetViewport(_viewportManager.VirtualWidth, _viewportManager.VirtualHeight);
    }

    /// <summary>Real client-area size of the game window; the device viewport can lag or be clamped to the display.</summary>
    private Point GetWindowClientSize()
    {
        Rectangle bounds = Window.ClientBounds;

        if (bounds.Width > 0 && bounds.Height > 0)
        {
            return new Point(bounds.Width, bounds.Height);
        }

        Viewport viewport = GraphicsDevice.Viewport;
        return new Point(viewport.Width, viewport.Height);
    }

    /// <summary>Rebuilds the virtual backbuffer and camera viewport after a window resize (T7.7).</summary>
    private void OnClientSizeChanged(object? sender, EventArgs e)
    {
        if (_viewportManager is null)
        {
            return;
        }

        RefreshViewportSize(GetWindowClientSize());
    }

    protected override void Draw(GameTime gameTime)
    {
        ViewportManager? viewportManager = _viewportManager;
        Microsoft.Xna.Framework.Graphics.RenderTarget2D? backBuffer = viewportManager?.BackBuffer;

        if (viewportManager is null || backBuffer is null)
        {
            GraphicsDevice.Clear(_backgroundColor);
            _states.Draw();
        }
        else
        {
            // The world and UI render into the fixed-height virtual canvas, then the canvas is presented
            // aspect-correct with PointClamp so pixel art stays crisp on every display (T7.7).
            GraphicsDevice.SetRenderTarget(backBuffer);
            GraphicsDevice.Clear(_backgroundColor);
            _states.Draw();
            GraphicsDevice.SetRenderTarget(null);
            GraphicsDevice.Clear(Color.Black);
            _ui.Begin(samplerState: ViewportManager.BackBufferSampler);
            _ui.Draw(backBuffer, viewportManager.PresentDestination, Color.White);
            _ui.End();
        }

        base.Draw(gameTime);
    }

    /// <summary>
    /// Routes the frame to the active state (T8.6). The main menu keeps the VaelmoorCamp campfire scene and its
    /// ambient loop alive behind the overlay while no player exists yet. The paused state freezes
    /// <c>_world.Update</c> and gives input to <see cref="PauseMenuOverlay"/>; only <see cref="GameState.Playing"/>
    /// advances the simulation.
    /// </summary>
    public void OnStateUpdate(GameState state, float dt)
    {
        bool enteredState = state != _lastRoutedState;
        _lastRoutedState = state;

        if (state == GameState.MainMenu)
        {
            if (enteredState)
            {
                _input.StopRumble();
                EnsureMenuAmbient();
            }

            _audio.Update(dt);
            _world.Update(dt);
            _renderer.Update(dt);
            MainMenuCommand command = _mainMenu.Update(dt, _input, _viewportManager, GraphicsDevice);
            HandleMainMenuCommand(command);
            return;
        }

        if (state == GameState.ClassSelect)
        {
            if (enteredState)
            {
                EnsureMenuAmbient();
                _mainMenu.OpenClassSelect();
            }

            _audio.Update(dt);
            _world.Update(dt);
            _renderer.Update(dt);
            HandleMainMenuCommand(_mainMenu.Update(dt, _input, _viewportManager, GraphicsDevice));
            return;
        }

        if (state == GameState.Paused)
        {
            _audio.Update(dt);

            if (enteredState)
            {
                _input.StopRumble();
                _pauseMenu.Open();
                _pauseMenu.SetLastRestZone(_lastCampfireZoneId);
                return;
            }

            PauseMenuCommand command = _pauseMenu.Update(dt, _input, _viewportManager, GraphicsDevice);

            if (command == PauseMenuCommand.Resume)
            {
                _states.SetState(GameState.Playing);
            }
            else if (command == PauseMenuCommand.SaveAndQuit)
            {
                ReturnToMainMenu(savePlayer: true);
            }

            return;
        }

        if (state == GameState.Victory)
        {
            int action = _hud.UpdateVictory(dt, _input);

            if (action >= 0)
            {
                HandleVictoryAction(action);
            }

            return;
        }

        if (state != GameState.Playing)
        {
            return;
        }

        SpawnPlayerIfNeeded();
        _audio.Update(dt);

        // The first-run opening plays through the shared dialogue panel and freezes the world like a talk (T24.1).
        if (_hud.Onboarding.IsIntroActive)
        {
            _hud.UpdateIntro(_input);
            return;
        }

        // The open shop overlay owns the input and freezes the world, like the inventory overlay.
        if (_shopOverlay.IsOpen)
        {
            _shopOverlay.Update(dt);
            return;
        }

        // A conversation owns the input and freezes the world until the player confirms or closes it.
        if (_interaction.Dialogue.IsVisible)
        {
            _interaction.Update(dt);
            return;
        }

        // The open inventory overlay owns the input: the world stays frozen, so W/S cannot walk and E cannot talk.
        if (_hud.IsInventoryOpen)
        {
            _hud.Update(dt, _input);
            return;
        }

        // The journal overlay owns the input and freezes the world while it is shown (T11.5).
        if (_journalOverlay.IsOpen || (_input.IsJournalPressed && !_bestiaryOverlay.IsOpen))
        {
            _journalOverlay.Update(dt, _input);
            return;
        }

        // The bestiary overlay owns the input and freezes the world while it is shown.
        if (_bestiaryOverlay.IsOpen || _input.IsBestiaryPressed)
        {
            _bestiaryOverlay.Update(dt, _input);
            return;
        }

        _world.Update(dt);

        if (TryOpenPendingSkillBranch())
        {
            _renderer.Update(dt);
            return;
        }

        _renderer.Update(dt);
        _hud.Update(dt, _input);
        _save.OnboardingStep = _hud.OnboardingStep;
        _save.IntroSeen = _hud.Onboarding.IntroSeen;
    }

    /// <summary>Opens the tier-5 either/or capstone prompt when the player has an undecided exclusive group (T22.3).</summary>
    private bool TryOpenPendingSkillBranch()
    {
        if (_interaction.Dialogue.IsVisible)
        {
            return false;
        }

        ReadOnlySpan<int> players = _world.Entities.GetPool<PlayerTagComponent>().Entities;

        if (players.Length == 0)
        {
            return false;
        }

        int player = players[0];
        return _progression.TryGetPendingSkillBranch(player, out SkillExclusiveGroup group)
            && _interaction.ShowSkillBranchPrompt(player, group);
    }

    /// <summary>Applies the main menu choice (T8.6) through the game state manager.</summary>
    private void HandleMainMenuCommand(MainMenuCommand command)
    {
        switch (command)
        {
            case MainMenuCommand.Continue:
                StartContinuedRun();
                break;

            case MainMenuCommand.StartNewRun:
                StartRun(_mainMenu.SelectedClass);
                break;

            case MainMenuCommand.StartAshenPilgrimage:
                StartAshenPilgrimage();
                break;

            case MainMenuCommand.Quit:
                Exit();
                break;
        }
    }

    /// <summary>Loads the save slot and starts the run with the saved class (T5.3, T8.6).</summary>
    private void StartContinuedRun()
    {
        SaveData? data = _save.Load();

        if (data is null || !TryParseClass(data.ClassId, out PlayerClass savedClass))
        {
            Warn($"Save slot '{_save.SaveFilePath}' cannot be continued; the main menu keeps Continue disabled.");
            _states.SetCanContinue(false);
            _mainMenu.RefreshSaveState();
            return;
        }

        _save.PlayerName = PlayerProfileRules.NormalizeName(data.PlayerName);
        _save.PlayerGender = data.Gender == CharacterGender.Female ? CharacterGender.Female : CharacterGender.Male;
        _save.AppearanceVariant = PlayerProfileRules.ClampVariant(data.AppearanceVariant);
        _pendingSave = data;
        _pendingApplyVows = false;
        _zoneReloadRequired = true;
        _states.TrySelectClass((int)savedClass);
    }

    /// <summary>Starts a fresh pilgrimage with the profile picked in the character creator (T10.7).</summary>
    private void StartRun(PlayerClass playerClass)
    {
        _save.PlayerName = _mainMenu.SelectedPlayerName;
        _save.PlayerGender = _mainMenu.SelectedGender;
        _save.AppearanceVariant = _mainMenu.SelectedAppearanceVariant - 1;
        _save.ActiveSlotId = SaveService.CreateNewSlotId();
        _save.ActiveVowIds = new List<string>(_mainMenu.SelectedVowIds);
        _save.AscensionTier = 0;
        _pendingSave = null;
        _pendingApplyVows = true;
        _zoneReloadRequired = true;
        _states.TrySelectClass((int)playerClass);
    }

    /// <summary>
    /// Starts the next Ashen Pilgrimage cycle from the completed save snapshot (T8.5, T8.6), carrying progress over.
    /// </summary>
    private void StartAshenPilgrimage()
    {
        SaveData? current = _save.Load();

        if (current is null || !TryParseClass(current.ClassId, out PlayerClass savedClass))
        {
            Warn("Ashen Pilgrimage needs a valid completed save; choose a class instead.");
            _mainMenu.OpenClassSelect();
            return;
        }

        SaveData? next = _save.CreateNewGamePlusSave(current, StartZoneId);

        if (next is null)
        {
            return;
        }

        _pendingSave = next;
        _pendingApplyVows = true;
        _zoneReloadRequired = true;
        _states.TrySelectClass((int)savedClass);
    }

    private static bool TryParseClass(string? classId, out PlayerClass playerClass)
    {
        if (Enum.TryParse(classId, ignoreCase: true, out playerClass) && Enum.IsDefined(playerClass))
        {
            return true;
        }

        playerClass = PlayerClass.Vanguard;
        return false;
    }

    /// <summary>Adds the chosen class to the world once, then keeps the camera on it.</summary>
    private void SpawnPlayerIfNeeded()
    {
        if (_spawnedClass is not null)
        {
            return;
        }

        PlayerClass selected = _states.SelectedClass;
        Vector2 spawnPosition = _zoneTransitions.SpawnPoint;
        int player = CreatePlayer(_world.Entities, spawnPosition, selected);
        _spawnedClass = selected;
        _hud.ResetEntryCards();

        if (_pendingSave is not null)
        {
            if (_save.Apply(player, _pendingSave))
            {
                // The respawn point comes from the save, so a continued run wakes up at its campfire zone. A save
                // without a rest keeps the start zone instead of blanking it.
                if (!string.IsNullOrWhiteSpace(_pendingSave.LastCampfireZoneId))
                {
                    _lastCampfireZoneId = _pendingSave.LastCampfireZoneId;
                }

                _zoneTransitions.NewGamePlusCycle = _save.NewGamePlusCycle;
                _telemetry.NewGamePlusCycle = _save.NewGamePlusCycle;
                SyncVowRuntime();

                if (_pendingApplyVows)
                {
                    ApplyVowPlayerStats(player);
                }
            }
            else
            {
                Warn("The save snapshot could not be applied; the player keeps its starting loadout.");
            }

            _pendingSave = null;
            _pendingApplyVows = false;
        }
        else
        {
            ResetFreshRun();
            SyncVowRuntime();
            ApplyVowPlayerStats(player);
            _pendingApplyVows = false;
        }

        _hud.SetOnboardingStep(_save.OnboardingStep);
        _hud.SetIntroSeen(_save.IntroSeen);

        // A continued save wakes up in the zone of its last rest, not in the start zone. A fresh run or a return
        // from the victory screen also reloads the zone so no entity of the previous run survives (T8.5).
        if ((_zoneReloadRequired
                || !string.Equals(_lastCampfireZoneId, _zoneTransitions.ActiveZoneId, StringComparison.OrdinalIgnoreCase))
            && !_zoneTransitions.LoadZone(_lastCampfireZoneId, DefaultEntryTag, player))
        {
            Warn($"The saved campfire zone '{_lastCampfireZoneId}' could not be loaded; the run continues in '{_zoneTransitions.ActiveZoneId}'.");
        }

        _zoneReloadRequired = false;
        spawnPosition = _world.Entities.GetPool<TransformComponent>().Get(player).Position;
        _death.SetFallbackRespawnPoint(spawnPosition);
        _camera.IsLocked = false;
        _camera.SnapTo(spawnPosition);
    }

    /// <summary>
    /// Pushes the active Run Vows onto the runtime systems that read them: enemy spawns, relic drop chance and
    /// the campfire rest cost (T22.1). The vow state is recomputed only here, so per-frame reads stay allocation-free.
    /// </summary>
    private void SyncVowRuntime()
    {
        _vows.SetActiveVows(_save.ActiveVowIds);
        VowEffects effects = _vows.GetEffects();
        _zoneTransitions.VowEffects = effects;
        _loot.RelicDropChanceBonus = effects.RelicDropChanceBonus;
        _campfire.RestGoldCost = effects.CampfireRestGoldCost;
    }

    /// <summary>Applies the one-time player stat effects of the active Run Vows (T22.1).</summary>
    private void ApplyVowPlayerStats(int player)
    {
        ComponentPool<StatsComponent> statsPool = _world.Entities.GetPool<StatsComponent>();

        if (!statsPool.TryGet(player, out _))
        {
            return;
        }

        VowEffects effects = _vows.GetEffects();
        ref StatsComponent stats = ref statsPool.Get(player);

        if (effects.MinDreadFloor > 0f)
        {
            stats.MinDreadFloor = MathF.Max(stats.MinDreadFloor, effects.MinDreadFloor);
            stats.CurrentDread = MathF.Max(stats.CurrentDread, stats.MinDreadFloor);
        }

        if (effects.LanternFuelEfficiencyMultiplier > 0f && effects.LanternFuelEfficiencyMultiplier != 1f)
        {
            stats.LanternFuelEfficiencyMultiplier = MathF.Max(stats.LanternFuelEfficiencyMultiplier, 0.001f)
                * effects.LanternFuelEfficiencyMultiplier;
        }

        if (effects.LanternStartsDry)
        {
            stats.LanternFuel = 0f;
        }
    }

    /// <summary>Clears run-scoped progress for a fresh campaign started from the class picker (T8.5).</summary>
    private void ResetFreshRun()
    {
        _telemetry.ResetRun();
        _telemetry.NewGamePlusCycle = 0;
        _zoneTransitions.NewGamePlusCycle = 0;
        _save.NewGamePlusCycle = 0;
        _save.AscensionTier = 0;
        _save.ResetOnboarding();
        _quests.ResetProgress();
        _trialOfAsh.Reset();
        _campTraining.Reset();
        _shrines.ResetRun();
        _shopService.ResetRotation();
        _worldProps.RestoreUnlockedShortcuts(null);
        _bestiary.RestoreKnowledge(null);
        _ecology.ResetRun(unchecked((int)DateTime.UtcNow.Ticks));
        _lastCampfireZoneId = StartZoneId;
    }

    /// <summary>Draws the menu over the live camp, gameplay HUD, or the active pause/victory overlay (T8.6).</summary>
    public void OnStateDraw(GameState state)
    {
        if (state == GameState.MainMenu || state == GameState.ClassSelect)
        {
            _renderer.Draw();
            _floatingText.Draw();
            _debugRenderer.Draw();
            _mainMenu.Draw();
            return;
        }

        _renderer.PromptsSuppressed = state != GameState.Playing || _shopOverlay.IsOpen || _bestiaryOverlay.IsOpen || _journalOverlay.IsOpen || _interaction.Dialogue.IsVisible || _hud.IsInventoryOpen || _death.IsPlayerDead;
        _renderer.Draw();
        _floatingText.Draw();
        _debugRenderer.Draw();
        _hud.SetGuidanceSuppressed(state != GameState.Playing || _shopOverlay.IsOpen || _bestiaryOverlay.IsOpen || _journalOverlay.IsOpen || _interaction.Dialogue.IsVisible || _death.IsPlayerDead);
        _hud.Draw();
        _dialogueRenderer.Draw();
        _bestiaryOverlay.Draw();
        _journalOverlay.Draw();
        _shopOverlay.Draw();

        if (_death.IsPlayerDead)
        {
            _hud.DrawGameOver(_death.LastLostXp);
        }

        if (state == GameState.Paused)
        {
            _pauseMenu.Draw();
        }

        if (state == GameState.Victory)
        {
            _hud.DrawVictory();
        }
    }

    /// <summary>
    /// Returns to the main menu over a freshly loaded VaelmoorCamp diorama, optionally saving the live player first.
    /// The old player is removed so the next run starts clean through the normal spawn path.
    /// </summary>
    private void ReturnToMainMenu(bool savePlayer)
    {
        ReadOnlySpan<int> players = _world.Entities.GetPool<PlayerTagComponent>().Entities;
        int player = players.Length > 0 ? players[0] : EntityManager.InvalidEntity;

        if (savePlayer && player != EntityManager.InvalidEntity)
        {
            _save.OnboardingStep = _hud.OnboardingStep;
            _save.IntroSeen = _hud.Onboarding.IntroSeen;
        }

        if (savePlayer && player != EntityManager.InvalidEntity && !_save.Save(player, _lastCampfireZoneId))
        {
            Warn("Saving before quitting to the main menu failed.");
        }

        if (player != EntityManager.InvalidEntity)
        {
            _world.Entities.DestroyEntity(player);
        }

        _zoneTransitions.ClearZoneEntities(_world.Entities, EntityManager.InvalidEntity);
        _spawnedClass = null;
        _pendingSave = null;
        _lastCampfireZoneId = StartZoneId;
        _zoneReloadRequired = false;

        if (!_zoneTransitions.LoadZone(StartZoneId, DefaultEntryTag, EntityManager.InvalidEntity))
        {
            Warn($"The main menu camp zone '{StartZoneId}' could not be reloaded.");
        }

        FocusMainMenuCamera();
        EnsureMenuAmbient();
        _states.SetCanContinue(_save.HasSave);
        _mainMenu.ResetToMain();
        _mainMenu.RefreshSaveState();
        _pauseMenu.SetLastRestZone(_lastCampfireZoneId);
        _states.SetState(GameState.MainMenu);
    }

    /// <summary>Starts the campfire ambience for the main menu and class picker overlay (T8.6, T10.3).</summary>
    private void EnsureMenuAmbient()
    {
        string ambientKey = _zoneTransitions.ActiveZone?.AmbientAudioKey ?? string.Empty;
        _audio.SetZone(string.IsNullOrWhiteSpace(ambientKey) ? MainMenuAmbientKey : ambientKey);
    }

    /// <summary>Frames the VaelmoorCamp campfire as the live main-menu diorama background (T8.6).</summary>
    private void FocusMainMenuCamera()
    {
        _camera.IsLocked = false;
        Vector2 focus = _zoneTransitions?.SpawnPoint ?? Vector2.Zero;
        ComponentPool<CampfireComponent> campfires = _world.Entities.GetPool<CampfireComponent>();
        ComponentPool<TransformComponent> transforms = _world.Entities.GetPool<TransformComponent>();
        ReadOnlySpan<int> entities = campfires.Entities;

        for (int i = 0; i < entities.Length; i++)
        {
            if (transforms.TryGet(entities[i], out TransformComponent transform))
            {
                focus = transform.Position;
                break;
            }
        }

        _camera?.SnapTo(focus);
    }

    private int CreatePlayer(EntityManager entities, Vector2 position, PlayerClass playerClass)
    {
        int player = entities.CreateEntity();

        string classId = playerClass.ToString();
        StatsComponent stats = _classes.TryGetValue(classId, out ClassDefinition? definition)
            ? DataLoader.CreateStats(definition)
            : CreateFallbackStats(classId, playerClass);

        entities.AddComponent(player, new TransformComponent(position));
        entities.AddComponent(player, new VelocityComponent(PlayerSpeed));
        entities.AddComponent(player, new PlayerTagComponent());
        _input.PlayerEntityId = player;
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new ColliderComponent(
            new Rectangle(0, 0, PlayerColliderWidth, PlayerColliderHeight),
            Vector2.Zero,
            isSolid: false));
        string spriteKey = PlayerProfileRules.GetSpriteBaseKey(classId, _save.PlayerGender, _save.AppearanceVariant);
        entities.AddComponent(player, new SpriteComponent(spriteKey, SpriteComponent.DefaultFrameSize, Color.White));
        entities.AddComponent(player, new PlayerProfileComponent(_save.PlayerName, _save.PlayerGender, _save.AppearanceVariant));
        entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        entities.AddComponent(player, new SpriteAnimationComponent(AnimationClip.Idle));
        entities.AddComponent(player, stats);
        entities.AddComponent(player, new DefenseComponent(stats.DefensiveStyle) { GuardCapable = true });
        entities.AddComponent(player, new VisualTransformComponent(GetClassWeaponTextureKey(playerClass), GetClassShieldTextureKey(playerClass)));
        entities.AddComponent(player, new StealthComponent());
        entities.AddComponent(player, new HallucinationComponent((uint)player ^ HallucinationComponent.DefaultSeed));
        int startingGold = _classes.TryGetValue(classId, out ClassDefinition? classDefinition)
            ? Math.Max(classDefinition.StartingGold, 0)
            : 0;
        entities.AddComponent(player, new InventoryComponent { Gold = startingGold });
        entities.AddComponent(player, new EquipmentComponent());
        entities.AddComponent(player, new SkillComponent());
        AddPlayerZone(entities, player);

        if (stats.DefensiveStyle == DefensiveStyle.SnapShotDodge)
        {
            entities.AddComponent(player, new RangedWeaponComponent(ProjectileSystem.BowWeaponType));
        }

        ApplyStartingLoadout(player, playerClass);
        return player;
    }

    /// <summary>Detached weapon overlay of a class (T7.1b): the fixed affinity weapon of the rigid class.</summary>
    private static string GetClassWeaponTextureKey(PlayerClass playerClass)
    {
        return playerClass switch
        {
            PlayerClass.Stalker => "wpn_dagger",
            PlayerClass.WitchHunter => "wpn_crossbow",
            _ => "wpn_sword",
        };
    }

    /// <summary>Detached shield overlay of a class (T7.1b): only the Vanguard carries one.</summary>
    private static string GetClassShieldTextureKey(PlayerClass playerClass)
    {
        return playerClass == PlayerClass.Vanguard ? "shd_iron" : string.Empty;
    }

    /// <summary>
    /// Gives the class its data-driven starting gear: the items are added to the inventory first and then equipped
    /// through <see cref="InventoryService"/>, so the hand rules and the class restrictions are applied once, in one place.
    /// </summary>
    private void ApplyStartingLoadout(int player, PlayerClass playerClass)
    {
        switch (playerClass)
        {
            case PlayerClass.Vanguard:
                GiveStartingItems(player, "RustyBlade", 1);
                GiveStartingItems(player, "IronShield", 1);
                GiveStartingItems(player, "RaggedCloak", 1);
                GiveStartingItems(player, "Lantern", 1);
                GiveStartingItems(player, "HealingDraught", 2);
                EquipStartingItem(player, "RustyBlade");
                EquipStartingItem(player, "IronShield");
                EquipStartingItem(player, "RaggedCloak");
                break;

            case PlayerClass.Stalker:
                GiveStartingItems(player, "StalkerDagger", 1);
                GiveStartingItems(player, "RaggedCloak", 1);
                GiveStartingItems(player, "Lantern", 1);
                GiveStartingItems(player, "StaminaTonic", 2);
                EquipStartingItem(player, "StalkerDagger");
                EquipStartingItem(player, "RaggedCloak");
                EquipStartingItem(player, "Lantern");
                break;

            case PlayerClass.WitchHunter:
                GiveStartingItems(player, "WitchHunterCrossbow", 1);
                GiveStartingItems(player, "HunterLongbow", 1);
                GiveStartingItems(player, "RaggedCloak", 1);
                GiveStartingItems(player, "Lantern", 1);
                GiveStartingItems(player, "HealingDraught", 2);
                EquipStartingItem(player, "WitchHunterCrossbow");
                EquipStartingItem(player, "Lantern");
                EquipStartingItem(player, "RaggedCloak");
                break;
        }
    }

    /// <summary>Stacks a known item into the player's inventory, or adds one new slot.</summary>
    private void GiveStartingItems(int player, string itemId, int quantity)
    {
        if (quantity <= 0 || !_items.ContainsKey(itemId))
        {
            Warn($"Starting item '{itemId}' is missing from the item data; it is skipped.");
            return;
        }

        if (!_world.Entities.GetPool<InventoryComponent>().TryGet(player, out InventoryComponent inventory))
        {
            return;
        }

        for (int i = 0; i < inventory.Items.Count; i++)
        {
            if (string.Equals(inventory.Items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                inventory.Items[i] = new InventorySlot(itemId, inventory.Items[i].Quantity + quantity);
                return;
            }
        }

        if (inventory.Items.Count >= inventory.MaxSlots)
        {
            Warn($"Starting item '{itemId}' does not fit into the inventory of entity {player}.");
            return;
        }

        inventory.Items.Add(new InventorySlot(itemId, quantity));
    }

    private void EquipStartingItem(int player, string itemId)
    {
        if (!_inventory.EquipItem(player, itemId))
        {
            Warn($"Starting item '{itemId}' could not be equipped; the loadout keeps the slot empty.");
        }
    }

    /// <summary>
    /// Attaches the lighting context of the active zone, so the stealth system can raise Dread in a dark zone.
    /// A missing zone file simply leaves the player without a zone component (AGENTS.md fallback rule).
    /// </summary>
    private void AddPlayerZone(EntityManager entities, int player)
    {
        if (_zoneTransitions.ActiveZone is ZoneDefinition zone)
        {
            entities.AddComponent(player, ZoneLoaderService.CreateZoneComponent(zone));
        }
    }

    /// <summary>
    /// Stats used when <c>classes.json</c> is missing or broken, so the game still runs (AGENTS.md fallback rule).
    /// The values are placeholders, not balance data.
    /// </summary>
    private static StatsComponent CreateFallbackStats(string classId, PlayerClass playerClass)
    {
        DefensiveStyle style = playerClass switch
        {
            PlayerClass.Stalker => DefensiveStyle.Shadowstep,
            PlayerClass.WitchHunter => DefensiveStyle.SnapShotDodge,
            _ => DefensiveStyle.ParryBlock,
        };

        return new StatsComponent(classId, style)
        {
            Level = 1,
            NextLevelXP = 100,
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
            StaminaRegenRate = 16f,
            CurrentDread = 0f,
        };
    }

    /// <summary>
    /// Reloads the zone of the rested campfire, so every enemy comes back, and keeps the player at the campfire
    /// instead of an entry point. The zone id is remembered for saves and for the death respawn.
    /// </summary>
    private void OnCampfireRested(CampfireRestedEvent evt)
    {
        _shopService.AdvanceRest();

        if (_world.Entities.GetPool<CampfireComponent>().TryGet(evt.CampfireEntity, out CampfireComponent restedCampfire)
            && !string.IsNullOrWhiteSpace(restedCampfire.ZoneId))
        {
            _lastCampfireZoneId = restedCampfire.ZoneId;
        }

        if (!evt.RespawnsZoneEnemies)
        {
            return;
        }

        string zoneId = _zoneTransitions.ActiveZoneId;

        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return;
        }

        if (!_zoneTransitions.LoadZone(zoneId, DefaultEntryTag, evt.PlayerId, evt.RestPosition))
        {
            Warn($"The zone '{zoneId}' could not be respawned after the campfire rest.");
        }
    }

    /// <summary>Points the renderer at the floor of the zone that was just loaded (AGENTS.md event-driven rule).</summary>
    private void OnZoneChanged(ZoneChangedEvent evt)
    {
        _renderer.FloorLayer = _zoneTransitions.ActiveFloorLayer;
    }

    private void OnPlayerDied(PlayerDiedEvent evt)
    {
        _camera.SnapTo(evt.DeathPosition);
        _camera.IsLocked = true;
        PublishRunSummary(isVictory: false);
    }

    /// <summary>
    /// Wakes the player up in the zone of the last rested campfire. A death in another zone reloads that zone and
    /// puts the player on the campfire respawn point, so a CursedWoods death sends the player back to the camp.
    /// </summary>
    private void OnPlayerRespawned(PlayerRespawnedEvent evt)
    {
        if (_world.Entities.GetPool<CampfireComponent>().TryGet(evt.CampfireEntity, out CampfireComponent campfire)
            && !string.IsNullOrWhiteSpace(campfire.ZoneId))
        {
            _lastCampfireZoneId = campfire.ZoneId;
        }

        if (string.IsNullOrWhiteSpace(_lastCampfireZoneId)
            || string.Equals(_lastCampfireZoneId, _zoneTransitions.ActiveZoneId, StringComparison.OrdinalIgnoreCase))
        {
            _camera.IsLocked = false;
            _camera.SnapTo(evt.RespawnPosition);
            return;
        }

        if (!_zoneTransitions.LoadZone(_lastCampfireZoneId, DefaultEntryTag, evt.PlayerId, evt.RespawnPosition))
        {
            Warn($"The respawn zone '{_lastCampfireZoneId}' could not be loaded; the player stays where it died.");
        }

        _camera.IsLocked = false;
        _camera.SnapTo(_world.Entities.GetPool<TransformComponent>().Get(evt.PlayerId).Position);
    }

    /// <summary>Writes the save slot after a rest at a campfire with auto-save (T5.3).</summary>
    private void OnAutoSaveRequested(AutoSaveRequestedEvent evt)
    {
        _save.OnboardingStep = _hud.OnboardingStep;
        _save.IntroSeen = _hud.Onboarding.IntroSeen;

        if (!_save.Save(evt.PlayerId, _lastCampfireZoneId))
        {
            Warn($"Auto-save at campfire {evt.CampfireEntity} failed.");
        }
    }

    /// <summary>Writes the save slot after a quest hand-in, so completed quests survive a restart (T5.3).</summary>
    private void OnQuestCompleted(QuestCompletedEvent evt)
    {
        _save.OnboardingStep = _hud.OnboardingStep;
        _save.IntroSeen = _hud.Onboarding.IntroSeen;

        if (!_save.Save(evt.PlayerId, _lastCampfireZoneId))
        {
            Warn($"Auto-save after quest '{evt.QuestId}' failed.");
        }
    }

    /// <summary>Opens the shop overlay when the player picks [Trade] in a merchant dialogue (T14.3).</summary>
    private void OnShopRequested(ShopOpenRequestedEvent evt)
    {
        _shopOverlay?.Open(evt.ShopId);
    }

    /// <summary>Freezes the world behind the victory summary screen when the campaign completes (T8.5).</summary>
    private void OnCampaignVictory(CampaignVictoryEvent evt)
    {
        PublishRunSummary(isVictory: true);
        _states.SetState(GameState.Victory);
    }

    /// <summary>
    /// Builds the post-run summary from telemetry, updates the personal records of the class and hands both to the
    /// death or victory screen (T26.5). The record write happens only when a value improved.
    /// </summary>
    private void PublishRunSummary(bool isVictory)
    {
        ReadOnlySpan<int> players = _world.Entities.GetPool<PlayerTagComponent>().Entities;
        int player = players.Length > 0 ? players[0] : EntityManager.InvalidEntity;
        string classId = player != EntityManager.InvalidEntity
            && _world.Entities.GetPool<StatsComponent>().TryGet(player, out StatsComponent stats)
            && !string.IsNullOrWhiteSpace(stats.ClassId)
                ? stats.ClassId!
                : string.Empty;
        RunSummary summary = RunSummary.FromTelemetry(_telemetry, classId, _save.ActiveSlotId, isVictory, _save.ActiveVowIds);
        PersonalRecordUpdate update = default;

        if (player != EntityManager.InvalidEntity && !string.IsNullOrWhiteSpace(classId))
        {
            _save.RecordRunOutcome(player, classId, summary.PlayTimeSeconds, summary.EnemiesSlain, summary.NewGamePlusCycle, out update);
        }

        PersonalRecordSaveData? record = PersonalRecordRules.Find(_save.PersonalRecords, classId);
        _hud.SetRunSummary(summary, record, update);
    }

    /// <summary>Applies the victory summary choice: start the next Ashen Pilgrimage cycle or return to the menu (T8.5).</summary>
    private void HandleVictoryAction(int action)
    {
        ReadOnlySpan<int> players = _world.Entities.GetPool<PlayerTagComponent>().Entities;
        int player = players.Length > 0 ? players[0] : EntityManager.InvalidEntity;

        if (action == HudRenderer.VictoryActionNewGamePlus)
        {
            if (player == EntityManager.InvalidEntity)
            {
                return;
            }

            SaveData? next = _save.CreateNewGamePlusSave(player, StartZoneId);

            if (next is null)
            {
                return;
            }

            _save.Apply(player, next);
            _shopService.ResetRotation();
            _hud.SetOnboardingStep(_save.OnboardingStep);
            _hud.SetIntroSeen(_save.IntroSeen);
            _zoneTransitions.NewGamePlusCycle = next.NewGamePlusCycle;
            _telemetry.NewGamePlusCycle = next.NewGamePlusCycle;
            SyncVowRuntime();
            ApplyVowPlayerStats(player);
            _lastCampfireZoneId = StartZoneId;

            if (!_zoneTransitions.LoadZone(StartZoneId, DefaultEntryTag, player))
            {
                Warn($"The Ashen Pilgrimage start zone '{StartZoneId}' could not be loaded.");
            }

            _camera.IsLocked = false;
            _camera.SnapTo(_zoneTransitions.SpawnPoint);
            _states.SetState(GameState.Playing);
            return;
        }

        if (action == HudRenderer.VictoryActionReturnToMenu)
        {
            ReturnToMainMenu(savePlayer: true);
        }
    }

    private static void Warn(string message)
    {
        System.Diagnostics.Debug.WriteLine("[VaelmoorGame] " + message);
    }
}
