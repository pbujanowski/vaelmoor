using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class BossEncounterTests
{
    private const float FrameTime = 1f / 60f;

    [Fact]
    public void TransitionToPhase2AtHalfHealthActivatesAbyssalCarapace()
    {
        EntityManager entities = new();
        EventBus events = new();
        BossSystem system = new(entities, events);

        int boss = entities.CreateEntity();
        entities.AddComponent(boss, new TransformComponent(Vector2.Zero));
        entities.AddComponent(boss, new StatsComponent("TheMireSovereign", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 200f,
            MaxHealth = 450f,
        });
        entities.AddComponent(boss, new BossComponent("boss.mire_sovereign.name", 1, 0.5f));

        system.Update(FrameTime);

        BossComponent bossData = entities.GetPool<BossComponent>().Get(boss);
        Assert.Equal(2, bossData.CurrentPhase);
        Assert.Equal(BossSystem.AbyssalCarapaceDamageMultiplier, BossSystem.GetDamageMultiplier(in bossData), 3);
    }

    [Fact]
    public void LightExposureOpensWeakPointOnlyWhenLanternLitAndInRange()
    {
        EntityManager entities = new();
        EventBus events = new();
        BossSystem system = new(entities, events);

        int boss = entities.CreateEntity();
        entities.AddComponent(boss, new TransformComponent(Vector2.Zero));
        entities.AddComponent(boss, new StatsComponent("TheMireSovereign", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 450f,
            MaxHealth = 450f,
        });
        entities.AddComponent(boss, new BossComponent("boss.mire_sovereign.name", 1, 0.5f));

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StealthComponent(isLanternLit: true));
        entities.AddComponent(player, new ZoneComponent(
            "AshSwamp",
            ZoneKind.Dark,
            "zone_swamp_ground",
            "wall_swamp",
            "ambient_swamp",
            ambientDarkness: 0.75f,
            lanternLightRadius: 240f,
            unlitLightRadius: 90f));

        system.Update(1.1f);

        BossComponent exposed = entities.GetPool<BossComponent>().Get(boss);
        Assert.True(exposed.IsWeakPointExposed);
        Assert.Equal(StealthSystem.LanternDamageMultiplier, StealthSystem.LanternDamageMultiplier, 3);
        Assert.Equal(StealthSystem.LanternDamageMultiplier, BossSystem.GetDamageMultiplier(in exposed), 3);

        // Unlit lantern does not open the weak point.
        EntityManager dark = new();
        EventBus darkEvents = new();
        BossSystem darkSystem = new(dark, darkEvents);

        int darkBoss = dark.CreateEntity();
        dark.AddComponent(darkBoss, new TransformComponent(Vector2.Zero));
        dark.AddComponent(darkBoss, new StatsComponent("TheMireSovereign", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 450f,
            MaxHealth = 450f,
        });
        dark.AddComponent(darkBoss, new BossComponent("boss.mire_sovereign.name", 1, 0.5f));

        int darkPlayer = dark.CreateEntity();
        dark.AddComponent(darkPlayer, new TransformComponent(Vector2.Zero));
        dark.AddComponent(darkPlayer, new PlayerTagComponent());
        dark.AddComponent(darkPlayer, new StealthComponent(isLanternLit: false));

        darkSystem.Update(1.1f);

        Assert.False(dark.GetPool<BossComponent>().Get(darkBoss).IsWeakPointExposed);
    }

    [Fact]
    public void DefeatingTheMireSovereignDropsSwampHeartAndCompletesCampaign()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables();
        LootSystem loot = new(entities, events, enemies, tables, input, new Random(1));
        using QuestService questService = new(entities, events, quests, enemies);

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        entities.AddComponent(player, new InventoryComponent());

        // Complete the prerequisite so HeartOfTheMire becomes available.
        Assert.True(questService.AcceptQuest("GatherGraveMoss"));
        events.Publish(new ItemCollectedEvent(player, "GraveMoss", 2));
        Assert.Equal(QuestState.ReadyToTurnIn, questService.GetState("GatherGraveMoss"));
        Assert.True(questService.TryTurnIn("GatherGraveMoss", out _));
        Assert.True(questService.AcceptQuest("HeartOfTheMire"));

        int boss = DataLoader.SpawnEnemy(entities, enemies["TheMireSovereign"], Vector2.Zero);
        entities.GetPool<StatsComponent>().Get(boss).CurrentHealth = 0f;

        events.Publish(new EntityDiedEvent(boss, player));

        // Collect the drop.
        for (int i = 0; i < 5; i++)
        {
            loot.Update(FrameTime);
        }

        Assert.Equal(QuestState.ReadyToTurnIn, questService.GetState("HeartOfTheMire"));
        Assert.False(questService.TryTurnIn("HeartOfTheMire", out _));
        Assert.True(questService.TryResolveBranch(player, "HeartOfTheMire", "A"));
        Assert.True(questService.IsCampaignComplete);

        loot.Dispose();
    }

    [Fact]
    public void Phase2TransitionRaisesAshSwampDarknessToNinetyPercent()
    {
        EntityManager entities = new();
        EventBus events = new();
        BossSystem system = new(entities, events);

        int boss = entities.CreateEntity();
        entities.AddComponent(boss, new TransformComponent(Vector2.Zero));
        entities.AddComponent(boss, new StatsComponent("TheMireSovereign", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 200f,
            MaxHealth = 450f,
        });
        entities.AddComponent(boss, new BossComponent("boss.mire_sovereign.name", 1, 0.5f));

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(new Vector2(500f, 0f)));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new ZoneComponent(
            "AshSwamp",
            ZoneKind.Dark,
            "zone_swamp_ground",
            "wall_swamp",
            "ambient_swamp",
            ambientDarkness: 0.75f,
            lanternLightRadius: 240f,
            unlitLightRadius: 90f));

        system.Update(FrameTime);

        Assert.Equal(BossSystem.Phase2AmbientDarkness, entities.GetPool<ZoneComponent>().Get(player).AmbientDarkness, 3);
    }

    [Fact]
    public void SnuffingRoarExtinguishesLanternAndAddsDreadAfterWindup()
    {
        EntityManager entities = new();
        EventBus events = new();
        BossSystem system = new(entities, events);

        int boss = entities.CreateEntity();
        entities.AddComponent(boss, new TransformComponent(Vector2.Zero));
        entities.AddComponent(boss, new StatsComponent("TheMireSovereign", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 450f,
            MaxHealth = 450f,
        });
        entities.AddComponent(boss, new BossComponent(
            "boss.mire_sovereign.name",
            currentPhase: 1,
            abilityCooldown: 0f,
            nextAbilityIsRoar: true));

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(new Vector2(100f, 0f)));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentDread = 10f,
        });
        entities.AddComponent(player, new StealthComponent(isLanternLit: true));

        system.Update(FrameTime);
        Assert.Equal(BossSystem.SnuffingRoarWindup, entities.GetPool<BossComponent>().Get(boss).RoarTimer, 3);
        Assert.True(entities.GetPool<StealthComponent>().Get(player).IsLanternLit);

        system.Update(BossSystem.SnuffingRoarWindup);
        Assert.False(entities.GetPool<StealthComponent>().Get(player).IsLanternLit);
        Assert.Equal(10f + BossSystem.SnuffingRoarDread, entities.GetPool<StatsComponent>().Get(player).CurrentDread, 3);
    }

    [Fact]
    public void SnuffingRoarDoesNotExtinguishBlockingPlayer()
    {
        EntityManager entities = new();
        EventBus events = new();
        BossSystem system = new(entities, events);

        int boss = entities.CreateEntity();
        entities.AddComponent(boss, new TransformComponent(Vector2.Zero));
        entities.AddComponent(boss, new StatsComponent("TheMireSovereign", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 450f,
            MaxHealth = 450f,
        });
        entities.AddComponent(boss, new BossComponent(
            "boss.mire_sovereign.name",
            currentPhase: 1,
            abilityCooldown: 0f,
            nextAbilityIsRoar: true));

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(new Vector2(100f, 0f)));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        entities.AddComponent(player, new StealthComponent(isLanternLit: true));
        entities.AddComponent(player, new DefenseComponent(DefensiveStyle.ParryBlock) { IsBlocking = true });

        system.Update(FrameTime);
        system.Update(BossSystem.SnuffingRoarWindup);

        Assert.True(entities.GetPool<StealthComponent>().Get(player).IsLanternLit);
        Assert.Equal(0f, entities.GetPool<StatsComponent>().Get(player).CurrentDread, 3);
    }

    [Fact]
    public void AshSwampSpawnsOneMireSovereignAndKeepsNormalEnemies()
    {
        ZoneDefinition zone = new()
        {
            Id = "AshSwamp",
            Kind = ZoneKind.Dark,
            MapPath = "Maps/ash_swamp.png",
            GroundTextureKey = "zone/ground",
            WallTextureKey = "world/wall",
            AmbientAudioKey = "ambient/zone",
            BiomeTags = new[] { "Mire" },
            EnemyWeights = new Dictionary<EnemyArchetype, int>
            {
                [EnemyArchetype.Monster] = 70,
                [EnemyArchetype.Beast] = 30,
            },
            BossEnemyId = "TheMireSovereign",
        };
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[] { Color.Blue, new Color(220, 32, 32), new Color(220, 32, 32) },
            3,
            1);
        EntityManager entities = new();

        ZoneSpawnResult result = ZoneLoaderService.SpawnZone(
            entities, zone, layout, DataLoader.LoadEnemies(), new Random(7));

        Assert.Equal(2, result.EnemyCount);
        int bosses = 0;
        int normals = 0;
        ReadOnlySpan<SpriteComponent> sprites = entities.GetPool<SpriteComponent>().Components;

        for (int i = 0; i < sprites.Length; i++)
        {
            if (sprites[i].TextureKey == "boss_mire_sovereign")
            {
                bosses++;
            }
            else if (sprites[i].TextureKey.StartsWith("enemy/", StringComparison.Ordinal))
            {
                normals++;
            }
        }

        Assert.Equal(1, bosses);
        Assert.Equal(1, normals);
    }

    [Fact]
    public void BossEncounterStartEventFiresOnceWithoutChangingTiming()
    {
        EntityManager entities = new();
        EventBus events = new();
        BossSystem system = new(entities, events);
        int started = 0;
        int startedBossId = -1;
        string startedKey = string.Empty;
        events.Subscribe<BossEncounterStartedEvent>(evt =>
        {
            started++;
            startedBossId = evt.BossEntityId;
            startedKey = evt.BossNameKey;
        });

        int boss = entities.CreateEntity();
        entities.AddComponent(boss, new TransformComponent(Vector2.Zero));
        entities.AddComponent(boss, new StatsComponent("TheMireSovereign", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 200f,
            MaxHealth = 450f,
        });
        entities.AddComponent(boss, new BossComponent("boss.mire_sovereign.name", 1, 0.5f));

        system.Update(FrameTime);

        Assert.Equal(1, started);
        Assert.Equal(boss, startedBossId);
        Assert.Equal("boss.mire_sovereign.name", startedKey);
        BossComponent bossData = entities.GetPool<BossComponent>().Get(boss);
        Assert.Equal(2, bossData.CurrentPhase);
        Assert.Equal(BossSystem.SnuffingRoarWindup - FrameTime, bossData.RoarTimer, 3);
        Assert.Equal(BossSystem.AbilityInterval - FrameTime, bossData.AbilityCooldown, 3);

        system.Update(FrameTime);

        Assert.Equal(1, started);
        Assert.Equal(BossSystem.SnuffingRoarWindup - (2f * FrameTime), entities.GetPool<BossComponent>().Get(boss).RoarTimer, 3);
    }

    [Fact]
    public void DeadBossDoesNotPublishEncounterStart()
    {
        EntityManager entities = new();
        EventBus events = new();
        BossSystem system = new(entities, events);
        int started = 0;
        events.Subscribe<BossEncounterStartedEvent>(_ => started++);

        int boss = entities.CreateEntity();
        entities.AddComponent(boss, new TransformComponent(Vector2.Zero));
        entities.AddComponent(boss, new StatsComponent("TheMireSovereign", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 450f,
        });
        entities.AddComponent(boss, new BossComponent("boss.mire_sovereign.name", 1, 0.5f));

        system.Update(FrameTime);

        Assert.Equal(0, started);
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
}
