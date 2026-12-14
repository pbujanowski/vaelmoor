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
/// Root MonoGame application. Builds the world in the deterministic AGENTS.md order
/// (Input -> AI -> Stealth -> ActionState -> Movement -> Collision -> Combat -> Defense -> Projectiles -> Loot -> Progression -> Interaction -> Cleanup), spawns the
/// test arena and routes update and draw through <see cref="GameStateManager"/>: class picker, gameplay, pause,
/// plus the F1 debug overlay. The player entity is built from the picked class in <c>classes.json</c> and owns the
/// inventory that <see cref="LootSystem"/> fills from the data-driven drop tables. The arena also holds quest
/// givers whose quests come from <c>quests.json</c> and are handed in through <see cref="InteractionSystem"/>.
/// </summary>
public sealed class VaelmoorGame : Game, IGameStateRouter
{
    private const string WallTextureKey = "world/wall";

    private const float PlayerSpeed = 180f;

    private const int PlayerColliderWidth = 28;
    private const int PlayerColliderHeight = 22;

    private const int NpcColliderWidth = 28;
    private const int NpcColliderHeight = 24;

    private const int ArenaWidth = 1600;
    private const int ArenaHeight = 1200;
    private const int WallThickness = 32;

    private const int ClassPickerSize = 96;
    private const int ClassPickerGap = 32;

    private const string LocalizationFolderName = "Localization";

    /// <summary>Zone the test arena is treated as until the zone loader drives the level itself.</summary>
    private const string PlayZoneId = "CursedWoods";

    private static readonly Color _backgroundColor = new(18, 16, 22);
    private static readonly Color _wallTint = new(96, 90, 106);
    private static readonly Color _pauseOverlayColor = new(0, 0, 0, 150);
    private static readonly Color _classPickerSelectionColor = new(250, 238, 200);
    private static readonly string[] _classPickerKeys = { "player/vanguard", "player/stalker", "player/witchhunter" };

    // Enemy layout of the test arena. A campfire rest (T5.2) respawns exactly this list.
    private static readonly (string EnemyId, Vector2 Position)[] _arenaEnemySpawns =
    {
        ("DireWolf", new Vector2(320f, 260f)),
        ("DireWolf", new Vector2(420f, 330f)),
        ("DeserterBandit", new Vector2(1220f, 260f)),
        ("DeserterBandit", new Vector2(1300f, 340f)),
        ("BanditArcher", new Vector2(1140f, 420f)),
        ("MireGhoul", new Vector2(420f, 960f)),
        ("MireGhoul", new Vector2(540f, 1040f)),
    };

    private static readonly Vector2 _campfirePosition = new(ArenaWidth * 0.5f, (ArenaHeight * 0.5f) - 120f);

    private readonly GraphicsDeviceManager _graphics;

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
    private InventoryService _inventory = null!;
    private SaveService _save = null!;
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
    private SkillCatalog _skills = SkillCatalog.Empty;

    // The player entity is created on the first Playing frame, once the class picker decided the class.
    private PlayerClass? _spawnedClass;

    // Snapshot loaded from the save slot and applied once the continued player exists (T5.3).
    private SaveData? _pendingSave;

    // Zone of the last rested campfire, stored in every save.
    private string _lastCampfireZoneId = PlayZoneId;

    private string _continueLabel = string.Empty;

    // Reused buffer so a campfire rest respawns the arena without a new list allocation each time.
    private readonly List<int> _respawnScratch = new();

