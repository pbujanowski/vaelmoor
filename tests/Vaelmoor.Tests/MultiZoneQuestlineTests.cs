using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests;

/// <summary>
/// T6.5 coverage: the three new biome enemies load and spawn in their zones, the CultistAcolyte projectile adds
/// Dread on hit, the six-quest progression chain unlocks step by step, and the zone darkness/lantern radii match
/// the shipped data.
/// </summary>
public sealed class MultiZoneQuestlineTests
{
    private const float FrameTime = 1f / 60f;

    [Fact]
    public void NewEnemiesLoadWithTheirBiomeSchema()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        ZoneDefinition woods = ZoneLoaderService.LoadZones()["CursedWoods"];
        ZoneDefinition swamp = ZoneLoaderService.LoadZones()["AshSwamp"];

        EnemyDefinition stag = enemies["CursedStag"];
        Assert.Equal(EnemyArchetype.Beast, stag.Archetype);
        Assert.Equal(155f, stag.MoveSpeed);
        Assert.Equal(0.35f, stag.WindupDuration);
        Assert.True(stag.Strength >= 14);
        Assert.True(ZoneLoaderService.IsEligibleForZone(woods, stag));

        EnemyDefinition cultist = enemies["CultistAcolyte"];
        Assert.Equal(EnemyArchetype.Human, cultist.Archetype);
        Assert.Equal(220f, cultist.AttackRange);
        Assert.Equal(15f, cultist.ProjectileDread);
        Assert.True(ZoneLoaderService.IsEligibleForZone(woods, cultist));
        Assert.True(ZoneLoaderService.IsEligibleForZone(swamp, cultist));

