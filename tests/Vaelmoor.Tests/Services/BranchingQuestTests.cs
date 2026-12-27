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

public sealed class BranchingQuestTests : IDisposable
{
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly Dictionary<string, EnemyDefinition> _enemies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, QuestDefinition> _quests = new(StringComparer.OrdinalIgnoreCase);
    private readonly QuestService _service;

    public BranchingQuestTests()
    {
        _enemies["Bandit"] = Enemy("Bandit", EnemyArchetype.Human);
        _quests["BreakTheBandits"] = new QuestDefinition
        {
            Id = "BreakTheBandits",
            TitleKey = "quest.breakTheBandits.title",
            DescriptionKey = "quest.breakTheBandits.description",
            IntroDialogueKey = "quest.breakTheBandits.intro",
            InProgressDialogueKey = "quest.breakTheBandits.inProgress",
            TurnInDialogueKey = "quest.breakTheBandits.turnIn",
            IdleChatterKey = "quest.breakTheBandits.idle",
            Objectives = new[]
            {
                new QuestObjectiveDefinition { Type = QuestObjectiveType.KillArchetype, TargetId = "Human", RequiredCount = 1 },
            },
            Rewards = new QuestRewardDefinition { XP = 160, ItemIds = new[] { "WardenChainmail" } },
            SpareEnemyId = "BanditLieutenant",
            SpareHealthThreshold = 0.25f,
            SpareRewardItemId = "BanditLedger",
            Branches = new[]
            {
                new QuestBranchDefinition
                {
                    BranchId = "A",
                    TargetNpcId = "Quartermaster",
                    TitleKey = "quest.breakTheBandits.branch.quartermaster.title",
                    ChoicePromptKey = "quest.breakTheBandits.branch.quartermaster.prompt",
                    Rewards = new QuestRewardDefinition { XP = 160, ItemIds = new[] { "WardenChainmail" }, Gold = 120 },
                    WorldFlagSet = new[] { "quartermaster_loyal" },
                },
                new QuestBranchDefinition
                {
                    BranchId = "B",
                    TargetNpcId = "Warden",
                    TitleKey = "quest.breakTheBandits.branch.warden.title",
                    ChoicePromptKey = "quest.breakTheBandits.branch.warden.prompt",
                    Rewards = new QuestRewardDefinition { XP = 160 },
                    WorldFlagSet = new[] { "warden_trusted" },
                    Modifiers = new QuestBranchModifiers { SkillPoints = 2, CampUpgradeCostMultiplier = 0.8f },
                },
            },
        };
        _quests["HeartOfTheMire"] = new QuestDefinition
        {
            Id = "HeartOfTheMire",
            TitleKey = "quest.heartOfTheMire.title",
            DescriptionKey = "quest.heartOfTheMire.description",
            Objectives = new[]
            {
                new QuestObjectiveDefinition { Type = QuestObjectiveType.CollectItem, TargetId = "SwampHeart", RequiredCount = 1 },
            },
            Rewards = new QuestRewardDefinition { XP = 400 },
            Branches = new[]
            {
                new QuestBranchDefinition
                {
                    BranchId = "A",
                    Rewards = new QuestRewardDefinition { XP = 400, ItemIds = new[] { "LanternOfDawn" } },
                    WorldFlagSet = new[] { "heart_purified" },
                    Modifiers = new QuestBranchModifiers
                    {
                        DreadAccumulationMultiplier = 0.75f,
                        LanternFuelEfficiencyMultiplier = 1.35f,
                    },
                },
                new QuestBranchDefinition
                {
                    BranchId = "B",
                    Rewards = new QuestRewardDefinition { XP = 400 },
                    WorldFlagSet = new[] { "heart_consumed" },
                    Modifiers = new QuestBranchModifiers
                    {
                        AllDamageMultiplier = 1.15f,
                        MaxHealthBonus = 20f,
                        MinDreadFloor = 35f,
                    },
                },
            },
        };

        _service = new QuestService(_entities, _events, _quests, _enemies);
    }

    public void Dispose()
    {
        _service.Dispose();
    }

    [Fact]
    public void BranchDefinitionHasExpectedFields()
    {
        QuestDefinition quest = _quests["BreakTheBandits"];
        Assert.Equal(2, quest.Branches.Count);
        QuestBranchDefinition branch = quest.Branches[0];
        Assert.Equal("A", branch.BranchId);
        Assert.NotNull(branch.Rewards);
        Assert.Contains("quartermaster_loyal", branch.WorldFlagSet);
    }

    [Fact]
    public void CompletingBranchSetsWorldFlag()
    {
        int player = CreatePlayer();
        Assert.True(_service.AcceptQuest("BreakTheBandits"));
        _events.Publish(new EntityDiedEvent(CreateEnemy(), player));
        Assert.True(_service.TryResolveBranch(player, "BreakTheBandits", "A", out QuestDefinition definition));
        Assert.Equal("BreakTheBandits", definition.Id);
        Assert.Contains("quartermaster_loyal", _service.WorldFlags);
        Assert.True(_service.HasWorldFlag("quartermaster_loyal"));
    }

    [Fact]
    public void CompletingBranchBlocksMutuallyExclusiveBranch()
    {
        int player = CreatePlayer();
        Assert.True(_service.AcceptQuest("BreakTheBandits"));
        _events.Publish(new EntityDiedEvent(CreateEnemy(), player));
        Assert.True(_service.TryResolveBranch(player, "BreakTheBandits", "A"));
        Assert.False(_service.TryResolveBranch(player, "BreakTheBandits", "B"));
        Assert.False(_service.HasWorldFlag("warden_trusted"));
    }

