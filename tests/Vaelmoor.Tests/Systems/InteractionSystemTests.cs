using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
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

    [Fact]
    public void ShrineOpensAuthoredDialogueAndTitheRefillsLanternOncePerRun()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        ref StatsComponent stats = ref _entities.GetPool<StatsComponent>().Get(player);
        stats.LanternFuel = 20f;
        GetInventory(player).Gold = 50;

        ShrineService shrines = new(_entities, _events, ZoneLoaderService.LoadZones(), _progression, ItemLoader.LoadItems());
        InteractionSystem system = new(_entities, _events, _input, _quests, _progression, shrines: shrines);
        CreateShrineProp("ash_swamp_shrine", new Vector2(30f, 0f));

        PressInteract(system);

        Assert.True(system.Dialogue.IsVisible);
        Assert.True(system.IsShrineDialogueOpen);
        Assert.Equal("shrine.ashSwamp.title", system.Dialogue.NpcNameKey);
        Assert.Equal("shrine.ashSwamp.flavor", system.Dialogue.TextKey);
        Assert.Equal(4, system.Dialogue.Options.Count);

        Assert.True(system.ConfirmDialogue());
        Assert.Equal(20, GetInventory(player).Gold);
        Assert.Equal(65f, _entities.GetPool<StatsComponent>().Get(player).LanternFuel, 3);
        Assert.True(shrines.IsCompleted("ash_swamp_shrine"));
        Assert.Equal("emberTithe", shrines.LastUsedOptionId);
        Assert.False(system.Dialogue.IsVisible);

        PressInteract(system);
        Assert.True(system.IsShrineDialogueOpen);
        Assert.Equal(ShrineService.ExhaustedFlavorKey, system.Dialogue.TextKey);
        Assert.Single(system.Dialogue.Options);
        Assert.False(system.ConfirmDialogue());
        Assert.False(shrines.TryUse(player, "ash_swamp_shrine", "emberTithe"));
    }

    [Fact]
    public void ShrineBargainsPayCostsAndApplyCurseForBoon()
    {
        ShrineService shrines = new(_entities, _events, ZoneLoaderService.LoadZones(), _progression, ItemLoader.LoadItems());

        int cursed = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        Assert.True(shrines.TryUse(cursed, "cursed_woods_shrine", "rootsWhispers"));
        Assert.Equal(80, _entities.GetPool<StatsComponent>().Get(cursed).CurrentXP);
        Assert.Equal(20f, _entities.GetPool<StatsComponent>().Get(cursed).CurrentDread, 3);
        Assert.False(shrines.TryUse(cursed, "cursed_woods_shrine", "feedTheRoot"));

        ShrineService secondRun = new(_entities, _events, ZoneLoaderService.LoadZones(), _progression, ItemLoader.LoadItems());
        int wick = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        ref StatsComponent wickStats = ref _entities.GetPool<StatsComponent>().Get(wick);
        wickStats.LanternFuel = 80f;
        wickStats.CurrentDread = 50f;
        Assert.True(secondRun.TryUse(wick, "cursed_woods_shrine", "warmTheWick"));
        Assert.Equal(40f, _entities.GetPool<StatsComponent>().Get(wick).LanternFuel, 3);
        Assert.Equal(25f, _entities.GetPool<StatsComponent>().Get(wick).CurrentDread, 3);

        int blood = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        Assert.True(secondRun.TryUse(blood, "ash_swamp_shrine", "bloodForEmber"));
        Assert.Equal(80f, _entities.GetPool<StatsComponent>().Get(blood).CurrentHealth, 3);
        Assert.Equal(70, _entities.GetPool<StatsComponent>().Get(blood).CurrentXP);
    }

    [Fact]
    public void DryPurseBlocksShrineBargainAndKeepsPromptOpen()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        ShrineService shrines = new(_entities, _events, ZoneLoaderService.LoadZones(), _progression, ItemLoader.LoadItems());
        InteractionSystem system = new(_entities, _events, _input, _quests, _progression, shrines: shrines);
        CreateShrineProp("sunken_catacombs_shrine", new Vector2(30f, 0f));

        shrines.TryUse(player, "cursed_woods_shrine", "warmTheWick");
        int goldBefore = GetInventory(player).Gold;
        PressInteract(system);
        Assert.Equal("shrine.sunkenCatacombs.flavor", system.Dialogue.TextKey);

        // Option 0 pays 40 gold; the dry purse rejects it without spending or completing the shrine.
        Assert.False(system.ConfirmDialogue());
        Assert.True(system.Dialogue.IsVisible);
        Assert.True(system.IsShrineDialogueOpen);
        Assert.Equal(goldBefore, GetInventory(player).Gold);
        Assert.False(shrines.IsCompleted("sunken_catacombs_shrine"));

        Assert.True(system.Dialogue.Select(system.Dialogue.Options.Count - 1));
        Assert.False(system.ConfirmDialogue());
        Assert.False(system.Dialogue.IsVisible);
        Assert.False(shrines.IsCompleted("sunken_catacombs_shrine"));
    }

    [Fact]
    public void ShrineCompletionSurvivesSaveRoundTripAndResetsOnNewRun()
    {
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor_t26_4_" + Guid.NewGuid().ToString("N"));
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        _entities.AddComponent(player, new EquipmentComponent());
        GetInventory(player).Gold = 50;

        ShrineService shrines = new(_entities, _events, ZoneLoaderService.LoadZones(), _progression, ItemLoader.LoadItems());
        Assert.True(shrines.TryUse(player, "ash_swamp_shrine", "emberTithe"));

        InventoryService inventoryService = new(_entities, ItemLoader.LoadItems());
        SaveService save = new(_entities, _quests, inventoryService, directory, shrines: shrines);

        try
        {
            SaveData? data = save.Capture(player);
            Assert.NotNull(data);
            Assert.Contains("ash_swamp_shrine", data!.CompletedShrineIds);

            shrines.ResetRun();
            Assert.False(shrines.IsCompleted("ash_swamp_shrine"));

            Assert.True(save.Apply(player, data));
            Assert.True(shrines.IsCompleted("ash_swamp_shrine"));

            SaveData? newCycle = save.CreateNewGamePlusSave(data, "VaelmoorCamp");
            Assert.NotNull(newCycle);
            Assert.Empty(newCycle!.CompletedShrineIds);
            Assert.True(save.Apply(player, newCycle));
            Assert.False(shrines.IsCompleted("ash_swamp_shrine"));
        }
        finally
        {
            save.Dispose();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void ShrineLocalizationAndAuthorshipExistInBothLocales()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        Dictionary<string, string> english = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(localizationDirectory, "en.json")))!;
        Dictionary<string, string> polish = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(localizationDirectory, "pl.json")))!;
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();
        List<ShrineDefinition> shrines = new();

        foreach (ZoneDefinition zone in zones.Values)
        {
            shrines.AddRange(zone.Shrines);
        }

        Assert.Equal(3, shrines.Count);
        Assert.Contains(shrines, s => s.ZoneId == "AshSwamp");
        Assert.Contains(shrines, s => s.ZoneId == "CursedWoods");
        Assert.Contains(shrines, s => s.ZoneId == "SunkenCatacombs");

        foreach (ShrineDefinition shrine in shrines)
        {
            Assert.True(english.ContainsKey(shrine.TitleKey), $"Missing English title '{shrine.TitleKey}'.");
            Assert.True(polish.ContainsKey(shrine.TitleKey), $"Missing Polish title '{shrine.TitleKey}'.");
            Assert.True(english.ContainsKey(shrine.FlavorKey), $"Missing English flavor '{shrine.FlavorKey}'.");
            Assert.True(polish.ContainsKey(shrine.FlavorKey), $"Missing Polish flavor '{shrine.FlavorKey}'.");
            Assert.True(Regex.Count(english[shrine.FlavorKey], @"[.!?]") >= 2, $"English flavor '{shrine.FlavorKey}' needs at least two sentences.");
            Assert.True(Regex.Count(polish[shrine.FlavorKey], @"[.!?]") >= 2, $"Polish flavor '{shrine.FlavorKey}' needs at least two sentences.");
            Assert.NotEqual(english[shrine.FlavorKey], polish[shrine.FlavorKey]);
            Assert.NotEqual(english[shrine.TitleKey], polish[shrine.TitleKey]);

            foreach (ShrineOptionDefinition option in shrine.Options)
            {
                Assert.True(english.ContainsKey(option.LabelKey), $"Missing English option '{option.LabelKey}'.");
                Assert.True(polish.ContainsKey(option.LabelKey), $"Missing Polish option '{option.LabelKey}'.");
            }
        }

        Assert.True(english.ContainsKey(ShrineService.ExhaustedFlavorKey));
        Assert.True(polish.ContainsKey(ShrineService.ExhaustedFlavorKey));
        Assert.True(english.ContainsKey("shop.quartermaster.line.rotation"));
        Assert.True(polish.ContainsKey("shop.quartermaster.line.rotation"));
    }

    private int CreateShrineProp(string shrineId, Vector2 position)
    {
        int prop = _entities.CreateEntity();
        _entities.AddComponent(prop, new TransformComponent(position));
        _entities.AddComponent(prop, new WorldPropComponent
        {
            Kind = WorldPropKind.Shrine,
            EffectRadius = 72f,
            PropId = shrineId,
        });

        return prop;
    }

    [Fact]
    public void TrainingPostOpensAuthoredDialogueWithTwoWavesAndCancelSpawnsNothing()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        CampTrainingService training = CreateTraining(out _);
        InteractionSystem system = new(_entities, _events, _input, _quests, _progression, training: training);

        int post = _entities.CreateEntity();
        _entities.AddComponent(post, new TransformComponent(new Vector2(30f, 0f)));
        _entities.AddComponent(post, new WorldPropComponent
        {
            Kind = WorldPropKind.TrainingPost,
            EffectRadius = 72f,
        });

        PressInteract(system);

        Assert.True(system.Dialogue.IsVisible);
        Assert.True(system.IsTrainingDialogueOpen);
        Assert.Equal(CampTrainingService.TitleKey, system.Dialogue.NpcNameKey);
        Assert.Equal(CampTrainingService.FlavourKey, system.Dialogue.TextKey);
        Assert.Equal(3, system.Dialogue.Options.Count);
        Assert.Contains(system.Dialogue.Options, option => option.OptionId == CampTrainingService.DuelOptionId);
        Assert.Contains(system.Dialogue.Options, option => option.OptionId == CampTrainingService.SwarmOptionId);
        Assert.Contains(system.Dialogue.Options, option => option.OptionId == DialogueOverlay.LeaveOptionId);

        Assert.True(system.Dialogue.Select(2));
        Assert.False(system.ConfirmDialogue());

        Assert.False(system.Dialogue.IsVisible);
        Assert.False(training.IsActive);
        Assert.Equal(EntityManager.InvalidEntity, training.PlayerId);
        Assert.True(_entities.IsAlive(player));
        training.Dispose();
    }

    [Fact]
    public void ConfirmingTrainingWaveSpawnsMarkedEnemiesAndAdvancesOnDeaths()
    {
        CreatePlayer(Vector2.Zero, Vector2.UnitX);
        CampTrainingService training = CreateTraining(out _);
        InteractionSystem system = new(_entities, _events, _input, _quests, _progression, training: training);

        int post = _entities.CreateEntity();
        _entities.AddComponent(post, new TransformComponent(new Vector2(30f, 0f)));
        _entities.AddComponent(post, new WorldPropComponent
        {
            Kind = WorldPropKind.TrainingPost,
            EffectRadius = 72f,
        });

        PressInteract(system);
        Assert.True(system.Dialogue.Select(0));
        Assert.True(system.ConfirmDialogue());

        Assert.True(training.IsActive);
        Assert.Equal(2, training.WaveCount);
        Assert.Equal(0, training.WaveIndex);
        Assert.Single(training.ActiveEnemyIds);
        Assert.True(_entities.HasComponent<TrainingEnemyComponent>(training.ActiveEnemyIds[0]));

        _events.Publish(new EntityDiedEvent(training.ActiveEnemyIds[0], training.PlayerId));

        Assert.True(training.IsActive);
        Assert.Equal(1, training.WaveIndex);
        Assert.Equal(3, training.ActiveEnemyIds.Count);

        int[] swarm = new int[training.ActiveEnemyIds.Count];

        for (int i = 0; i < swarm.Length; i++)
        {
            swarm[i] = training.ActiveEnemyIds[i];
        }

        foreach (int wolf in swarm)
        {
            _events.Publish(new EntityDiedEvent(wolf, training.PlayerId));
        }

        Assert.False(training.IsActive);
        Assert.Empty(training.ActiveEnemyIds);

        foreach (int entity in swarm)
        {
            Assert.False(_entities.IsAlive(entity));
        }

        training.Dispose();
    }

    [Fact]
    public void TrainingEnemiesGrantNoXpLootQuestOrBestiaryCredit()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new TransformComponent(new Vector2(20f, 0f)));
        _entities.AddComponent(enemy, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock)
        {
            XPReward = 25,
            CurrentHealth = 0f,
            MaxHealth = 60f,
        });
        _entities.AddComponent(enemy, new TrainingEnemyComponent());

        QuestService quests = new(_entities, _events, new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["Hunt"] = Quest("Hunt", QuestObjectiveType.KillArchetype, "Beast", 1),
        }, DataLoader.LoadEnemies());
        quests.AcceptQuest("Hunt");
        BestiaryService bestiary = new(_entities, _events);

        _events.Publish(new EntityDiedEvent(enemy, player));

        Assert.Equal(0, GetStats(player).CurrentXP);
        Assert.Equal(QuestState.InProgress, quests.GetState("Hunt"));
        Assert.Equal(0, bestiary.GetKnowledgePoints("DireWolf"));
        Assert.Equal(0, _entities.GetPool<WorldDropComponent>().Count);

        bestiary.Dispose();
        quests.Dispose();
    }

    [Fact]
    public void DeathDuringTrainingKeepsExperienceAndClearsTraining()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        ref StatsComponent stats = ref _entities.GetPool<StatsComponent>().Get(player);
        stats.CurrentXP = 200;
        stats.CurrentHealth = 0f;
        PlayerDeathSystem death = new(_entities, _events, _input);
        CampTrainingService training = CreateTraining(out _);

        Assert.True(training.TryStart(player, CampTrainingService.SwarmOptionId));
        Assert.True(death.IsXpPenaltySuppressed);
        int wolf = training.ActiveEnemyIds[0];

        _events.Publish(new EntityDiedEvent(player, EntityManager.InvalidEntity));

        Assert.Equal(200, GetStats(player).CurrentXP);
        Assert.Equal(0, death.LastLostXp);
        Assert.False(training.IsActive);
        Assert.Empty(training.ActiveEnemyIds);
        Assert.False(_entities.IsAlive(wolf));

        Assert.True(death.Respawn());
        Assert.False(death.IsXpPenaltySuppressed);

        training.Dispose();
        death.Dispose();
    }

    [Fact]
    public void LeavingCampEndsTrainingAndRemovesEnemies()
    {
        int player = CreatePlayer(Vector2.Zero, Vector2.UnitX);
        CampTrainingService training = CreateTraining(out _);

        Assert.True(training.TryStart(player, CampTrainingService.DuelOptionId));
        int enemy = training.ActiveEnemyIds[0];

        _events.Publish(new ZoneChangedEvent("CursedWoods", "ambient_woods"));

        Assert.False(training.IsActive);
        Assert.Empty(training.ActiveEnemyIds);
        Assert.False(_entities.IsAlive(enemy));
        training.Dispose();
    }

    [Fact]
    public void TrainingWavesReferenceValidEnemiesAndLocalizationParity()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        Assert.Equal(2, CampTrainingService.Waves.Length);
        Assert.NotEqual(CampTrainingService.Waves[0].OptionId, CampTrainingService.Waves[1].OptionId);

        foreach (TrainingWaveDefinition wave in CampTrainingService.Waves)
        {
            Assert.NotEmpty(wave.EnemyIds);

            foreach (string enemyId in wave.EnemyIds)
            {
                Assert.True(enemies.ContainsKey(enemyId), $"Training wave references unknown enemy '{enemyId}'.");
            }
        }

        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, "Data", "Localization");
        Dictionary<string, string> english = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(localizationDirectory, "en.json")))!;
        Dictionary<string, string> polish = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(localizationDirectory, "pl.json")))!;
        List<string> keys = new()
        {
            CampTrainingService.TitleKey,
            CampTrainingService.FlavourKey,
            CampTrainingService.DuelLabelKey,
            CampTrainingService.SwarmLabelKey,
        };

        foreach (string key in keys)
        {
            Assert.True(english.ContainsKey(key), $"Missing English key '{key}'.");
            Assert.True(polish.ContainsKey(key), $"Missing Polish key '{key}'.");
            Assert.NotEqual(english[key], polish[key]);
        }

        Assert.True(Regex.Count(english[CampTrainingService.FlavourKey], @"[.!?]") >= 2);
        Assert.True(Regex.Count(polish[CampTrainingService.FlavourKey], @"[.!?]") >= 2);
    }

    private CampTrainingService CreateTraining(out ZoneTransitionService zoneTransitions)
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        Dictionary<string, ZoneDefinition> zones = new(StringComparer.OrdinalIgnoreCase)
        {
            [CampTrainingService.CampZoneId] = new ZoneDefinition
            {
                Id = CampTrainingService.CampZoneId,
                Kind = ZoneKind.Safe,
                MapPath = "Maps/vaelmoor_camp.png",
                GroundTextureKey = "zone_camp_ground",
                WallTextureKey = "wall_camp",
                AmbientAudioKey = "ambient_camp",
                BiomeTags = new[] { "Camp" },
            },
        };
        zoneTransitions = new ZoneTransitionService(
            _entities,
            _events,
            zones,
            enemies,
            _ => ZoneLoaderService.ParseLayout(CreateFloorPixels(24, 18), 24, 18));
        return new CampTrainingService(_entities, _events, enemies, zoneTransitions);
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
