using System.Diagnostics;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.Tests.Services;

using Xunit;

namespace Vaelmoor.Tests.Integration;

/// <summary>
/// End-to-end headless campaign smoke tests (T8.5): boots the real JSON data, zone PNG layouts and deterministic
/// ECS system order without a <c>GraphicsDevice</c>, then walks the full loop from the camp to the Mire Sovereign,
/// the victory summary event and the first Ashen Pilgrimage cycle. The steady-state update also guards the
/// zero-allocation rule of AGENTS.md.
/// </summary>
public sealed class CampaignSmokeTests
{
    private const string StartZoneId = "VaelmoorCamp";
    private const string WoodsZoneId = "CursedWoods";
    private const string SwampZoneId = "AshSwamp";
    private const float FrameTime = 0.016f;
    private static readonly string[] _shortcutIds = { "CursedWoodsGate" };

    [Fact]
    public void BootsInCampEquipsTheVanguardLoadoutAndTransitionsToAshSwamp()
    {
        using CampaignWorld world = new();

        Assert.Equal(StartZoneId, world.ZoneTransitions.ActiveZoneId);
        Assert.Equal(StartZoneId, world.PlayerZone.ZoneId);
        Assert.True(world.PlayerZone.IsSafe);

        EquipmentComponent equipment = world.Entities.GetPool<EquipmentComponent>().Get(world.Player);
        Assert.Equal("RustyBlade", equipment.MainHandItemId);
        Assert.Equal("IronShield", equipment.OffHandItemId);
        Assert.Equal("RaggedCloak", equipment.ArmorItemId);

        InventoryComponent inventory = world.Entities.GetPool<InventoryComponent>().Get(world.Player);
        Assert.Contains(inventory.Items, slot => slot.ItemId == "Lantern" && slot.Quantity == 1);
        Assert.Contains(inventory.Items, slot => slot.ItemId == "HealingDraught" && slot.Quantity == 2);
        Assert.False(world.Entities.GetPool<RangedWeaponComponent>().Contains(world.Player));

        Assert.True(world.MovePlayerOntoPortal(WoodsZoneId));
        world.ZoneTransitionSystem.Update(0f);

        Assert.Equal(WoodsZoneId, world.ZoneTransitions.ActiveZoneId);
        Assert.Equal(WoodsZoneId, world.PlayerZone.ZoneId);
        Assert.Equal(1, world.ZoneTransitionSystem.TransitionCount);
        Assert.True(world.ZoneTransitionSystem.IsCoolingDown);

        world.AdvancePortalCooldown();
        Assert.False(world.ZoneTransitionSystem.IsCoolingDown);

        // The AshSwamp portal stays sealed until the MossWitch chain is done (T11.6).
        Assert.True(world.MovePlayerOntoPortal(SwampZoneId));
        world.ZoneTransitionSystem.Update(0f);
        Assert.Equal(WoodsZoneId, world.ZoneTransitions.ActiveZoneId);
        Assert.Equal(1, world.ZoneTransitionSystem.TransitionCount);
        Assert.Contains(world.PropMessages, message => message.Kind == WorldPropMessageKind.PortalLocked);

        // Leave the portal, finish GatherGraveMoss and walk through again.
        world.MovePlayerAwayFromPortals();
        world.ZoneTransitionSystem.Update(0f);
        Assert.True(world.Quests.AcceptQuest("GatherGraveMoss"));
        world.Events.Publish(new ItemCollectedEvent(world.Player, "GraveMoss", 2));
        Assert.True(world.Quests.TryTurnIn("GatherGraveMoss", out _));

        Assert.True(world.MovePlayerOntoPortal(SwampZoneId));
        world.ZoneTransitionSystem.Update(0f);

        Assert.Equal(SwampZoneId, world.ZoneTransitions.ActiveZoneId);
        Assert.Equal(SwampZoneId, world.PlayerZone.ZoneId);
        Assert.Equal(2, world.ZoneTransitionSystem.TransitionCount);
        Assert.True(world.ZoneTransitions.LastSpawnResult.EnemyCount > 0);
        Assert.NotEqual(EntityManager.InvalidEntity, world.FindBoss());
        Assert.Contains(world.PropMessages, message => message.Kind == WorldPropMessageKind.BossArenaWarning);
        Assert.Empty(world.Warnings);
    }