    [Fact]
    public void HeartConsumeBranchAppliesPermanentModifiers()
    {
        int player = CreatePlayer();
        Assert.True(_service.AcceptQuest("HeartOfTheMire"));
        _events.Publish(new ItemCollectedEvent(player, "SwampHeart", 1));
        Assert.True(_service.TryResolveBranch(player, "HeartOfTheMire", "B"));
        StatsComponent stats = _entities.GetPool<StatsComponent>().Get(player);
        Assert.Equal(1.15f, stats.AllDamageMultiplier, 3);
        Assert.Equal(120f, stats.MaxHealth, 3);
        Assert.Equal(35f, stats.MinDreadFloor, 3);
    }

    [Fact]
    public void HeartPurifyBranchAppliesPermanentModifiers()
    {
        int player = CreatePlayer();
        Assert.True(_service.AcceptQuest("HeartOfTheMire"));
        _events.Publish(new ItemCollectedEvent(player, "SwampHeart", 1));
        Assert.True(_service.TryResolveBranch(player, "HeartOfTheMire", "A"));
        StatsComponent stats = _entities.GetPool<StatsComponent>().Get(player);
        Assert.Equal(0.75f, stats.DreadAccumulationMultiplier, 3);
        Assert.Equal(1.35f, stats.LanternFuelEfficiencyMultiplier, 3);
    }

    [Fact]
    public void InteractingWithAvailableQuestOpensIntroWithoutAccepting()
    {
        int player = CreatePlayer();
        int npc = CreateNpc(new Vector2(30f, 0f), "Quartermaster", "BreakTheBandits");
        using ProgressionSystem progression = new(_entities, _events, _enemies, SkillCatalog.Empty);
        FakeInputSource source = new();
        InputService input = new(source);
        InteractionSystem interaction = new(_entities, _events, input, _service, progression);

        PressInteract(source, input, interaction);

        Assert.Equal(npc, interaction.LastInteractedNpc);
        Assert.Equal(DialogueKind.Intro, interaction.Dialogue.Kind);
        Assert.True(interaction.Dialogue.IsVisible);
        Assert.Equal("BreakTheBandits", interaction.Dialogue.QuestId);
        Assert.Equal("npc.quartermaster.name", interaction.Dialogue.NpcNameKey);
        Assert.Equal("Quartermaster", interaction.Dialogue.PortraitKey);
        Assert.Equal("quest.breakTheBandits.intro", interaction.Dialogue.TextKey);
        Assert.Equal(2, interaction.Dialogue.Options.Count);
        Assert.Equal(DialogueOverlay.AcceptOptionId, interaction.Dialogue.Options[0].OptionId);
        Assert.Equal(DialogueOverlay.DeclineOptionId, interaction.Dialogue.Options[1].OptionId);
        Assert.Equal(QuestState.Available, _service.GetState("BreakTheBandits"));
        Assert.Empty(_service.ActiveQuests);
        Assert.Equal(string.Empty, interaction.LastTransitionedQuestId);

        Assert.True(interaction.ConfirmDialogue());

        Assert.Equal(QuestState.InProgress, _service.GetState("BreakTheBandits"));
        Assert.Equal("BreakTheBandits", interaction.LastTransitionedQuestId);
        Assert.Equal(QuestState.InProgress, interaction.LastTransitionState);
        Assert.False(interaction.Dialogue.IsVisible);
    }

    [Fact]
    public void DecliningIntroLeavesQuestAvailable()
    {
        CreatePlayer();
        CreateNpc(new Vector2(30f, 0f), "Quartermaster", "BreakTheBandits");
        using ProgressionSystem progression = new(_entities, _events, _enemies, SkillCatalog.Empty);
        FakeInputSource source = new();
        InputService input = new(source);
        InteractionSystem interaction = new(_entities, _events, input, _service, progression);

        PressInteract(source, input, interaction);
        Assert.True(interaction.Dialogue.Select(1));

        Assert.False(interaction.ConfirmDialogue());
        Assert.Equal(QuestState.Available, _service.GetState("BreakTheBandits"));
        Assert.Empty(_service.ActiveQuests);
        Assert.Equal(string.Empty, interaction.LastTransitionedQuestId);
        Assert.False(interaction.Dialogue.IsVisible);
    }

    [Fact]
    public void BranchTurnInThroughDialogueGrantsBranchRewards()
    {
        int player = CreatePlayer();
        CreateNpc(new Vector2(30f, 0f), "Quartermaster", "BreakTheBandits");
        using ProgressionSystem progression = new(_entities, _events, _enemies, SkillCatalog.Empty);
        FakeInputSource source = new();
        InputService input = new(source);
        InteractionSystem interaction = new(_entities, _events, input, _service, progression);

        PressInteract(source, input, interaction);
        Assert.True(interaction.ConfirmDialogue());
        _events.Publish(new EntityDiedEvent(CreateEnemy(), player));

        PressInteract(source, input, interaction);
        Assert.Equal(DialogueKind.BranchChoice, interaction.Dialogue.Kind);
        Assert.Equal("quest.breakTheBandits.turnIn", interaction.Dialogue.TextKey);
        Assert.Single(interaction.Dialogue.Choices);
        Assert.Equal("A", interaction.Dialogue.Choices[0].BranchId);

        Assert.True(interaction.ConfirmDialogue());
        Assert.Equal(QuestState.Completed, _service.GetState("BreakTheBandits"));
        Assert.True(_service.HasWorldFlag("quartermaster_loyal"));
        Assert.Equal(120, _entities.GetPool<InventoryComponent>().Get(player).Gold);
        Assert.Contains(_entities.GetPool<InventoryComponent>().Get(player).Items, slot => slot.ItemId == "WardenChainmail");
    }