        EnemyDefinition lurker = enemies["SwampLurker"];
        Assert.Equal(EnemyArchetype.Monster, lurker.Archetype);
        Assert.Equal(180f, lurker.MaxHealth);
        Assert.True(lurker.ActiveDuration >= 0.5f);
        Assert.True(ZoneLoaderService.IsEligibleForZone(swamp, lurker));
        Assert.False(ZoneLoaderService.IsEligibleForZone(woods, lurker));
    }

    [Fact]
    public void NewEnemiesAreInTheSpawnCandidatesOfTheirBiomes()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();

        List<string> woodsIds = ZoneLoaderService.BuildSpawnCandidates(zones["CursedWoods"], enemies)
            .ConvertAll(enemy => enemy.Id);
        List<string> swampIds = ZoneLoaderService.BuildSpawnCandidates(zones["AshSwamp"], enemies)
            .ConvertAll(enemy => enemy.Id);

        Assert.Contains("CursedStag", woodsIds);
        Assert.Contains("CultistAcolyte", woodsIds);
        Assert.Contains("CultistAcolyte", swampIds);
        Assert.Contains("SwampLurker", swampIds);
        Assert.DoesNotContain("SwampLurker", woodsIds);
        Assert.DoesNotContain("CursedStag", swampIds);
    }

    [Fact]
    public void SpawnedCultistAcolyteCarriesItsProjectileDread()
    {
        EntityManager entities = new();
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        int cultist = DataLoader.SpawnEnemy(entities, enemies["CultistAcolyte"], Vector2.Zero);

        Assert.True(entities.HasComponent<RangedWeaponComponent>(cultist));
        Assert.Equal(15f, entities.GetPool<RangedWeaponComponent>().Get(cultist).DreadOnHit, 3);
    }

    [Theory]
    [InlineData(0f, 15f)]
    [InlineData(90f, 100f)]
    public void CultistAcolyteProjectileAddsDreadOnHit(float startDread, float expectedDread)
    {
        EntityManager entities = new();
        EventBus events = new();
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        int cultist = DataLoader.SpawnEnemy(entities, enemies["CultistAcolyte"], Vector2.Zero);
        ref TransformComponent cultistTransform = ref entities.GetPool<TransformComponent>().Get(cultist);
        cultistTransform.FacingDirection = Vector2.UnitX;

        ref ActionStateComponent action = ref entities.GetPool<ActionStateComponent>().Get(cultist);
        action.CurrentState = ActionState.Attacking;
        action.CurrentPhase = ActionPhase.Active;
        action.HasHitThisSwing = false;

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(new Vector2(100f, 0f)));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentDread = startDread,
        });

        ProjectileSystem projectiles = new(entities, events);
        projectiles.Update(FrameTime);
        projectiles.Update(0.5f);

        Assert.Equal(expectedDread, entities.GetPool<StatsComponent>().Get(player).CurrentDread, 3);
    }

    [Fact]
    public void ShippedQuestPrerequisitesFormThreeChains()
    {
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();

        Assert.Equal(7, quests.Count);
        Assert.Equal("HuntTheDireWolves", quests["PurgeTheAshSwamp"].PrerequisiteQuestId);
        Assert.Equal("BreakTheBandits", quests["CutOffTheCult"].PrerequisiteQuestId);
        Assert.Equal("GatherGraveMoss", quests["HeartOfTheMire"].PrerequisiteQuestId);
        Assert.True(quests["HeartOfTheMire"].CompletesCampaign);
        Assert.Equal("PurgeTheAshSwamp", quests["extinguishTheVoid"].PrerequisiteQuestId);
        Assert.True(quests["extinguishTheVoid"].CompletesCampaign);

        foreach (QuestDefinition quest in quests.Values)
        {
            if (!string.IsNullOrEmpty(quest.PrerequisiteQuestId))
            {
                Assert.True(quests.ContainsKey(quest.PrerequisiteQuestId));
            }
        }
    }

    [Fact]
    public void SequentialQuestChainsUnlockUponCompletingPrerequisites()
    {
        EntityManager entities = new();
        EventBus events = new();
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        using QuestService service = new(entities, events, quests, enemies);
        int player = CreatePlayer(entities);

        // Every follow-up starts locked and cannot be accepted early.
        Assert.Equal(QuestState.Available, service.GetState("HuntTheDireWolves"));
        Assert.Equal(QuestState.Available, service.GetState("BreakTheBandits"));
        Assert.Equal(QuestState.Available, service.GetState("GatherGraveMoss"));
        Assert.Equal(QuestState.Locked, service.GetState("PurgeTheAshSwamp"));
        Assert.Equal(QuestState.Locked, service.GetState("CutOffTheCult"));
        Assert.Equal(QuestState.Locked, service.GetState("HeartOfTheMire"));
        Assert.False(service.AcceptQuest("PurgeTheAshSwamp"));
        Assert.Equal("PurgeTheAshSwamp", service.GetNextQuestId("HuntTheDireWolves"));

        // Warden chain: Beasts -> Monsters.
        CompleteQuest(service, "HuntTheDireWolves", () => Kill(entities, events, player, "DireWolf", 3));
        Assert.Equal(QuestState.Available, service.GetState("PurgeTheAshSwamp"));
        Assert.Equal("PurgeTheAshSwamp", service.GetNextQuestId("HuntTheDireWolves"));
        CompleteQuest(service, "PurgeTheAshSwamp", () => Kill(entities, events, player, "MireGhoul", 5));
        Assert.Equal("extinguishTheVoid", service.GetNextQuestId("PurgeTheAshSwamp"));
        Assert.Equal(QuestState.Available, service.GetState("extinguishTheVoid"));

        // Quartermaster chain: Humans -> CultistAcolyte kills.
        CompleteQuest(service, "BreakTheBandits", () => Kill(entities, events, player, "DeserterBandit", 3));
        Assert.Equal(QuestState.Available, service.GetState("CutOffTheCult"));
        Assert.Equal("CutOffTheCult", service.GetNextQuestId("BreakTheBandits"));
        Assert.True(service.AcceptQuest("CutOffTheCult"));
        Kill(entities, events, player, "CultistAcolyte", 2);
        Assert.Equal(QuestState.InProgress, service.GetState("CutOffTheCult"));
        Kill(entities, events, player, "CultistAcolyte", 1);
        Assert.True(service.TryTurnIn("CutOffTheCult", out _));

        // MossWitch chain: item pickups -> SwampHeart and branch-confirmed campaign completion (T11.6).
        CompleteQuest(service, "GatherGraveMoss", () => events.Publish(new ItemCollectedEvent(player, "GraveMoss", 2)));
        Assert.Equal(QuestState.Available, service.GetState("HeartOfTheMire"));
        Assert.False(service.IsCampaignComplete);
        Assert.True(service.AcceptQuest("HeartOfTheMire"));
        events.Publish(new ItemCollectedEvent(player, "SwampHeart", 1));
        Assert.Equal(QuestState.ReadyToTurnIn, service.GetState("HeartOfTheMire"));
        Assert.True(service.TryResolveBranch(player, "HeartOfTheMire", "A"));
        Assert.True(service.IsCampaignComplete);
    }

    [Fact]
    public void SwampHeartDropsOnlyFromTheMireSovereign()
    {
        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables();
        List<string> sources = new();

        foreach (KeyValuePair<string, DropTableDefinition> pair in tables)
        {
            bool hasHeart = false;

            foreach (DropEntry drop in pair.Value.Drops)
            {
                if (string.Equals(drop.ItemId, "SwampHeart", StringComparison.OrdinalIgnoreCase))
                {
                    hasHeart = true;
                    break;
                }
            }

            if (hasHeart)
            {
                sources.Add(pair.Key);
            }
        }

        string source = Assert.Single(sources);
        Assert.Equal("TheMireSovereignDrops", source);
    }

    [Fact]
    public void AshSwampAndItsPortalAreGatedByGatherGraveMoss()
    {
        ZoneDefinition woods = ZoneLoaderService.LoadZones()["CursedWoods"];
        ZoneDefinition swamp = ZoneLoaderService.LoadZones()["AshSwamp"];
        ZonePortalDefinition swampPortal = woods.Portals[1];

        Assert.Equal("AshSwamp", swampPortal.TargetZoneId);
        Assert.Equal("GatherGraveMoss", swampPortal.PrerequisiteQuestId);
        Assert.Equal("GatherGraveMoss", swamp.BossRequiredQuestId);
    }

    [Fact]
    public void NpcOffersTheNextQuestOfItsChainAfterTheFirstIsTurnedIn()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        using QuestService questService = new(entities, events, quests, enemies);
        ProgressionSystem progression = new(entities, events, enemies, SkillCatalog.Empty);
        InteractionSystem interaction = new(entities, events, input, questService, progression);
        int player = CreatePlayer(entities);
        entities.AddComponent(player, new SkillComponent());
        entities.AddComponent(player, new InventoryComponent());

        int npc = entities.CreateEntity();
        entities.AddComponent(npc, new TransformComponent(new Vector2(30f, 0f)));
        entities.AddComponent(npc, new NPCComponent("Quartermaster", "npc.quartermaster.name", "BreakTheBandits"));

        PressInteract(source, input, interaction);
        Assert.Equal(DialogueKind.Intro, interaction.Dialogue.Kind);
        Assert.True(interaction.ConfirmDialogue());
        Assert.Equal(QuestState.InProgress, questService.GetState("BreakTheBandits"));

        Kill(entities, events, player, "DeserterBandit", 3);
        PressInteract(source, input, interaction);
        Assert.True(interaction.ConfirmDialogue());
        Assert.Equal(QuestState.Completed, questService.GetState("BreakTheBandits"));

        PressInteract(source, input, interaction);
        Assert.Equal(DialogueKind.Intro, interaction.Dialogue.Kind);
        Assert.True(interaction.ConfirmDialogue());
        Assert.Equal(QuestState.InProgress, questService.GetState("CutOffTheCult"));
        Assert.Equal("CutOffTheCult", interaction.LastTransitionedQuestId);
    }

    [Fact]
    public void ShippedZonesExposeTheDarknessAndLanternRadii()
    {
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();

        ZoneComponent camp = ZoneLoaderService.CreateZoneComponent(zones["VaelmoorCamp"]);
        ZoneComponent woods = ZoneLoaderService.CreateZoneComponent(zones["CursedWoods"]);
        ZoneComponent swamp = ZoneLoaderService.CreateZoneComponent(zones["AshSwamp"]);

        Assert.Equal(0f, RenderSystem.GetDarknessLevel(in camp), 3);
        Assert.Equal(0.45f, RenderSystem.GetDarknessLevel(in woods), 3);
        Assert.Equal(0.75f, RenderSystem.GetDarknessLevel(in swamp), 3);

        Assert.Equal(260f, RenderSystem.GetLightRadius(in woods, isLanternLit: true), 3);
        Assert.Equal(90f, RenderSystem.GetLightRadius(in woods, isLanternLit: false), 3);
        Assert.Equal(240f, RenderSystem.GetLightRadius(in swamp, isLanternLit: true), 3);
        Assert.Equal(90f, RenderSystem.GetLightRadius(in swamp, isLanternLit: false), 3);

        ZoneComponent safeDark = new("Custom", ZoneKind.Safe, "g", "w", "a", ambientDarkness: 0.9f);
        Assert.Equal(0f, RenderSystem.GetDarknessLevel(in safeDark), 3);
    }

    [Fact]
    public void DarknessTintIsBlackWithDarknessAsAlpha()
    {
        Color half = RenderSystem.GetDarknessTint(0.45f);
        Assert.Equal(0, half.R);
        Assert.Equal(0, half.G);
        Assert.Equal(0, half.B);
        Assert.Equal((byte)115, half.A);

        Assert.Equal((byte)0, RenderSystem.GetDarknessTint(-1f).A);
        Assert.Equal((byte)255, RenderSystem.GetDarknessTint(2f).A);
    }

    [Fact]
    public void WorldToScreenProjectsThroughTheCamera()
    {
        Camera2D camera = new(1920, 1080)
        {
            Position = new Vector2(100f, 100f),
        };

        Vector2 screen = RenderSystem.WorldToScreen(new Vector2(150f, 100f), camera);

        Assert.Equal(1060f, screen.X, 3);
        Assert.Equal(540f, screen.Y, 3);
    }

    private static int CreatePlayer(EntityManager entities)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            NextLevelXP = 1_000,
        });

        return player;
    }

    private static void CompleteQuest(QuestService service, string questId, Action progress)
    {
        Assert.True(service.AcceptQuest(questId));
        progress();
        Assert.Equal(QuestState.ReadyToTurnIn, service.GetState(questId));
        Assert.True(service.TryTurnIn(questId, out QuestDefinition definition));
        Assert.Equal(questId, definition.Id);
    }

    private static void Kill(EntityManager entities, EventBus events, int player, string enemyClassId, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int enemy = entities.CreateEntity();
            entities.AddComponent(enemy, new StatsComponent(enemyClassId, DefensiveStyle.ParryBlock)
            {
                CurrentHealth = 0f,
                MaxHealth = 100f,
            });
            events.Publish(new EntityDiedEvent(enemy, player));
        }
    }

    private static void PressInteract(FakeInputSource source, InputService input, InteractionSystem interaction)
    {
        source.Keyboard = new KeyboardState(Keys.E);
        input.Update();
        interaction.Update(0f);
        source.Keyboard = new KeyboardState();
        input.Update();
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