    [Fact]
    public void DefeatingTheMireSovereignDropsSwampHeartAndHeartBranchTurnInEndsTheCampaign()
    {
        using CampaignWorld world = new();

        Assert.True(world.Quests.AcceptQuest("GatherGraveMoss"));
        world.Events.Publish(new ItemCollectedEvent(world.Player, "GraveMoss", 2));
        Assert.True(world.Quests.TryTurnIn("GatherGraveMoss", out _));
        Assert.True(world.Quests.AcceptQuest("HeartOfTheMire"));

        Assert.True(world.ZoneTransitions.LoadZone(SwampZoneId, "from_woods", world.Player));
        int boss = world.FindBoss();
        Assert.NotEqual(EntityManager.InvalidEntity, boss);

        int wolf = DataLoader.SpawnEnemy(world.Entities, world.Enemies["DireWolf"], new Vector2(120f, 120f), 0);
        world.Events.Publish(new HitDefendedEvent(world.Player, wolf, DefenseOutcome.Parried));
        world.Events.Publish(new EntityDiedEvent(wolf, world.Player));
        world.Telemetry.Update(12.5f);

        Assert.Empty(world.Victories);
        Assert.False(world.Save.HasCompletedCampaign);

        world.Entities.GetPool<StatsComponent>().Get(boss).CurrentHealth = 0f;
        world.Events.Publish(new EntityDiedEvent(boss, world.Player));
        world.Events.Publish(new EntityDiedEvent(boss, world.Player));

        // Boss death alone ends nothing; it drops the heart and publishes BossDefeatedEvent.
        Assert.Empty(world.Victories);
        Assert.False(world.Telemetry.HasVictory);
        Assert.False(world.Save.HasCompletedCampaign);

        int drop = world.FindDrop("SwampHeart");
        Assert.NotEqual(EntityManager.InvalidEntity, drop);
        world.Entities.GetPool<TransformComponent>().Get(world.Player).Position =
            world.Entities.GetPool<TransformComponent>().Get(drop).Position;
        world.World.Update(FrameTime);
        Assert.Equal(QuestState.ReadyToTurnIn, world.Quests.GetState("HeartOfTheMire"));

        Assert.True(world.Quests.TryResolveBranch(world.Player, "HeartOfTheMire", "A"));
        world.Events.Publish(new QuestCompletedEvent(world.Player, "HeartOfTheMire", branchConfirmed: true));
        world.Events.Publish(new QuestCompletedEvent(world.Player, "HeartOfTheMire", branchConfirmed: true));

        CampaignVictoryEvent victory = Assert.Single(world.Victories);
        Assert.Equal(0, victory.NewGamePlusCycle);
        Assert.Equal(2, victory.EnemiesSlain);
        Assert.Equal(1, victory.ParriesLanded);
        Assert.True(victory.PlayTimeSeconds >= 12.5f);

        Assert.True(world.Save.HasCompletedCampaign);
        Assert.Equal(0, world.Save.NewGamePlusCycle);

        SaveData snapshot = Assert.IsType<SaveData>(world.Save.Capture(world.Player, SwampZoneId));
        Assert.True(snapshot.HasCompletedCampaign);
        Assert.Equal(2, snapshot.EnemiesSlain);
        Assert.Equal(1, snapshot.ParriesLanded);

        SaveData next = Assert.IsType<SaveData>(world.Save.CreateNewGamePlusSave(world.Player));
        Assert.Equal(1, next.NewGamePlusCycle);
        Assert.True(next.HasCompletedCampaign);
    }