    [Fact]
    public void ShippedBranchesExposeRewardsModifiersAndSpareFields()
    {
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        QuestDefinition bandits = quests["BreakTheBandits"];
        Assert.Equal("BanditLieutenant", bandits.SpareEnemyId);
        Assert.Equal(0.25f, bandits.SpareHealthThreshold, 3);
        Assert.Equal("BanditLedger", bandits.SpareRewardItemId);
        QuestBranchDefinition quartermaster = bandits.Branches[0];
        Assert.Equal(120, quartermaster.Rewards.Gold);
        QuestBranchDefinition warden = bandits.Branches[1];
        Assert.Equal(2, warden.Modifiers.SkillPoints);
        Assert.Equal(0.8f, warden.Modifiers.CampUpgradeCostMultiplier, 3);

        QuestBranchDefinition purify = quests["HeartOfTheMire"].Branches[0];
        Assert.Equal(0.75f, purify.Modifiers.DreadAccumulationMultiplier, 3);
        Assert.Equal(1.35f, purify.Modifiers.LanternFuelEfficiencyMultiplier, 3);
        QuestBranchDefinition consume = quests["HeartOfTheMire"].Branches[1];
        Assert.Equal(1.15f, consume.Modifiers.AllDamageMultiplier, 3);
        Assert.Equal(20f, consume.Modifiers.MaxHealthBonus, 3);
        Assert.Equal(35f, consume.Modifiers.MinDreadFloor, 3);

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();
        Assert.True(items.ContainsKey("BanditLedger"));
        Assert.True(items.ContainsKey("LanternOfDawn"));
    }

    [Fact]
    public void SpareBanditLieutenantGivesLedgerOnceBelowThreshold()
    {
        int player = CreatePlayer();
        int lieutenant = CreateEnemy();
        _entities.GetPool<StatsComponent>().Get(lieutenant).ClassId = "BanditLieutenant";
        Assert.True(_service.AcceptQuest("BreakTheBandits"));

        // Above 25% health the enemy cannot be spared.
        _entities.GetPool<StatsComponent>().Get(lieutenant).CurrentHealth = 10f;
        Assert.False(_service.TrySpareEnemy(player, lieutenant));

        _entities.GetPool<StatsComponent>().Get(lieutenant).CurrentHealth = 2.5f;
        Assert.True(_service.TrySpareEnemy(player, lieutenant));
        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        Assert.Contains(inventory.Items, slot => slot.ItemId == "BanditLedger");

        // A second interact must not grant a second ledger.
        Assert.False(_service.TrySpareEnemy(player, lieutenant));
        Assert.Single(inventory.Items);
    }