    public VaelmoorGame()
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720,
        };

        Content.RootDirectory = "Content";
        IsMouseVisible = true;
    }

    protected override void LoadContent()
    {
        _world = new World();
        _input = new InputService();
        _camera = new Camera2D(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);

        _classes = DataLoader.LoadClasses(Warn);
        _enemies = DataLoader.LoadEnemies(Warn);
        _zones = ZoneLoaderService.LoadZones(Warn);
        _dropTables = DropTableLoader.LoadDropTables(Warn);
        _questDefinitions = QuestLoader.LoadQuests(Warn);
        _skills = SkillLoader.LoadSkills(Warn);
        _items = ItemLoader.LoadItems(Warn);
        _localization = LocalizationService.Load(
            Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, LocalizationFolderName),
            warningSink: Warn);

        // Raw art and audio drop straight into Content/Raw; the manifest maps the logical keys to the files.
        AssetManifest manifest = AssetManifest.LoadFromDirectory(
            Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, AssetManifest.AssetsFolderName),
            Warn);
        _assets = new AssetManager(manifest, AssetManager.GetDefaultRawContentDirectory(), GraphicsDevice, Warn);

        CreateArena(_world.Entities, _enemies);
        CreateQuestGivers(_world.Entities);
        CreateCampfire(_world.Entities, _campfirePosition);
        _camera.SnapTo(new Vector2(ArenaWidth * 0.5f, ArenaHeight * 0.5f));

        // Deterministic order: Input (polled in Update) -> AI -> Stealth -> ActionState -> Movement -> Collision -> Combat -> Defense -> Projectiles -> Loot -> Progression -> Interaction -> Cleanup.
        ActionStateSystem actionStates = new(_world.Entities, _input);
        _world.AddSystem(new AISystem(_world.Entities, actionStates));
        _world.AddSystem(new StealthSystem(_world.Entities, _input, _items, _world.Events));
        _world.AddSystem(actionStates);
        _world.AddSystem(new MovementSystem(_world.Entities, _input));
        _world.AddSystem(new CollisionSystem(_world.Entities));
        _world.AddSystem(new MeleeCombatSystem(_world.Entities, _world.Events, _camera, _items));
        _world.AddSystem(new DefenseSystem(_world.Entities, _world.Events, _input));
        _world.AddSystem(new ProjectileSystem(_world.Entities, _world.Events));
        _loot = new LootSystem(_world.Entities, _world.Events, _enemies, _dropTables, _input);
        _world.AddSystem(_loot);
        _progression = new ProgressionSystem(_world.Entities, _world.Events, _enemies, _skills);
        _world.AddSystem(_progression);
        _quests = new QuestService(_world.Entities, _world.Events, _questDefinitions, _enemies);
        _inventory = new InventoryService(_world.Entities, _items);
        _save = new SaveService(_world.Entities, _quests, _inventory, warningSink: Warn);
        _campfire = new CampfireSystem(_world.Entities, _world.Events, _input);
        _world.AddSystem(_campfire);
        _world.AddSystem(new InteractionSystem(_world.Entities, _world.Events, _input, _quests, _progression));
        _death = new PlayerDeathSystem(_world.Entities, _world.Events, _input);
        _world.AddSystem(_death);

        // Campfire hub side effects stay event-driven: the arena respawn and the future save system subscribe.
        _world.Events.Subscribe<CampfireRestedEvent>(OnCampfireRested);
        _world.Events.Subscribe<AutoSaveRequestedEvent>(OnAutoSaveRequested);
        _world.Events.Subscribe<QuestCompletedEvent>(OnQuestCompleted);
        _world.AddSystem(new AnimationSystem(_world.Entities));
        _floatingText = new FloatingTextSystem(_world.Entities, _world.Events, _camera, GraphicsDevice, _localization);
        _world.AddSystem(_floatingText);
        _cleanup = new EntityCleanupSystem(_world.Entities, _world.Events);
        _world.AddSystem(_cleanup);

        _hud = new HudRenderer(_world.Entities, GraphicsDevice, _localization, _items, _inventory, _quests);
        _renderer = new RenderSystem(_world.Entities, GraphicsDevice, _camera, _assets.GetTexture);
        _debugRenderer = new DebugRenderSystem(_world.Entities, GraphicsDevice, _camera);
        _states = new GameStateManager(this, _input);
        _states.SetCanContinue(_save.HasSave);
        _continueLabel = _localization.Get("menu.continue");
        _audio = new AudioService(_world.Entities, _world.Events, new SoundEffectOutput(_assets, Warn));

        _ui = new SpriteBatch(GraphicsDevice);
        _pixel = new Texture2D(GraphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });

        base.LoadContent();
    }

    protected override void Update(GameTime gameTime)
    {
        _input.Update();

        if (_input.IsDebugTogglePressed)
        {
            _debugRenderer.Toggle();
        }

        float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
        _states.Update(dt);

        base.Update(gameTime);
    }

    protected override void UnloadContent()
    {
        _world.Events.Unsubscribe<CampfireRestedEvent>(OnCampfireRested);
        _world.Events.Unsubscribe<AutoSaveRequestedEvent>(OnAutoSaveRequested);
        _world.Events.Unsubscribe<QuestCompletedEvent>(OnQuestCompleted);
        _death.Dispose();
        _audio.Dispose();
        _assets.Dispose();
        _loot.Dispose();
        _progression.Dispose();
        _quests.Dispose();
        _cleanup.Dispose();
        _floatingText.Dispose();
        _hud.Dispose();
        _debugRenderer.Dispose();
        _renderer.Dispose();
        _ui.Dispose();
        _pixel.Dispose();
        base.UnloadContent();
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(_backgroundColor);
        _states.Draw();

        base.Draw(gameTime);
    }

    /// <summary>
    /// Only the playing state advances the world; the picker and the pause screen freeze it. The player is created
    /// from the picked class on the first Playing frame, so the picker decides the stats and the defense style.
    /// </summary>
    public void OnStateUpdate(GameState state, float dt)
    {
        if (state == GameState.ClassSelect)
        {
            HandleContinue();
            return;
        }

        if (state != GameState.Playing)
        {
            return;
        }

        SpawnPlayerIfNeeded();
        _audio.Update(dt);

        // The open inventory overlay owns the input: the world stays frozen, so W/S cannot walk and E cannot talk.
        if (_hud.IsInventoryOpen)
        {
            _hud.Update(dt, _input);
            return;
        }

        _world.Update(dt);
        _renderer.Update(dt);
        _hud.Update(dt, _input);
    }

    /// <summary>
    /// Loads the save slot on the main menu and starts the run with the saved class (T5.3). A broken or empty slot
    /// disables the option and warns, so the picker still works.
    /// </summary>
    private void HandleContinue()
    {
        if (!_states.CanContinue || !_input.IsContinuePressed)
        {
            return;
        }

        SaveData? data = _save.Load();

        if (data is null
            || !Enum.TryParse(data.ClassId, ignoreCase: true, out PlayerClass savedClass)
            || !Enum.IsDefined(savedClass))
        {
            Warn($"Save slot '{_save.SaveFilePath}' cannot be continued; the class picker is used instead.");
            _states.SetCanContinue(false);
            return;
        }

        _pendingSave = data;
        _states.TrySelectClass((int)savedClass);
    }

    /// <summary>Adds the chosen class to the world once, then keeps the camera on it.</summary>
    private void SpawnPlayerIfNeeded()
    {
        if (_spawnedClass is not null)
        {
            return;
        }

        PlayerClass selected = _states.SelectedClass;
        Vector2 spawnPosition = new(ArenaWidth * 0.5f, ArenaHeight * 0.5f);
        int player = CreatePlayer(_world.Entities, spawnPosition, selected);
        _spawnedClass = selected;

        if (_pendingSave is not null)
        {
            if (_save.Apply(player, _pendingSave))
            {
                // The respawn point comes from the save, so a continued run wakes up at its campfire zone. A save
                // without a rest keeps the default zone instead of blanking it.
                if (!string.IsNullOrWhiteSpace(_pendingSave.LastCampfireZoneId))
                {
                    _lastCampfireZoneId = _pendingSave.LastCampfireZoneId;
                }
            }
            else
            {
                Warn("The save snapshot could not be applied; the player keeps its starting loadout.");
            }

            _pendingSave = null;
        }

        _death.SetFallbackRespawnPoint(spawnPosition);
        _camera.SnapTo(_world.Entities.GetPool<TransformComponent>().Get(player).Position);

        // Announce the starting zone once, so the ambience crossfades in and later systems hear the zone change.
        if (_zones.TryGetValue(PlayZoneId, out ZoneDefinition? zone))
        {
            _world.Events.Publish(new ZoneChangedEvent(PlayZoneId, zone.AmbientAudioKey));
        }
    }

    /// <summary>Draws the class picker, the frozen or running world, and the debug overlay on top.</summary>
    public void OnStateDraw(GameState state)
    {
        if (state == GameState.ClassSelect)
        {
            DrawClassPicker();

            if (_states.CanContinue)
            {
                _hud.DrawMenuOption(_continueLabel);
            }

            return;
        }

        _renderer.Draw();
        _floatingText.Draw();
        _debugRenderer.Draw();
        _hud.Draw();

        if (_death.IsPlayerDead)
        {
            _hud.DrawGameOver(_death.LastLostXp);
        }

        if (state == GameState.Paused)
        {
            DrawPauseOverlay();
        }
    }

    /// <summary>Three class boxes with a highlight on the current pick; keys 1, 2 and 3 choose.</summary>
    private void DrawClassPicker()
    {
        Viewport viewport = GraphicsDevice.Viewport;
        int count = GameStateManager.ClassCount;
        int totalWidth = (ClassPickerSize * count) + (ClassPickerGap * (count - 1));
        int left = (viewport.Width - totalWidth) / 2;
        int top = (viewport.Height - ClassPickerSize) / 2;

        _ui.Begin(samplerState: SamplerState.PointClamp);

        for (int i = 0; i < count; i++)
        {
            Rectangle box = new(
                left + (i * (ClassPickerSize + ClassPickerGap)),
                top,
                ClassPickerSize,
                ClassPickerSize);

            _ui.Draw(_pixel, box, RenderSystem.GetGreyboxColor(_classPickerKeys[i]));

            if (i == (int)_states.SelectedClass - 1)
            {
                DrawBorder(box, _classPickerSelectionColor, 3);
            }
        }

        _ui.End();
    }

    private void DrawPauseOverlay()
    {
        Viewport viewport = GraphicsDevice.Viewport;

        _ui.Begin(samplerState: SamplerState.PointClamp);
        _ui.Draw(_pixel, new Rectangle(0, 0, viewport.Width, viewport.Height), _pauseOverlayColor);
        _ui.End();
    }

    private void DrawBorder(Rectangle box, Color color, int thickness)
    {
        _ui.Draw(_pixel, new Rectangle(box.Left, box.Top, box.Width, thickness), color);
        _ui.Draw(_pixel, new Rectangle(box.Left, box.Bottom - thickness, box.Width, thickness), color);
        _ui.Draw(_pixel, new Rectangle(box.Left, box.Top, thickness, box.Height), color);
        _ui.Draw(_pixel, new Rectangle(box.Right - thickness, box.Top, thickness, box.Height), color);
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
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new ColliderComponent(
            new Rectangle(0, 0, PlayerColliderWidth, PlayerColliderHeight),
            Vector2.Zero,
            isSolid: false));
        entities.AddComponent(player, new SpriteComponent(_classPickerKeys[(int)playerClass - 1], SpriteComponent.DefaultFrameSize, Color.White));
        entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        entities.AddComponent(player, new SpriteAnimationComponent(AnimationClip.Idle));
        entities.AddComponent(player, stats);
        entities.AddComponent(player, new DefenseComponent(stats.DefensiveStyle));
        entities.AddComponent(player, new StealthComponent());
        entities.AddComponent(player, new InventoryComponent());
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
                GiveStartingItems(player, "HunterLongbow", 1);
                GiveStartingItems(player, "RaggedCloak", 1);
                GiveStartingItems(player, "WitchHunterCrossbow", 1);
                GiveStartingItems(player, "Lantern", 1);
                GiveStartingItems(player, "HealingDraught", 2);
                EquipStartingItem(player, "HunterLongbow");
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
    /// Attaches the lighting context of the play zone, so the stealth system can raise Dread in a dark zone.
    /// A missing zone file simply leaves the player without a zone component (AGENTS.md fallback rule).
    /// </summary>
    private void AddPlayerZone(EntityManager entities, int player)
    {
        if (_zones.TryGetValue(PlayZoneId, out ZoneDefinition? zone))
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
    /// Builds the closed test arena: four border walls, two interior obstacles and separated enemy clusters
    /// (wolves, bandits with an archer, ghouls) so inter-faction warfare, telegraphed attacks and ranged combat
    /// can be tested live. Missing enemy definitions are skipped with a single warning each.
    /// </summary>
    private static void CreateArena(EntityManager entities, IReadOnlyDictionary<string, EnemyDefinition> enemies)
    {
        float halfThickness = WallThickness * 0.5f;

        AddWall(entities, ArenaWidth * 0.5f, halfThickness, ArenaWidth, WallThickness);
        AddWall(entities, ArenaWidth * 0.5f, ArenaHeight - halfThickness, ArenaWidth, WallThickness);
        AddWall(entities, halfThickness, ArenaHeight * 0.5f, WallThickness, ArenaHeight);
        AddWall(entities, ArenaWidth - halfThickness, ArenaHeight * 0.5f, WallThickness, ArenaHeight);

        AddWall(entities, 520f, 500f, 180, 180);
        AddWall(entities, 1120f, 820f, 220, 120);

        for (int i = 0; i < _arenaEnemySpawns.Length; i++)
        {
            SpawnEnemy(entities, enemies, _arenaEnemySpawns[i].EnemyId, _arenaEnemySpawns[i].Position);
        }
    }

    /// <summary>
    /// Places the campfire hub near the arena spawn. Its sprite falls back to a warm greybox rectangle until the
    /// asset pipeline supplies <c>world/campfire</c> art (AGENTS.md fallback rule).
    /// </summary>
    private static void CreateCampfire(EntityManager entities, Vector2 position)
    {
        int campfire = entities.CreateEntity();

        entities.AddComponent(campfire, new TransformComponent(position));
        entities.AddComponent(campfire, new FactionComponent(Faction.NeutralNPC));
        entities.AddComponent(campfire, new SpriteComponent("world/campfire", new Point(48, 48), new Color(240, 150, 60)));
        entities.AddComponent(campfire, new CampfireComponent("CampOfVaelmoor", PlayZoneId));
    }

    /// <summary>Destroys the living arena enemies and spawns the zone again when the player rests at a campfire.</summary>
    private void OnCampfireRested(CampfireRestedEvent evt)
    {
        if (_world.Entities.GetPool<CampfireComponent>().TryGet(evt.CampfireEntity, out CampfireComponent restedCampfire)
            && !string.IsNullOrWhiteSpace(restedCampfire.ZoneId))
        {
            _lastCampfireZoneId = restedCampfire.ZoneId;
        }

        if (!evt.RespawnsZoneEnemies)
        {
            return;
        }

        ComponentPool<FactionComponent> factions = _world.Entities.GetPool<FactionComponent>();
        ReadOnlySpan<int> ids = factions.Entities;
        _respawnScratch.Clear();

        for (int i = 0; i < ids.Length; i++)
        {
            int entity = ids[i];
            Faction faction = factions.Get(entity).Faction;

            if (faction is Faction.HostileBeast or Faction.HostileBandit or Faction.HostileMonster)
            {
                _respawnScratch.Add(entity);
            }
        }

        for (int i = 0; i < _respawnScratch.Count; i++)
        {
            _world.Entities.DestroyEntity(_respawnScratch[i]);
        }

        _respawnScratch.Clear();

        for (int i = 0; i < _arenaEnemySpawns.Length; i++)
        {
            SpawnEnemy(_world.Entities, _enemies, _arenaEnemySpawns[i].EnemyId, _arenaEnemySpawns[i].Position);
        }
    }

    /// <summary>Writes the save slot after a rest at a campfire with auto-save (T5.3).</summary>
    private void OnAutoSaveRequested(AutoSaveRequestedEvent evt)
    {
        if (!_save.Save(evt.PlayerId, _lastCampfireZoneId))
        {
            Warn($"Auto-save at campfire {evt.CampfireEntity} failed.");
        }
    }

    /// <summary>Writes the save slot after a quest hand-in, so completed quests survive a restart (T5.3).</summary>
    private void OnQuestCompleted(QuestCompletedEvent evt)
    {
        if (!_save.Save(evt.PlayerId, _lastCampfireZoneId))
        {
            Warn($"Auto-save after quest '{evt.QuestId}' failed.");
        }
    }

    /// <summary>
    /// Places the quest givers near the arena spawn. Their names are localization keys and their quest ids point
    /// into <c>quests.json</c>; a quest that failed to load simply leaves the NPC without a hand-in.
    /// </summary>
    private static void CreateQuestGivers(EntityManager entities)
    {
        SpawnNpc(entities, new Vector2(680f, 700f), "Warden", "npc.warden.name", "HuntTheDireWolves");
        SpawnNpc(entities, new Vector2(920f, 700f), "Quartermaster", "npc.quartermaster.name", "BreakTheBandits");
        SpawnNpc(entities, new Vector2(800f, 800f), "MossWitch", "npc.mossWitch.name", "GatherGraveMoss");
    }

    /// <summary>
    /// Builds a neutral, solid NPC with a greybox sprite, so it blocks movement and is drawn at its center
    /// (center-origin rule) until the asset pipeline supplies <c>npc/{id}</c> art.
    /// </summary>
    private static void SpawnNpc(EntityManager entities, Vector2 position, string npcId, string nameKey, string questId)
    {
        int npc = entities.CreateEntity();

        entities.AddComponent(npc, new TransformComponent(position));
        entities.AddComponent(npc, new FactionComponent(Faction.NeutralNPC));
        entities.AddComponent(npc, new ColliderComponent(NpcColliderWidth, NpcColliderHeight, isSolid: true));
        entities.AddComponent(npc, new SpriteComponent("npc/" + npcId.ToLowerInvariant()));
        entities.AddComponent(npc, new SpriteAnimationComponent(AnimationClip.Idle));
        entities.AddComponent(npc, new NPCComponent(npcId, nameKey, questId));
    }

    private static void SpawnEnemy(EntityManager entities, IReadOnlyDictionary<string, EnemyDefinition> enemies, string enemyId, Vector2 position)
    {
        if (!enemies.TryGetValue(enemyId, out EnemyDefinition? definition))
        {
            Warn($"Enemy '{enemyId}' is missing from the enemy data; the arena spawn is skipped.");
            return;
        }

        DataLoader.SpawnEnemy(entities, definition, position);
    }

    private static void Warn(string message)
    {
        System.Diagnostics.Debug.WriteLine("[VaelmoorGame] " + message);
    }

    /// <summary>
    /// Adds a solid block whose transform sits at its geometric center (center-origin rule), so its collider
    /// and its sprite cover exactly the same pixels.
    /// </summary>
    private static void AddWall(EntityManager entities, float centerX, float centerY, int width, int height)
    {
        int wall = entities.CreateEntity();

        entities.AddComponent(wall, new TransformComponent(new Vector2(centerX, centerY)));
        entities.AddComponent(wall, new ColliderComponent(
            new Rectangle(0, 0, width, height),
            Vector2.Zero,
            isSolid: true));
        entities.AddComponent(wall, new SpriteComponent(WallTextureKey, new Point(width, height), _wallTint));
    }
}