    [Fact]
    public void LockedArenaSpawnsNoBossAndBossDeathBeforeAcceptanceStillCompletesAfterTakingTheQuest()
    {
        using CampaignWorld world = new();

        // Without the MossWitch chain the arena spawns no boss and shows no warning.
        Assert.True(world.ZoneTransitions.LoadZone(SwampZoneId, "from_woods", world.Player));
        Assert.Equal(EntityManager.InvalidEntity, world.FindBoss());
        Assert.DoesNotContain(world.PropMessages, message => message.Kind == WorldPropMessageKind.BossArenaWarning);

        // Unlock the arena, enter it and kill the boss before accepting HeartOfTheMire.
        Assert.True(world.Quests.AcceptQuest("GatherGraveMoss"));
        world.Events.Publish(new ItemCollectedEvent(world.Player, "GraveMoss", 2));
        Assert.True(world.Quests.TryTurnIn("GatherGraveMoss", out _));
        Assert.True(world.ZoneTransitions.LoadZone(SwampZoneId, "from_woods", world.Player));
        int boss = world.FindBoss();
        Assert.NotEqual(EntityManager.InvalidEntity, boss);
        Assert.Contains(world.PropMessages, message => message.Kind == WorldPropMessageKind.BossArenaWarning);

        world.Entities.GetPool<StatsComponent>().Get(boss).CurrentHealth = 0f;
        world.Events.Publish(new EntityDiedEvent(boss, world.Player));
        Assert.Empty(world.Victories);
        Assert.False(world.Save.HasCompletedCampaign);

        int drop = world.FindDrop("SwampHeart");
        Assert.NotEqual(EntityManager.InvalidEntity, drop);
        world.Entities.GetPool<TransformComponent>().Get(world.Player).Position =
            world.Entities.GetPool<TransformComponent>().Get(drop).Position;
        world.World.Update(FrameTime);

        // Accepting the quest after picking up the heart counts it once, with no duplicate.
        Assert.True(world.Quests.AcceptQuest("HeartOfTheMire"));
        Assert.Equal(QuestState.ReadyToTurnIn, world.Quests.GetState("HeartOfTheMire"));
        InventoryComponent inventory = world.Entities.GetPool<InventoryComponent>().Get(world.Player);
        int hearts = 0;

        for (int i = 0; i < inventory.Items.Count; i++)
        {
            if (inventory.Items[i].ItemId == "SwampHeart")
            {
                hearts += inventory.Items[i].Quantity;
            }
        }

        Assert.Equal(1, hearts);
        Assert.True(world.Quests.TryResolveBranch(world.Player, "HeartOfTheMire", "B"));
        world.Events.Publish(new QuestCompletedEvent(world.Player, "HeartOfTheMire", branchConfirmed: true));
        Assert.Single(world.Victories);
        Assert.True(world.Save.HasCompletedCampaign);
    }

    [Fact]
    public void AshenPilgrimageCarriesProgressResetsRunStateAndScalesEnemies()
    {
        using CampaignWorld world = new();

        ref StatsComponent stats = ref world.Entities.GetPool<StatsComponent>().Get(world.Player);
        stats.Level = 4;
        stats.CurrentXP = 120;
        stats.NextLevelXP = 340;
        stats.Strength = 18;
        stats.Dexterity = 10;
        stats.Vitality = 18;
        stats.Endurance = 14;
        stats.MaxHealth = 220f;
        stats.CurrentHealth = 180f;
        stats.MaxStamina = 120f;
        stats.CurrentStamina = 90f;
        stats.CurrentDread = 72f;
        stats.LanternFuel = 18f;

        SkillComponent skills = world.Entities.GetPool<SkillComponent>().Get(world.Player);
        skills.UnspentAttributePoints = 2;
        skills.UnspentSkillPoints = 1;
        skills.UnlockedSkills["swordMastery"] = 2;

        InventoryComponent inventory = world.Entities.GetPool<InventoryComponent>().Get(world.Player);
        inventory.Gold = 450;
        inventory.EquippedRelicId = "ExecutionersIronBrand";

        for (int i = 0; i < inventory.Items.Count; i++)
        {
            if (inventory.Items[i].ItemId == "RustyBlade")
            {
                inventory.Items[i] = new InventorySlot("RustyBlade", 1, 2);
            }
        }

        Assert.True(world.Inventory.EquipItem(world.Player, "RustyBlade"));
        Assert.True(world.Quests.AcceptQuest("HuntTheDireWolves"));
        world.Quests.SetWorldFlag("warden_trusted");
        world.WorldProps.RestoreUnlockedShortcuts(_shortcutIds);
        world.Bestiary.RestoreKnowledge(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["DireWolf"] = 7,
        });
        world.Telemetry.Restore(3, 1, 20f);

        SaveData next = Assert.IsType<SaveData>(world.Save.CreateNewGamePlusSave(world.Player));