    [Fact]
    public void BranchModifiersRoundTripThroughSaveData()
    {
        int player = CreatePlayer();
        Assert.True(_service.AcceptQuest("HeartOfTheMire"));
        _events.Publish(new ItemCollectedEvent(player, "SwampHeart", 1));
        Assert.True(_service.TryResolveBranch(player, "HeartOfTheMire", "B"));
        Assert.True(_service.AcceptQuest("BreakTheBandits"));
        _events.Publish(new EntityDiedEvent(CreateEnemy(), player));
        Assert.True(_service.TryResolveBranch(player, "BreakTheBandits", "B"));

        string saveDirectory = Path.Combine(Path.GetTempPath(), "vaelmoor-branch-save-" + Guid.NewGuid().ToString("N"));
        InventoryService inventoryService = new(_entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        SaveService saveService = new(_entities, _service, inventoryService, saveDirectory);
        Assert.True(saveService.Save(player));

        QuestService restoredQuests = new(_entities, _events, _quests, _enemies);
        SaveService restoredSave = new(_entities, restoredQuests, inventoryService, saveDirectory);
        int target = CreatePlayer();
        Assert.True(restoredSave.Apply(target, saveService.Load()!));

        StatsComponent stats = _entities.GetPool<StatsComponent>().Get(target);
        Assert.Equal(1.15f, stats.AllDamageMultiplier, 3);
        Assert.Equal(120f, stats.MaxHealth, 3);
        Assert.Equal(35f, stats.MinDreadFloor, 3);
        Assert.Equal(0.8f, restoredQuests.CampUpgradeCostMultiplier, 3);
        Assert.Equal("B", restoredQuests.GetResolvedBranch("HeartOfTheMire"));
        Assert.True(restoredQuests.HasWorldFlag("heart_consumed"));
        Assert.True(restoredQuests.HasWorldFlag("warden_trusted"));

        restoredQuests.Dispose();
        if (Directory.Exists(saveDirectory))
        {
            Directory.Delete(saveDirectory, recursive: true);
        }
    }

    [Fact]
    public void WorldFlagsRoundTripThroughSaveData()
    {
        int player = CreatePlayer();
        Assert.True(_service.AcceptQuest("BreakTheBandits"));
        _events.Publish(new EntityDiedEvent(CreateEnemy(), player));
        Assert.True(_service.TryResolveBranch(player, "BreakTheBandits", "A"));

        string saveDirectory = Path.Combine(Path.GetTempPath(), "vaelmoor-branch-tests-" + Guid.NewGuid().ToString("N"));
        InventoryService inventoryService = new(_entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        SaveService saveService = new(_entities, _service, inventoryService, saveDirectory);

        Assert.True(saveService.Save(player));

        QuestService restoredQuests = new(_entities, _events, _quests, _enemies);
        SaveService restoredSave = new(_entities, restoredQuests, inventoryService, saveDirectory);
        int target = CreatePlayer();
        Assert.True(restoredSave.Apply(target, saveService.Load()!));
        Assert.Contains("quartermaster_loyal", restoredQuests.WorldFlags);

        restoredQuests.Dispose();
        if (Directory.Exists(saveDirectory))
        {
            Directory.Delete(saveDirectory, recursive: true);
        }
    }

    [Fact]
    public void QuartermasterDialogueOffersQuestAndTradeFlow()
    {
        int player = CreatePlayer();
        CreateNpc(new Vector2(30f, 0f), "Quartermaster", "BreakTheBandits", shopId: "quartermaster_shop");
        using ProgressionSystem progression = new(_entities, _events, _enemies, SkillCatalog.Empty);
        FakeInputSource source = new();
        InputService input = new(source);
        InteractionSystem interaction = new(_entities, _events, input, _service, progression);
        ShopOpenRequestedEvent? requested = null;
        _events.Subscribe<ShopOpenRequestedEvent>(evt => requested = evt);

        PressInteract(source, input, interaction);

        Assert.Equal(DialogueKind.Intro, interaction.Dialogue.Kind);
        Assert.Contains(interaction.Dialogue.Options, option => option.OptionId == DialogueOverlay.AcceptOptionId);
        Assert.Contains(interaction.Dialogue.Options, option => option.OptionId == DialogueOverlay.DeclineOptionId);
        Assert.Contains(interaction.Dialogue.Options, option => option.OptionId == DialogueOverlay.TradeOptionId);

        // [Trade & Forge] transitions to the shop without accepting or hiding the quest.
        int tradeIndex = FindOption(interaction.Dialogue.Options, DialogueOverlay.TradeOptionId);
        Assert.True(interaction.Dialogue.Select(tradeIndex));
        Assert.False(interaction.ConfirmDialogue());
        Assert.False(interaction.Dialogue.IsVisible);
        Assert.Equal("quartermaster_shop", interaction.LastRequestedShopId);
        Assert.NotNull(requested);
        Assert.Equal("quartermaster_shop", requested!.Value.ShopId);
        Assert.Equal(QuestState.Available, _service.GetState("BreakTheBandits"));

        // Intro -> Accept -> TurnIn still works through the same dialogue.
        PressInteract(source, input, interaction);
        Assert.Equal(DialogueKind.Intro, interaction.Dialogue.Kind);
        Assert.True(interaction.ConfirmDialogue());
        Assert.Equal(QuestState.InProgress, _service.GetState("BreakTheBandits"));

        _events.Publish(new EntityDiedEvent(CreateEnemy(), player));
        PressInteract(source, input, interaction);
        Assert.Equal(DialogueKind.BranchChoice, interaction.Dialogue.Kind);
        Assert.Equal("quest.breakTheBandits.turnIn", interaction.Dialogue.TextKey);
        Assert.Contains(interaction.Dialogue.Options, option => option.OptionId == DialogueOverlay.TradeOptionId);

        Assert.True(interaction.ConfirmDialogue());
        Assert.Equal(QuestState.Completed, _service.GetState("BreakTheBandits"));
    }

    [Fact]
    public void NpcWithoutAQuestShowsIdleChatterDialogue()
    {
        CreatePlayer();
        CreateNpc(new Vector2(30f, 0f), "CampScout", string.Empty, idleChatterKey: "npc.campScout.greeting");
        using ProgressionSystem progression = new(_entities, _events, _enemies, SkillCatalog.Empty);
        FakeInputSource source = new();
        InputService input = new(source);
        InteractionSystem interaction = new(_entities, _events, input, _service, progression);

        PressInteract(source, input, interaction);

        Assert.Equal(DialogueKind.IdleChatter, interaction.Dialogue.Kind);
        Assert.True(interaction.Dialogue.IsVisible);
        Assert.Equal("CampScout", interaction.Dialogue.NpcId);
        Assert.Equal("npc.campScout.greeting", interaction.Dialogue.TextKey);
        Assert.Contains(interaction.Dialogue.Options, option => option.OptionId == DialogueOverlay.LeaveOptionId);
        Assert.Empty(_service.ActiveQuests);
    }

    [Fact]
    public void ShippedFinaleQuestNamesWardenAndOffersEndingBranches()
    {
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        QuestDefinition finale = quests["extinguishTheVoid"];

        Assert.Equal("PurgeTheAshSwamp", finale.PrerequisiteQuestId);
        Assert.True(finale.CompletesCampaign);
        Assert.Equal(QuestObjectiveType.KillEnemy, Assert.Single(finale.Objectives).Type);
        Assert.Equal("VoidShepherd", finale.Objectives[0].TargetId);
        Assert.Equal(2, finale.Branches.Count);
        Assert.All(finale.Branches, branch => Assert.Equal("Warden", branch.TargetNpcId));
        Assert.Equal("ending_rekindle", Assert.Single(finale.Branches[0].WorldFlagSet));
        Assert.Equal("ending_embrace_ash", Assert.Single(finale.Branches[1].WorldFlagSet));
    }

    [Fact]
    public void ExtinguishTheVoidRecordsTheEndingAndDefersVictoryUntilTheWholeCampaignIsDone()
    {
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        using QuestService service = new(_entities, _events, quests, enemies);
        using RunTelemetry telemetry = new(_entities, _events, service);
        List<CampaignVictoryEvent> victories = new();
        _events.Subscribe<CampaignVictoryEvent>(victories.Add);

        int player = CreatePlayer();
        Assert.True(service.RestoreCompletedQuest("GatherGraveMoss"));
        Assert.True(service.RestoreCompletedQuest("PurgeTheAshSwamp"));
        Assert.True(service.AcceptQuest("HeartOfTheMire"));
        _events.Publish(new ItemCollectedEvent(player, "SwampHeart", 1));
        Assert.True(service.TryResolveBranch(player, "HeartOfTheMire", "A"));
        _events.Publish(new QuestCompletedEvent(player, "HeartOfTheMire", branchConfirmed: true));
        Assert.Empty(victories);

        Assert.True(service.AcceptQuest("extinguishTheVoid"));
        Assert.Equal(QuestState.InProgress, service.GetState("extinguishTheVoid"));

        int shepherd = _entities.CreateEntity();
        _entities.AddComponent(shepherd, new StatsComponent("VoidShepherd", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 100f,
        });
        _events.Publish(new EntityDiedEvent(shepherd, player));
        Assert.Equal(QuestState.ReadyToTurnIn, service.GetState("extinguishTheVoid"));

        Assert.True(service.TryResolveBranch(player, "extinguishTheVoid", "B"));
        Assert.Equal(QuestState.Completed, service.GetState("extinguishTheVoid"));
        Assert.True(service.HasWorldFlag("ending_embrace_ash"));
        Assert.False(service.HasWorldFlag("ending_rekindle"));

        _events.Publish(new QuestCompletedEvent(player, "extinguishTheVoid", branchConfirmed: true));
        CampaignVictoryEvent victory = Assert.Single(victories);
        Assert.Equal(2, victory.QuestBranches);
        Assert.True(telemetry.HasVictory);
    }

    [Fact]
    public void EndingWorldFlagSurvivesSaveLoadAndResetsOnTheNextPilgrimage()
    {
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        using QuestService service = new(_entities, _events, quests, enemies);
        int player = CreatePlayer();
        Assert.True(service.RestoreCompletedQuest("GatherGraveMoss"));
        Assert.True(service.RestoreCompletedQuest("PurgeTheAshSwamp"));
        Assert.True(service.AcceptQuest("HeartOfTheMire"));
        _events.Publish(new ItemCollectedEvent(player, "SwampHeart", 1));
        Assert.True(service.TryResolveBranch(player, "HeartOfTheMire", "A"));
        Assert.True(service.AcceptQuest("extinguishTheVoid"));
        int shepherd = _entities.CreateEntity();
        _entities.AddComponent(shepherd, new StatsComponent("VoidShepherd", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 100f,
        });
        _events.Publish(new EntityDiedEvent(shepherd, player));
        Assert.True(service.TryResolveBranch(player, "extinguishTheVoid", "A"));

        string saveDirectory = Path.Combine(Path.GetTempPath(), "vaelmoor-finale-save-" + Guid.NewGuid().ToString("N"));
        InventoryService inventoryService = new(_entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        using SaveService saveService = new(_entities, service, inventoryService, saveDirectory);
        Assert.True(saveService.Save(player));

        SaveData saved = Assert.IsType<SaveData>(saveService.Load());
        Assert.Contains("ending_rekindle", saved.WorldFlags);

        using QuestService restoredQuests = new(_entities, _events, quests, enemies);
        using SaveService restoredSave = new(_entities, restoredQuests, inventoryService, saveDirectory);
        Assert.True(restoredSave.Apply(player, saved));
        Assert.True(restoredQuests.HasWorldFlag("ending_rekindle"));

        SaveData next = Assert.IsType<SaveData>(saveService.CreateNewGamePlusSave(saved));
        Assert.Equal(1, next.NewGamePlusCycle);
        Assert.Empty(next.WorldFlags);

        if (Directory.Exists(saveDirectory))
        {
            Directory.Delete(saveDirectory, recursive: true);
        }
    }

    [Fact]
    public void EndingKeysExistInBothLocalizationCatalogues()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "Data", "Localization");
        string[] keys =
        {
            "ui.victory.ending.rekindle.title",
            "ui.victory.ending.rekindle.summary",
            "ui.victory.ending.embraceAsh.title",
            "ui.victory.ending.embraceAsh.summary",
            "world.flag.ending_rekindle",
            "world.flag.ending_embrace_ash",
            "quest.extinguishTheVoid.title",
            "quest.extinguishTheVoid.branch.rekindle.title",
            "quest.extinguishTheVoid.branch.embraceAsh.title",
        };

        foreach (string language in new[] { "en", "pl" })
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, language + ".json")));

            foreach (string key in keys)
            {
                Assert.True(document.RootElement.TryGetProperty(key, out _), $"Missing localization key '{key}' in {language}.json.");
            }
        }
    }

    [Fact]
    public void WorldFlagsGateCampDialogueVariantsForBanditOutcomes()
    {
        Assert.Equal("npc.campScout.greeting", ReadNpcDialogueTextKey("CampScout", null));
        Assert.Equal("npc.campScout.dialogue.quartermaster_loyal", ReadNpcDialogueTextKey("CampScout", "quartermaster_loyal"));
        Assert.Equal("npc.campScout.dialogue.warden_trusted", ReadNpcDialogueTextKey("CampScout", "warden_trusted"));

        string defaultWarden = ReadNpcDialogueTextKey("Warden", null);
        string loyalWarden = ReadNpcDialogueTextKey("Warden", "quartermaster_loyal");
        string trustedWarden = ReadNpcDialogueTextKey("Warden", "warden_trusted");

        Assert.Equal("npc.warden.dialogue.quartermaster_loyal", loyalWarden);
        Assert.Equal("npc.warden.dialogue.warden_trusted", trustedWarden);
        Assert.NotEqual(defaultWarden, loyalWarden);
        Assert.NotEqual(defaultWarden, trustedWarden);
        Assert.NotEqual(loyalWarden, trustedWarden);
    }

    [Fact]
    public void WorldFlagsGateCampDialogueVariantsForMireOutcomes()
    {
        Assert.Equal("npc.campHealer.greeting", ReadNpcDialogueTextKey("CampHealer", null));
        Assert.Equal("npc.campHealer.dialogue.heart_purified", ReadNpcDialogueTextKey("CampHealer", "heart_purified"));
        Assert.Equal("npc.campHealer.dialogue.heart_consumed", ReadNpcDialogueTextKey("CampHealer", "heart_consumed"));

        string defaultWitch = ReadNpcDialogueTextKey("MossWitch", null);
        string purifiedWitch = ReadNpcDialogueTextKey("MossWitch", "heart_purified");
        string consumedWitch = ReadNpcDialogueTextKey("MossWitch", "heart_consumed");

        Assert.Equal("npc.mossWitch.dialogue.heart_purified", purifiedWitch);
        Assert.Equal("npc.mossWitch.dialogue.heart_consumed", consumedWitch);
        Assert.NotEqual(defaultWitch, purifiedWitch);
        Assert.NotEqual(defaultWitch, consumedWitch);
        Assert.NotEqual(purifiedWitch, consumedWitch);
    }

    [Fact]
    public void WorldFlagReactiveProseIsLocalizedInBothLanguagesWithAuthoredSentences()
    {
        Dictionary<string, string> english = LoadLocalization("en");
        Dictionary<string, string> polish = LoadLocalization("pl");

        Assert.Equal(
            english.Keys.OrderBy(key => key, StringComparer.Ordinal),
            polish.Keys.OrderBy(key => key, StringComparer.Ordinal));

        string[] reactiveKeys =
        {
            "npc.warden.dialogue.quartermaster_loyal",
            "npc.warden.dialogue.warden_trusted",
            "npc.campScout.dialogue.quartermaster_loyal",
            "npc.campScout.dialogue.warden_trusted",
            "npc.mossWitch.dialogue.heart_purified",
            "npc.mossWitch.dialogue.heart_consumed",
            "npc.campHealer.dialogue.heart_purified",
            "npc.campHealer.dialogue.heart_consumed",
            "shop.quartermaster.line.quartermasterLoyal",
            "shop.quartermaster.line.wardenTrusted",
            "shop.quartermaster.line.heartPurified",
            "shop.quartermaster.line.heartConsumed",
        };

        foreach (string key in reactiveKeys)
        {
            Assert.True(english.TryGetValue(key, out string? enText), $"Missing '{key}' in en.json.");
            Assert.True(polish.TryGetValue(key, out string? plText), $"Missing '{key}' in pl.json.");
            Assert.False(string.IsNullOrWhiteSpace(enText));
            Assert.False(string.IsNullOrWhiteSpace(plText));
            Assert.NotEqual(enText, plText);
            Assert.True(CountSentences(enText!) >= 2, $"'{key}' needs at least two authored sentences in en.json.");
            Assert.True(CountSentences(plText!) >= 2, $"'{key}' needs at least two authored sentences in pl.json.");
        }
    }

    [Fact]
    public void WorldFlagsChangeMerchantStockPricesAndKeeperLineWhileDefaultIsUnchanged()
    {
        ShopDefinition baseShop = ShopService.LoadShops()["quartermaster_shop"];
        ShopDefinition defaultShop = ResolveShopWithFlag(null);

        Assert.Equal(baseShop.Stock.Count, defaultShop.Stock.Count);
        Assert.Equal(string.Empty, defaultShop.KeeperLineKey);

        for (int i = 0; i < baseShop.Stock.Count; i++)
        {
            Assert.Equal(baseShop.Stock[i].ItemId, defaultShop.Stock[i].ItemId);
            Assert.Equal(baseShop.Stock[i].BuyPrice, defaultShop.Stock[i].BuyPrice);
            Assert.Equal(baseShop.Stock[i].SellPrice, defaultShop.Stock[i].SellPrice);
        }

        ShopDefinition loyal = ResolveShopWithFlag("quartermaster_loyal");
        ShopDefinition trusted = ResolveShopWithFlag("warden_trusted");
        ShopDefinition purified = ResolveShopWithFlag("heart_purified");
        ShopDefinition consumed = ResolveShopWithFlag("heart_consumed");

        string[] keeperLines =
        {
            loyal.KeeperLineKey,
            trusted.KeeperLineKey,
            purified.KeeperLineKey,
            consumed.KeeperLineKey,
        };

        Assert.All(keeperLines, key => Assert.False(string.IsNullOrWhiteSpace(key)));
        Assert.Equal(4, keeperLines.Distinct(StringComparer.Ordinal).Count());

        string[] signatures =
        {
            BuildStockSignature(loyal),
            BuildStockSignature(trusted),
            BuildStockSignature(purified),
            BuildStockSignature(consumed),
        };

        Assert.Equal(4, signatures.Distinct(StringComparer.Ordinal).Count());

        Assert.True(loyal.TryGetEntry("CinderCenser", out ShopStockEntry censer));
        Assert.Equal(180, censer.BuyPrice);
        Assert.False(loyal.TryGetEntry("SilverBolt", out _));
        Assert.True(loyal.TryGetEntry("HealingDraught", out ShopStockEntry loyalDraught));
        Assert.Equal(28, loyalDraught.BuyPrice);

        Assert.True(trusted.TryGetEntry("HealingDraught", out ShopStockEntry trustedDraught));
        Assert.Equal(28, trustedDraught.BuyPrice);
        Assert.True(trusted.TryGetEntry("Lantern", out ShopStockEntry trustedLantern));
        Assert.Equal(90, trustedLantern.BuyPrice);
        Assert.False(trusted.TryGetEntry("RaggedCloak", out _));

        Assert.True(purified.TryGetEntry("GraveMoss", out ShopStockEntry purifiedMoss));
        Assert.Equal(0, purifiedMoss.BuyPrice);
        Assert.Equal(9, purifiedMoss.SellPrice);
        Assert.False(purified.TryGetEntry("GhoulEssence", out _));

        Assert.True(consumed.TryGetEntry("BloodChalice", out ShopStockEntry chalice));
        Assert.Equal(190, chalice.BuyPrice);
        Assert.True(consumed.TryGetEntry("HealingDraught", out ShopStockEntry consumedDraught));
        Assert.Equal(40, consumedDraught.BuyPrice);
        Assert.False(consumed.TryGetEntry("SedativeTincture", out _));
    }

    [Fact]
    public void MerchantVariantPricesDriveTransactionsAndRemovedStockCannotBeBought()
    {
        using QuestService flagService = new(_entities, _events, _quests, _enemies);
        flagService.SetWorldFlag("quartermaster_loyal");
        ShopService shopService = new(
            _entities,
            _events,
            ShopService.LoadShops(),
            ItemLoader.LoadItems(),
            UpgradeCatalog.Load(),
            flagService);

        int player = CreatePlayer();
        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        inventory.Gold = 200;

        Assert.False(shopService.TryBuyItem(player, "quartermaster_shop", "SilverBolt"));
        Assert.Equal(200, inventory.Gold);

        Assert.True(shopService.TryBuyItem(player, "quartermaster_shop", "HealingDraught"));
        Assert.Equal(172, inventory.Gold);
        Assert.Single(inventory.Items, slot => slot.ItemId == "HealingDraught");
    }

    [Fact]
    public void WorldFlagsSpawnDifferentCursedWoodsVariantsWhileDefaultIsUnchanged()
    {
        SpawnedZone defaultWoods = SpawnCursedWoods(null);
        SpawnedZone loyalWoods = SpawnCursedWoods("quartermaster_loyal");
        SpawnedZone trustedWoods = SpawnCursedWoods("warden_trusted");

        Assert.Empty(defaultWoods.Warnings);
        Assert.Empty(loyalWoods.Warnings);
        Assert.Empty(trustedWoods.Warnings);

        Assert.Equal(5, defaultWoods.Result.PropCount);
        Assert.Equal(4, defaultWoods.Result.CoverPropCount);
        Assert.DoesNotContain("CursedWoods:CorpseClue:11,10", ReadPropIds(defaultWoods.Entities));
        Assert.DoesNotContain("CursedWoods:GuardPost:17,10", ReadPropIds(defaultWoods.Entities));

        Assert.Equal(6, loyalWoods.Result.PropCount);
        Assert.Equal(5, loyalWoods.Result.CoverPropCount);
        Assert.Contains("CursedWoods:CorpseClue:11,10", ReadPropIds(loyalWoods.Entities));
        Assert.DoesNotContain("CursedWoods:GuardPost:17,10", ReadPropIds(loyalWoods.Entities));
        Assert.True(HasEntityAt(loyalWoods.Entities, loyalWoods.Layout.GetTileCenter(14, 10)));
        Assert.False(HasEntityAt(loyalWoods.Entities, loyalWoods.Layout.GetTileCenter(19, 10)));

        Assert.Equal(6, trustedWoods.Result.PropCount);
        Assert.Equal(5, trustedWoods.Result.CoverPropCount);
        Assert.Contains("CursedWoods:GuardPost:17,10", ReadPropIds(trustedWoods.Entities));
        Assert.DoesNotContain("CursedWoods:CorpseClue:11,10", ReadPropIds(trustedWoods.Entities));
        Assert.True(HasEntityAt(trustedWoods.Entities, trustedWoods.Layout.GetTileCenter(19, 10)));
        Assert.False(HasEntityAt(trustedWoods.Entities, trustedWoods.Layout.GetTileCenter(14, 10)));
    }

    [Fact]
    public void WorldFlagReactiveShopAndZoneVariantsSurviveSaveAndLoad()
    {
        int player = CreatePlayer();
        Assert.True(_service.AcceptQuest("BreakTheBandits"));
        _events.Publish(new EntityDiedEvent(CreateEnemy(), player));
        Assert.True(_service.TryResolveBranch(player, "BreakTheBandits", "A"));

        string saveDirectory = Path.Combine(Path.GetTempPath(), "vaelmoor-reactive-save-" + Guid.NewGuid().ToString("N"));
        InventoryService inventoryService = new(_entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        using SaveService saveService = new(_entities, _service, inventoryService, saveDirectory);
        Assert.True(saveService.Save(player));

        using QuestService restoredQuests = new(_entities, _events, QuestLoader.LoadQuests(), DataLoader.LoadEnemies());
        using SaveService restoredSave = new(_entities, restoredQuests, inventoryService, saveDirectory);
        int target = CreatePlayer();
        Assert.True(restoredSave.Apply(target, saveService.Load()!));
        Assert.True(restoredQuests.HasWorldFlag("quartermaster_loyal"));

        ShopService restoredShops = new(
            _entities,
            _events,
            ShopService.LoadShops(),
            ItemLoader.LoadItems(),
            UpgradeCatalog.Load(),
            restoredQuests);
        Assert.True(restoredShops.TryGetShop("quartermaster_shop", out ShopDefinition shop));
        Assert.Equal("shop.quartermaster.line.quartermasterLoyal", shop.KeeperLineKey);
        Assert.True(shop.TryGetEntry("CinderCenser", out _));
        Assert.False(shop.TryGetEntry("SilverBolt", out _));

        ZoneDefinition woods = ZoneLoaderService.LoadZones()["CursedWoods"];
        EntityManager zoneEntities = new();
        List<string> warnings = new();
        ZoneSpawnResult result = ZoneLoaderService.SpawnZone(
            zoneEntities,
            woods,
            CreateFlatLayout(40, 25),
            DataLoader.LoadEnemies(),
            new Random(42),
            warnings.Add,
            quests: restoredQuests);

        Assert.Empty(warnings);
        Assert.Equal(6, result.PropCount);
        Assert.Contains("CursedWoods:CorpseClue:11,10", ReadPropIds(zoneEntities));

        if (Directory.Exists(saveDirectory))
        {
            Directory.Delete(saveDirectory, recursive: true);
        }
    }

    private static string ReadNpcDialogueTextKey(string npcId, string? worldFlag)
    {
        EntityManager entities = new();
        EventBus events = new();
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        using QuestService service = new(entities, events, quests, enemies);

        if (worldFlag is not null)
        {
            service.SetWorldFlag(worldFlag);
        }

        ZoneDefinition camp = ZoneLoaderService.LoadZones()["VaelmoorCamp"];
        ZoneNpcDefinition definition = camp.Npcs.First(npc => npc.NpcId == npcId);

        foreach (string questId in quests.Keys)
        {
            service.RestoreCompletedQuest(questId);
        }

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            LanternFuel = StatsComponent.MaxLanternFuel,
        });
        entities.AddComponent(player, new InventoryComponent());
        entities.AddComponent(player, new EquipmentComponent());
        entities.AddComponent(player, new SkillComponent());

        int npc = entities.CreateEntity();
        entities.AddComponent(npc, new TransformComponent(new Vector2(30f, 0f)));
        entities.AddComponent(npc, new NPCComponent(
            definition.NpcId,
            definition.NameKey,
            definition.QuestId,
            NPCComponent.DefaultInteractRange,
            definition.IdleChatterKey,
            definition.ShopId,
            definition.FlagDialogue.ToArray()));

        using ProgressionSystem progression = new(entities, events, enemies, SkillCatalog.Empty);
        FakeInputSource source = new();
        InputService input = new(source);
        InteractionSystem interaction = new(entities, events, input, service, progression);
        PressInteract(source, input, interaction);
        return interaction.Dialogue.TextKey;
    }

    private ShopDefinition ResolveShopWithFlag(string? worldFlag)
    {
        using QuestService flagService = new(_entities, _events, _quests, _enemies);

        if (worldFlag is not null)
        {
            flagService.SetWorldFlag(worldFlag);
        }

        ShopService shopService = new(
            _entities,
            _events,
            ShopService.LoadShops(),
            ItemLoader.LoadItems(),
            UpgradeCatalog.Load(),
            flagService);
        Assert.True(shopService.TryGetShop("quartermaster_shop", out ShopDefinition shop));
        return shop;
    }

    private static string BuildStockSignature(ShopDefinition shop)
    {
        return string.Join(
            '|',
            shop.Stock.Select(entry => $"{entry.ItemId}:{entry.BuyPrice}:{entry.SellPrice}"));
    }

    private static SpawnedZone SpawnCursedWoods(string? worldFlag)
    {
        EntityManager entities = new();
        EventBus events = new();
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        using QuestService service = new(entities, events, quests, enemies);

        if (worldFlag is not null)
        {
            service.SetWorldFlag(worldFlag);
        }

        ZoneDefinition zone = ZoneLoaderService.LoadZones()["CursedWoods"];
        ZoneMapLayout layout = CreateFlatLayout(40, 25);
        List<string> warnings = new();
        ZoneSpawnResult result = ZoneLoaderService.SpawnZone(
            entities,
            zone,
            layout,
            enemies,
            new Random(42),
            warnings.Add,
            quests: service);
        return new SpawnedZone(entities, layout, result, warnings);
    }

    private static ZoneMapLayout CreateFlatLayout(int width, int height)
    {
        Color[] pixels = new Color[width * height];
        Array.Fill(pixels, new Color(120, 80, 120));
        return ZoneLoaderService.ParseLayout(pixels, width, height);
    }

    private static HashSet<string> ReadPropIds(EntityManager entities)
    {
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        ComponentPool<WorldPropComponent> props = entities.GetPool<WorldPropComponent>();
        ReadOnlySpan<int> propEntities = props.Entities;

        for (int i = 0; i < propEntities.Length; i++)
        {
            ids.Add(props.Get(propEntities[i]).PropId);
        }

        return ids;
    }

    private static bool HasEntityAt(EntityManager entities, Vector2 position)
    {
        ComponentPool<TransformComponent> transforms = entities.GetPool<TransformComponent>();
        ReadOnlySpan<int> transformEntities = transforms.Entities;

        for (int i = 0; i < transformEntities.Length; i++)
        {
            if (Vector2.DistanceSquared(transforms.Get(transformEntities[i]).Position, position) < 0.01f)
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, string> LoadLocalization(string language)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Data", "Localization", language + ".json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        Dictionary<string, string> strings = new(StringComparer.Ordinal);

        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            strings[property.Name] = property.Value.GetString() ?? string.Empty;
        }

        return strings;
    }

    private static int CountSentences(string text)
    {
        int count = 0;

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is '.' or '!' or '?')
            {
                count++;
            }
        }

        return count;
    }

    private sealed class SpawnedZone
    {
        public SpawnedZone(EntityManager entities, ZoneMapLayout layout, ZoneSpawnResult result, List<string> warnings)
        {
            Entities = entities;
            Layout = layout;
            Result = result;
            Warnings = warnings;
        }

        public EntityManager Entities { get; }

        public ZoneMapLayout Layout { get; }

        public ZoneSpawnResult Result { get; }

        public List<string> Warnings { get; }
    }

    private static int FindOption(IReadOnlyList<DialogueOption> options, string optionId)
    {
        for (int i = 0; i < options.Count; i++)
        {
            if (string.Equals(options[i].OptionId, optionId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private int CreateNpc(
        Vector2 position,
        string npcId,
        string questId,
        string? idleChatterKey = null,
        string? shopId = null)
    {
        int npc = _entities.CreateEntity();
        _entities.AddComponent(npc, new TransformComponent(position));
        _entities.AddComponent(npc, new NPCComponent(
            npcId,
            "npc." + npcId.ToLowerInvariant() + ".name",
            questId,
            NPCComponent.DefaultInteractRange,
            idleChatterKey,
            shopId));
        return npc;
    }

    private static void PressInteract(FakeInputSource source, InputService input, InteractionSystem interaction)
    {
        source.Keyboard = new KeyboardState(Keys.E);
        input.Update();
        interaction.Update(0f);
        source.Keyboard = new KeyboardState();
        input.Update();
    }

    private int CreatePlayer()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            LanternFuel = StatsComponent.MaxLanternFuel,
        });
        _entities.AddComponent(player, new InventoryComponent());
        _entities.AddComponent(player, new EquipmentComponent());
        _entities.AddComponent(player, new SkillComponent());
        return player;
    }

    private int CreateEnemy()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new StatsComponent("Bandit", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 10f,
        });
        return enemy;
    }

    private static EnemyDefinition Enemy(string id, EnemyArchetype archetype)
    {
        return new EnemyDefinition { Id = id, Archetype = archetype, XPReward = 0 };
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
