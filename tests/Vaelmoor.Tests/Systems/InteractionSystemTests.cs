using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class InteractionSystemTests : IDisposable
{
    private const int QuestXp = 120;

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly Dictionary<string, EnemyDefinition> _enemies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, QuestDefinition> _questBook = new(StringComparer.OrdinalIgnoreCase);
    private readonly ProgressionSystem _progression;
    private readonly QuestService _quests;
    private readonly InteractionSystem _system;

    public InteractionSystemTests()
    {
        _input = new InputService(_source);

        _enemies["DireWolf"] = new EnemyDefinition
        {
            Id = "DireWolf",
            Archetype = EnemyArchetype.Beast,
            XPReward = 0,
        };

        _questBook["Hunt"] = Quest("Hunt", QuestObjectiveType.KillArchetype, "Beast", 2);
        _questBook["Near"] = Quest("Near", QuestObjectiveType.KillArchetype, "Beast", 1);
        _questBook["Far"] = Quest("Far", QuestObjectiveType.KillArchetype, "Beast", 1);

        SkillCatalog catalog = new(
            new Dictionary<string, SkillDefinition>(StringComparer.OrdinalIgnoreCase),
            new LevelingDefinition
            {
                AttributePointsPerLevel = 2,
                SkillPointsPerLevel = 1,
                HealthPerLevel = 8f,
                StaminaPerLevel = 5f,
                HealthPerAttributePoint = 6f,
                StaminaPerAttributePoint = 4f,
                StaminaRegenPerEndurancePoint = 0.5f,
                NextLevelXpMultiplier = 1.5f,
                MaxLevel = 30,
                HealOnLevelUp = true,
            });

        _progression = new ProgressionSystem(_entities, _events, _enemies, catalog);
        _quests = new QuestService(_entities, _events, _questBook, _enemies);
        _system = new InteractionSystem(_entities, _events, _input, _quests, _progression);
    }

    public void Dispose()
    {
        _quests.Dispose();
        _progression.Dispose();
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new InteractionSystem(null!, _events, _input, _quests, _progression));
        Assert.Throws<ArgumentNullException>(() => new InteractionSystem(_entities, null!, _input, _quests, _progression));
        Assert.Throws<ArgumentNullException>(() => new InteractionSystem(_entities, _events, null!, _quests, _progression));
        Assert.Throws<ArgumentNullException>(() => new InteractionSystem(_entities, _events, _input, null!, _progression));
        Assert.Throws<ArgumentNullException>(() => new InteractionSystem(_entities, _events, _input, _quests, null!));
    }

    [Fact]
    public void TrialBrazierOpensItsAuthoredConversationWhenNoBossIsDefeated()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        Dictionary<string, ZoneDefinition> zones = new(StringComparer.OrdinalIgnoreCase)
        {
            ["VaelmoorCamp"] = new ZoneDefinition
            {
                Id = "VaelmoorCamp",
                Kind = ZoneKind.Safe,
                MapPath = "Maps/vaelmoor_camp.png",
                GroundTextureKey = "zone_camp_ground",
                WallTextureKey = "wall_camp",
                AmbientAudioKey = "ambient_camp",
                BiomeTags = new[] { "Camp" },
            },
            ["TrialArena"] = new ZoneDefinition
            {
                Id = "TrialArena",
                Kind = ZoneKind.Dark,
                MapPath = "Maps/trial_arena.png",
                GroundTextureKey = "zone_camp_ground",
                WallTextureKey = "wall_camp",
                AmbientAudioKey = "ambient_camp",
                BiomeTags = new[] { "Camp" },
            },
        };
        ZoneTransitionService zoneTransitions = new(
            _entities,
            _events,
            zones,
            enemies,
            _ => ZoneLoaderService.ParseLayout(CreateFloorPixels(24, 18), 24, 18));
        TrialOfAshService trial = new(_entities, _events, enemies, zoneTransitions, _quests);
        InteractionSystem system = new(_entities, _events, _input, _quests, _progression, trial: trial);

        int brazier = _entities.CreateEntity();
        _entities.AddComponent(brazier, new TransformComponent(new Vector2(30f, 0f)));
        _entities.AddComponent(brazier, new WorldPropComponent
        {
            Kind = WorldPropKind.TrialBrazier,
            EffectRadius = 72f,
        });

        PressInteract(system);

        Assert.True(system.Dialogue.IsVisible);
        Assert.True(system.IsTrialDialogueOpen);
        Assert.Equal(TrialOfAshService.BrazierNameKey, system.Dialogue.NpcNameKey);
        Assert.Equal(TrialOfAshService.BrazierLockedKey, system.Dialogue.TextKey);
        Assert.Single(system.Dialogue.Options);
        Assert.True(_entities.IsAlive(player));

        trial.Dispose();
    }

    [Fact]
    public void InteractWithoutNpcDoesNothing()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitX);

        PressInteract();

        Assert.Equal(EntityManager.InvalidEntity, _system.LastInteractedNpc);
        Assert.Equal(string.Empty, _system.LastTransitionedQuestId);
    }

    [Fact]
    public void InteractingWithAQuestGiverAcceptsTheQuest()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        int npc = CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract();

        Assert.Equal(npc, _system.LastInteractedNpc);
        Assert.Equal(DialogueKind.Intro, _system.Dialogue.Kind);
        Assert.True(_system.Dialogue.IsVisible);
        Assert.Equal(QuestState.Available, _quests.GetState("Hunt"));
        Assert.Empty(_quests.ActiveQuests);
        Assert.Equal(string.Empty, _system.LastTransitionedQuestId);

        Assert.True(_system.ConfirmDialogue());

        Assert.Equal("Hunt", _system.LastTransitionedQuestId);
        Assert.Equal(QuestState.InProgress, _system.LastTransitionState);
        Assert.Equal(QuestState.InProgress, _quests.GetState("Hunt"));
        Assert.Single(_quests.ActiveQuests);
        Assert.Equal(0, GetStats(player).CurrentXP);
    }

    [Fact]
    public void NpcOutsideItsInteractRangeIsIgnored()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitX);
        CreateNpc(new Vector2(200f, 0f), "Hunt");

        PressInteract();

        Assert.Equal(EntityManager.InvalidEntity, _system.LastInteractedNpc);
        Assert.Equal(QuestState.Available, _quests.GetState("Hunt"));
    }

    [Fact]
    public void NpcBehindThePlayerIsIgnored()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitX);
        CreateNpc(new Vector2(-30f, 0f), "Hunt");

        PressInteract();

        Assert.Equal(EntityManager.InvalidEntity, _system.LastInteractedNpc);
        Assert.Equal(QuestState.Available, _quests.GetState("Hunt"));
    }

    [Fact]
    public void NpcOutsideTheFrontalConeIsIgnored()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitY);
        CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract();

        Assert.Equal(EntityManager.InvalidEntity, _system.LastInteractedNpc);
        Assert.Equal(QuestState.Available, _quests.GetState("Hunt"));
    }

    [Fact]
    public void PlayerStandingOnTheNpcCanAlwaysInteract()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitX);
        int npc = CreateNpc(Vector2.Zero, "Hunt");

        PressInteract();

        Assert.Equal(npc, _system.LastInteractedNpc);
        Assert.True(_system.ConfirmDialogue());
        Assert.Equal(QuestState.InProgress, _quests.GetState("Hunt"));
    }

    [Fact]
    public void NearestNpcInReachIsChosen()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitX);
        int near = CreateNpc(new Vector2(20f, 0f), "Near");
        CreateNpc(new Vector2(60f, 0f), "Far");

        PressInteract();

        Assert.Equal(near, _system.LastInteractedNpc);
        Assert.True(_system.ConfirmDialogue());
        Assert.Equal(QuestState.InProgress, _quests.GetState("Near"));
        Assert.Equal(QuestState.Available, _quests.GetState("Far"));
    }

    [Fact]
    public void PressingInteractWhileInProgressChangesNothing()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitX);
        CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract();
        Assert.True(_system.ConfirmDialogue());
        PressInteract();

        Assert.Equal(DialogueKind.InProgress, _system.Dialogue.Kind);
        Assert.False(_system.ConfirmDialogue());
        Assert.Equal(QuestState.InProgress, _quests.GetState("Hunt"));
        Assert.Equal(string.Empty, _system.LastTransitionedQuestId);
    }

    [Fact]
    public void HandingInAReadyQuestPaysExperienceAndItems()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract();
        Assert.True(_system.ConfirmDialogue());
        Kill("DireWolf", player);
        Kill("DireWolf", player);

        Assert.Equal(QuestState.ReadyToTurnIn, _quests.GetState("Hunt"));

        PressInteract();
        Assert.Equal(DialogueKind.ReadyToTurnIn, _system.Dialogue.Kind);
        Assert.True(_system.ConfirmDialogue());

        Assert.Equal(QuestState.Completed, _quests.GetState("Hunt"));
        Assert.Equal("Hunt", _system.LastTransitionedQuestId);
        Assert.Equal(QuestState.Completed, _system.LastTransitionState);
        Assert.Equal(QuestXp, GetStats(player).CurrentXP);
        Assert.Empty(_quests.ActiveQuests);
        Assert.Contains("Hunt", _quests.CompletedQuestIds);

        InventoryComponent inventory = GetInventory(player);
        InventorySlot slot = Assert.Single(inventory.Items);
        Assert.Equal("WolfFang", slot.ItemId);
        Assert.Equal(1, slot.Quantity);
    }

    [Fact]
    public void HandingInAQuestPublishesQuestCompletedOnce()
    {
        List<QuestCompletedEvent> published = new();
        _events.Subscribe<QuestCompletedEvent>(published.Add);

        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract();
        Assert.True(_system.ConfirmDialogue());

        Assert.Empty(published);

        Kill("DireWolf", player);
        Kill("DireWolf", player);
        PressInteract();
        Assert.True(_system.ConfirmDialogue());
        PressInteract();
        Assert.False(_system.ConfirmDialogue());

        QuestCompletedEvent completed = Assert.Single(published);
        Assert.Equal(player, completed.PlayerId);
        Assert.Equal("Hunt", completed.QuestId);

        _events.Unsubscribe<QuestCompletedEvent>(published.Add);
    }

    [Fact]
    public void CompletedQuestPaysItsRewardOnlyOnce()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract();
        Assert.True(_system.ConfirmDialogue());
        Kill("DireWolf", player);
        Kill("DireWolf", player);
        PressInteract();
        Assert.True(_system.ConfirmDialogue());
        PressInteract();
        Assert.False(_system.ConfirmDialogue());
        PressInteract();
        Assert.False(_system.ConfirmDialogue());

        Assert.Equal(QuestXp, GetStats(player).CurrentXP);
        Assert.Equal(1, Assert.Single(GetInventory(player).Items).Quantity);
        Assert.Equal(string.Empty, _system.LastTransitionedQuestId);
    }

    [Fact]
    public void RewardItemsStackIntoAnExistingSlot()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        GetInventory(player).Items.Add(new InventorySlot("WolfFang", 2));
        CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract();
        Assert.True(_system.ConfirmDialogue());
        Kill("DireWolf", player);
        Kill("DireWolf", player);
        PressInteract();
        Assert.True(_system.ConfirmDialogue());

        InventorySlot slot = Assert.Single(GetInventory(player).Items);
        Assert.Equal(3, slot.Quantity);
    }

    [Fact]
    public void RewardAtTheMaxStackCapIsSkipped()
    {
        var items = new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["WolfFang"] = new ItemDefinition { Id = "WolfFang", MaxStack = 2 },
        };
        var system = new InteractionSystem(_entities, _events, _input, _quests, _progression, items);

        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        GetInventory(player).Items.Add(new InventorySlot("WolfFang", 2));
        CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract(system);
        Assert.True(system.ConfirmDialogue());
        Kill("DireWolf", player);
        Kill("DireWolf", player);
        PressInteract(system);
        Assert.True(system.ConfirmDialogue());

        Assert.Equal(QuestXp, GetStats(player).CurrentXP);
        Assert.Equal(2, Assert.Single(GetInventory(player).Items).Quantity);
    }

    [Fact]
    public void FullInventoryStillPaysExperience()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX, maxInventorySlots: 0);
        CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract();
        Assert.True(_system.ConfirmDialogue());
        Kill("DireWolf", player);
        Kill("DireWolf", player);
        PressInteract();
        Assert.True(_system.ConfirmDialogue());

        Assert.Equal(QuestXp, GetStats(player).CurrentXP);
        Assert.Empty(GetInventory(player).Items);
    }

    [Fact]
    public void DeadPlayerCannotInteract()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitX, health: 0f);
        CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract();

        Assert.Equal(EntityManager.InvalidEntity, _system.LastInteractedNpc);
        Assert.Equal(QuestState.Available, _quests.GetState("Hunt"));
    }

    [Fact]
    public void NpcWithoutAQuestOnlyRecordsTheInteraction()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitX);
        int npc = CreateNpc(new Vector2(30f, 0f), questId: string.Empty);

        PressInteract();

        Assert.Equal(npc, _system.LastInteractedNpc);
        Assert.Equal(string.Empty, _system.LastTransitionedQuestId);
        Assert.Empty(_quests.ActiveQuests);
    }

    [Fact]
    public void NpcWithAnUnknownQuestChangesNothing()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitX);
        int npc = CreateNpc(new Vector2(30f, 0f), "Missing");

        PressInteract();

        Assert.Equal(npc, _system.LastInteractedNpc);
        Assert.Equal(string.Empty, _system.LastTransitionedQuestId);
        Assert.Empty(_quests.ActiveQuests);
    }

    [Fact]
    public void PlayerWithoutInventoryStillCompletesTheQuest()
    {
        Vector2 position = Vector2.Zero;
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(position, Vector2.UnitX));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            NextLevelXP = 1_000,
        });
        _entities.AddComponent(player, new SkillComponent());

        CreateNpc(new Vector2(30f, 0f), "Hunt");

        PressInteract();
        Assert.True(_system.ConfirmDialogue());
        Kill("DireWolf", player);
        Kill("DireWolf", player);
        PressInteract();
        Assert.True(_system.ConfirmDialogue());

        Assert.Equal(QuestState.Completed, _quests.GetState("Hunt"));
        Assert.Equal(QuestXp, GetStats(player).CurrentXP);
    }

    private int CreatePlayer(Vector2 position, Vector2 facing, float health = 100f, int maxInventorySlots = InventoryComponent.DefaultMaxSlots)
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new TransformComponent(position, facing));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            Level = 1,
            CurrentXP = 0,
            NextLevelXP = 1_000,
            CurrentHealth = health,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
            StaminaRegenRate = 10f,
        });
        _entities.AddComponent(player, new SkillComponent());
        _entities.AddComponent(player, new InventoryComponent(maxInventorySlots));

        return player;
    }

    private int CreateNpc(Vector2 position, string questId, float interactRange = NPCComponent.DefaultInteractRange)
    {
        int npc = _entities.CreateEntity();

        _entities.AddComponent(npc, new TransformComponent(position));
        _entities.AddComponent(npc, new NPCComponent("Warden", "npc.warden.name", questId, interactRange));

        return npc;
    }

    private void Kill(string enemyId, int player)
    {
        int enemy = _entities.CreateEntity();

        _entities.AddComponent(enemy, new StatsComponent(enemyId, DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 100f,
        });

        _events.Publish(new EntityDiedEvent(enemy, player));
    }

    private StatsComponent GetStats(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity);
    }

    private InventoryComponent GetInventory(int entity)
    {
        return _entities.GetPool<InventoryComponent>().Get(entity);
    }

    private void PressInteract(InteractionSystem? system = null)
    {
        InteractionSystem target = system ?? _system;
        _source.Keyboard = new KeyboardState(Keys.E);
        _input.Update();
        target.Update(0f);

        _source.Keyboard = new KeyboardState();
        _input.Update();
    }

    private static Color[] CreateFloorPixels(int width, int height)
    {
        Color[] pixels = new Color[width * height];
        Array.Fill(pixels, new Color(72, 66, 58, 255));
        return pixels;
    }

    private static QuestDefinition Quest(string id, QuestObjectiveType type, string targetId, int requiredCount)
    {
        return new QuestDefinition
        {
            Id = id,
            TitleKey = "quest." + id + ".title",
            DescriptionKey = "quest." + id + ".description",
            Objectives = new[]
            {
                new QuestObjectiveDefinition
                {
                    Type = type,
                    TargetId = targetId,
                    RequiredCount = requiredCount,
                },
            },
            Rewards = new QuestRewardDefinition
            {
                XP = QuestXp,
                ItemIds = new[] { "WolfFang" },
            },
        };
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