        Assert.Equal(1, next.NewGamePlusCycle);
        Assert.True(next.HasCompletedCampaign);
        Assert.Equal(StartZoneId, next.LastCampfireZoneId);
        Assert.Equal("Vanguard", next.ClassId);
        Assert.Equal(4, next.Level);
        Assert.Equal(120, next.CurrentXP);
        Assert.Equal(18, next.Attributes.Strength);
        Assert.Equal(10, next.Attributes.Dexterity);
        Assert.Equal(18, next.Attributes.Vitality);
        Assert.Equal(14, next.Attributes.Endurance);
        Assert.Equal(2, next.UnspentAttributePoints);
        Assert.Equal(1, next.UnspentSkillPoints);
        Assert.Equal(2, next.UnlockedSkills["swordMastery"]);
        Assert.Equal(450, next.Gold);
        Assert.Equal("RustyBlade", next.EquippedItems.MainHandItemId);
        Assert.Equal("IronShield", next.EquippedItems.OffHandItemId);
        Assert.Equal("RaggedCloak", next.EquippedItems.ArmorItemId);
        Assert.Equal("ExecutionersIronBrand", next.EquippedRelicId);
        Assert.Contains(next.InventoryItems, slot => slot.ItemId == "RustyBlade" && slot.UpgradeLevel == 2);
        Assert.Contains(next.InventoryItems, slot => slot.ItemId == "HealingDraught" && slot.Quantity == 2);
        Assert.Equal(7, next.BestiaryKnowledge["DireWolf"]);
        Assert.Empty(next.ActiveQuests);
        Assert.Empty(next.CompletedQuestIds);
        Assert.Empty(next.WorldFlags);
        Assert.Empty(next.UnlockedShortcuts);
        Assert.Empty(next.ResolvedBranches);
        Assert.Equal(0f, next.CurrentDread, 3);
        Assert.Equal(StatsComponent.MaxLanternFuel, next.LanternFuel, 3);
        Assert.Equal(220f, next.CurrentHealth, 3);
        Assert.Equal(220f, next.MaxHealth, 3);
        Assert.Equal(0, next.EnemiesSlain);
        Assert.Equal(0, next.ParriesLanded);
        Assert.Equal(0f, next.PlayTimeSeconds);
        Assert.Equal(1, world.Save.NewGamePlusCycle);
        Assert.Equal(1, world.Telemetry.NewGamePlusCycle);
        Assert.Equal(0, world.Telemetry.EnemiesSlain);

        SaveData persisted = Assert.IsType<SaveData>(world.Save.Load());
        Assert.Equal(1, persisted.NewGamePlusCycle);
        Assert.True(persisted.HasCompletedCampaign);
        Assert.Equal(StartZoneId, persisted.LastCampfireZoneId);

        Assert.True(world.Save.Apply(world.Player, next));
        Assert.Empty(world.Quests.ActiveQuests);
        Assert.Empty(world.Quests.CompletedQuestIds);
        Assert.Empty(world.Quests.WorldFlags);
        Assert.Empty(world.Quests.ResolvedBranches);
        Assert.Empty(world.WorldProps.UnlockedShortcuts);
        Assert.Equal(0f, stats.CurrentDread, 3);
        Assert.Equal(StatsComponent.MaxLanternFuel, stats.LanternFuel, 3);
        Assert.Equal(7, world.Bestiary.GetKnowledge("DireWolf"));
        EquipmentComponent equipment = world.Entities.GetPool<EquipmentComponent>().Get(world.Player);
        Assert.Equal(2, equipment.MainHandUpgradeLevel);

        world.ZoneTransitions.NewGamePlusCycle = world.Save.NewGamePlusCycle;
        Assert.True(world.Quests.AcceptQuest("GatherGraveMoss"));
        world.Events.Publish(new ItemCollectedEvent(world.Player, "GraveMoss", 2));
        Assert.True(world.Quests.TryTurnIn("GatherGraveMoss", out _));
        Assert.True(world.ZoneTransitions.LoadZone(SwampZoneId, "from_woods", world.Player));
        int boss = world.FindBoss();
        StatsComponent bossStats = world.Entities.GetPool<StatsComponent>().Get(boss);
        Assert.Equal(450f * 1.35f, bossStats.MaxHealth, 3);
        Assert.Equal(bossStats.MaxHealth, bossStats.CurrentHealth, 3);
        Assert.Equal(1.25f, bossStats.AllDamageMultiplier, 3);
        Assert.Equal(1.50f, bossStats.GoldDropMultiplier, 3);

        int wolf = DataLoader.SpawnEnemy(
            world.Entities,
            world.Enemies["DireWolf"],
            new Vector2(200f, 200f),
            world.ZoneTransitions.NewGamePlusCycle);
        StatsComponent wolfStats = world.Entities.GetPool<StatsComponent>().Get(wolf);
        Assert.Equal(60f * 1.35f, wolfStats.MaxHealth, 3);
        Assert.Equal(60f * 1.35f, wolfStats.CurrentHealth, 3);
        Assert.Equal(1.25f, wolfStats.AllDamageMultiplier, 3);
        Assert.Equal(35, wolfStats.XPReward);
        Assert.Empty(world.Warnings);
    }

    [Fact]
    public void SteadyStateWorldUpdateAllocatesNothing()
    {
        using CampaignWorld world = new();

        for (int i = 0; i < 120; i++)
        {
            world.World.Update(FrameTime);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 60; i++)
        {
            world.World.Update(FrameTime);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    /// <summary>
    /// The non-graphics half of <see cref="VaelmoorGame"/>: real data loaders, PNG zone layouts, deterministic
    /// system registration and a Vanguard player with its starting loadout. Owns every disposable service.
    /// </summary>
    private sealed class CampaignWorld : IDisposable
    {
        private const float PlayerSpeed = 180f;
        private const int PlayerColliderWidth = 28;
        private const int PlayerColliderHeight = 22;

        private readonly string _saveDirectory;
        private readonly EntityManager _entities = new();
        private readonly EventBus _events = new();
        private readonly World _world;
        private readonly InputService _input;
        private readonly Camera2D _camera = new();
        private readonly List<string> _warnings = new();
        private readonly List<CampaignVictoryEvent> _victories = new();
        private readonly List<WorldPropMessageEvent> _propMessages = new();
        private readonly IReadOnlyDictionary<string, ClassDefinition> _classes;
        private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;
        private readonly IReadOnlyDictionary<string, ZoneDefinition> _zones;
        private readonly IReadOnlyDictionary<string, DropTableDefinition> _dropTables;
        private readonly IReadOnlyDictionary<string, QuestDefinition> _questDefinitions;
        private readonly IReadOnlyDictionary<string, ItemDefinition> _items;
        private readonly IReadOnlyDictionary<string, ShopDefinition> _shops;
        private readonly UpgradeCatalog _upgrades;
        private readonly SkillCatalog _skills;
        private readonly BestiaryService _bestiary;
        private readonly InventoryService _inventory;
        private readonly QuestService _quests;
        private readonly WorldPropSystem _worldProps;
        private readonly LootSystem _loot;
        private readonly ProgressionSystem _progression;
        private readonly RunTelemetry _telemetry;
        private readonly SaveService _save;
        private readonly CampfireSystem _campfire;
        private readonly ZoneTransitionService _zoneTransitions;
        private readonly ZoneTransitionSystem _zoneTransitionSystem;
        private readonly PlayerDeathSystem _death;
        private readonly EntityCleanupSystem _cleanup;

        public CampaignWorld()
        {
            _saveDirectory = Path.Combine(Path.GetTempPath(), "vaelmoor-campaign-smoke-" + Guid.NewGuid().ToString("N"));
            _world = new World(_entities, _events);
            _input = new InputService(new IdleInputSource());
            _classes = DataLoader.LoadClasses(_warnings.Add);
            _enemies = DataLoader.LoadEnemies(_warnings.Add);
            _zones = ZoneLoaderService.LoadZones(_warnings.Add);
            _dropTables = DropTableLoader.LoadDropTables(_warnings.Add);
            _questDefinitions = QuestLoader.LoadQuests(_warnings.Add);
            _skills = SkillLoader.LoadSkills(_warnings.Add);
            _items = ItemLoader.LoadItems(_warnings.Add);
            _shops = ShopService.LoadShops(_warnings.Add);
            _upgrades = UpgradeCatalog.Load(_warnings.Add);

            _bestiary = new BestiaryService(_entities, _events);
            _inventory = new InventoryService(_entities, _items, _upgrades, RelicCatalog.Default);
            _quests = new QuestService(_entities, _events, _questDefinitions, _enemies);
            _worldProps = new WorldPropSystem(_entities, _events, _input, _bestiary);
            _loot = new LootSystem(_entities, _events, _enemies, _dropTables, _input, new Random(1337), _items);
            _progression = new ProgressionSystem(_entities, _events, _enemies, _skills);
            _telemetry = new RunTelemetry(_entities, _events, _quests);
            _save = new SaveService(
                _entities,
                _quests,
                _inventory,
                saveDirectory: _saveDirectory,
                warningSink: _warnings.Add,
                worldProps: _worldProps,
                bestiary: _bestiary,
                telemetry: _telemetry,
                events: _events);
            _campfire = new CampfireSystem(_entities, _events, _input);
            _death = new PlayerDeathSystem(_entities, _events, _input);
            _cleanup = new EntityCleanupSystem(_entities, _events);
            _zoneTransitions = new ZoneTransitionService(
                _entities,
                _events,
                _zones,
                _enemies,
                LoadLayoutHeadless,
                _warnings.Add,
                _quests);
            _zoneTransitionSystem = new ZoneTransitionSystem(_entities, _zoneTransitions, _input, _camera, _events, _quests);

            _events.Subscribe<CampaignVictoryEvent>(_victories.Add);
            _events.Subscribe<WorldPropMessageEvent>(_propMessages.Add);

            if (!_zoneTransitions.LoadZone(StartZoneId, "default", EntityManager.InvalidEntity))
            {
                throw new InvalidOperationException("The shipped VaelmoorCamp zone could not be loaded.");
            }

            ActionStateSystem actionStates = new(_entities, _input, _events);
            _world.AddSystem(new AISystem(_entities, actionStates));
            _world.AddSystem(new BossSystem(_entities, _events));
            _world.AddSystem(new StealthSystem(_entities, _input, _items, _events));
            _world.AddSystem(new DreadHallucinationSystem(_entities, _events));
            _world.AddSystem(actionStates);
            _world.AddSystem(new MovementSystem(_entities, _input));
            _world.AddSystem(new CollisionSystem(_entities));
            _world.AddSystem(_worldProps);
            _world.AddSystem(new MeleeCombatSystem(_entities, _events, _camera, _items));
            _world.AddSystem(new DefenseSystem(_entities, _events, _input));
            _world.AddSystem(new ProjectileSystem(_entities, _events, _items));
            _world.AddSystem(_loot);
            _world.AddSystem(_progression);
            _world.AddSystem(_telemetry);
            _world.AddSystem(_campfire);
            _world.AddSystem(new InteractionSystem(_entities, _events, _input, _quests, _progression, _items));
            _world.AddSystem(_zoneTransitionSystem);
            _world.AddSystem(_death);
            _world.AddSystem(new AnimationSystem(_entities, _events));
            _world.AddSystem(_cleanup);

            Player = CreatePlayer(_zoneTransitions.SpawnPoint);
        }

        public EntityManager Entities => _entities;

        public EventBus Events => _events;

        public World World => _world;

        public int Player { get; }

        public ZoneTransitionService ZoneTransitions => _zoneTransitions;

        public ZoneTransitionSystem ZoneTransitionSystem => _zoneTransitionSystem;

        public ZoneComponent PlayerZone => _entities.GetPool<ZoneComponent>().Get(Player);

        public SaveService Save => _save;

        public RunTelemetry Telemetry => _telemetry;

        public InventoryService Inventory => _inventory;

        public QuestService Quests => _quests;

        public WorldPropSystem WorldProps => _worldProps;

        public BestiaryService Bestiary => _bestiary;

        public IReadOnlyList<CampaignVictoryEvent> Victories => _victories;

        public IReadOnlyList<WorldPropMessageEvent> PropMessages => _propMessages;

        public IReadOnlyDictionary<string, EnemyDefinition> Enemies => _enemies;

        public IReadOnlyList<string> Warnings => _warnings;

        public int FindBoss()
        {
            ComponentPool<BossComponent> bosses = _entities.GetPool<BossComponent>();
            return bosses.Entities.Length > 0 ? bosses.Entities[0] : EntityManager.InvalidEntity;
        }

        public bool MovePlayerOntoPortal(string targetZoneId)
        {
            ComponentPool<ZonePortalComponent> portals = _entities.GetPool<ZonePortalComponent>();
            ComponentPool<TransformComponent> transforms = _entities.GetPool<TransformComponent>();

            for (int i = 0; i < portals.Entities.Length; i++)
            {
                int portalEntity = portals.Entities[i];

                if (string.Equals(portals.Get(portalEntity).TargetZoneId, targetZoneId, StringComparison.OrdinalIgnoreCase)
                    && transforms.Contains(portalEntity))
                {
                    transforms.Get(Player).Position = transforms.Get(portalEntity).Position;
                    return true;
                }
            }

            return false;
        }

        public void MovePlayerAwayFromPortals()
        {
            _entities.GetPool<TransformComponent>().Get(Player).Position = new Vector2(-9999f, -9999f);
        }

        public int FindDrop(string itemId)
        {
            ComponentPool<WorldDropComponent> drops = _entities.GetPool<WorldDropComponent>();
            ReadOnlySpan<int> entities = drops.Entities;

            for (int i = 0; i < entities.Length; i++)
            {
                if (string.Equals(drops.Get(entities[i]).ItemId, itemId, StringComparison.OrdinalIgnoreCase))
                {
                    return entities[i];
                }
            }

            return EntityManager.InvalidEntity;
        }

        public void AdvancePortalCooldown()
        {
            _zoneTransitionSystem.Update(ZoneTransitionSystem.TransitionCooldownSeconds + 0.1f);
        }

        public void Dispose()
        {
            _cleanup.Dispose();
            _death.Dispose();
            _quests.Dispose();
            _bestiary.Dispose();
            _loot.Dispose();
            _progression.Dispose();
            _telemetry.Dispose();
            _save.Dispose();

            if (Directory.Exists(_saveDirectory))
            {
                Directory.Delete(_saveDirectory, recursive: true);
            }
        }

        private static ZoneMapLayout? LoadLayoutHeadless(ZoneDefinition zone)
        {
            string direct = Path.Combine(AppContext.BaseDirectory, zone.MapPath);
            string path = File.Exists(direct)
                ? direct
                : Path.Combine(
                    AppContext.BaseDirectory,
                    AssetManager.ContentFolderName,
                    AssetManifest.RawContentFolderName,
                    zone.MapPath);

            if (!File.Exists(path))
            {
                return null;
            }

            Color[] pixels = PngMapReader.Read(path, out int width, out int height);
            return ZoneLoaderService.ParseLayout(pixels, width, height);
        }

        private int CreatePlayer(Vector2 position)
        {
            ClassDefinition vanguard = _classes["Vanguard"];
            StatsComponent stats = DataLoader.CreateStats(vanguard);
            int player = _entities.CreateEntity();

            _entities.AddComponent(player, new TransformComponent(position));
            _entities.AddComponent(player, new VelocityComponent(PlayerSpeed));
            _entities.AddComponent(player, new PlayerTagComponent());
            _entities.AddComponent(player, new FactionComponent(Faction.Player));
            _entities.AddComponent(player, new ColliderComponent(
                new Rectangle(0, 0, PlayerColliderWidth, PlayerColliderHeight),
                Vector2.Zero,
                isSolid: false));
            _entities.AddComponent(player, new SpriteComponent("player/vanguard", SpriteComponent.DefaultFrameSize, Color.White));
            _entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
            _entities.AddComponent(player, new SpriteAnimationComponent(AnimationClip.Idle));
            _entities.AddComponent(player, stats);
            _entities.AddComponent(player, new DefenseComponent(stats.DefensiveStyle) { GuardCapable = true });
            _entities.AddComponent(player, new VisualTransformComponent("wpn_sword", "shd_iron"));
            _entities.AddComponent(player, new StealthComponent());
            _entities.AddComponent(player, new HallucinationComponent((uint)player ^ HallucinationComponent.DefaultSeed));
            _entities.AddComponent(player, new InventoryComponent { Gold = Math.Max(vanguard.StartingGold, 0) });
            _entities.AddComponent(player, new EquipmentComponent());
            _entities.AddComponent(player, new SkillComponent());

            if (_zoneTransitions.ActiveZone is ZoneDefinition activeZone)
            {
                _entities.AddComponent(player, ZoneLoaderService.CreateZoneComponent(activeZone));
            }

            InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
            inventory.Items.Add(new InventorySlot("RustyBlade", 1));
            inventory.Items.Add(new InventorySlot("IronShield", 1));
            inventory.Items.Add(new InventorySlot("RaggedCloak", 1));
            inventory.Items.Add(new InventorySlot("Lantern", 1));
            inventory.Items.Add(new InventorySlot("HealingDraught", 2));

            if (!_inventory.EquipItem(player, "RustyBlade")
                || !_inventory.EquipItem(player, "IronShield")
                || !_inventory.EquipItem(player, "RaggedCloak"))
            {
                _warnings.Add("The Vanguard starting loadout could not be equipped.");
            }

            return player;
        }
    }

    private sealed class IdleInputSource : IInputSource
    {
        public InputSnapshot Poll()
        {
            return default;
        }
    }
}
