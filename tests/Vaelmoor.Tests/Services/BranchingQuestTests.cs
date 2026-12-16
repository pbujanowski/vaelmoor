using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;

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
                    Rewards = new QuestRewardDefinition { XP = 160, ItemIds = new[] { "WardenChainmail" }, Gold = 120 },
                    WorldFlagSet = new[] { "quartermaster_loyal" },
                },
                new QuestBranchDefinition
                {
                    BranchId = "B",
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

    private int CreatePlayer()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(Microsoft.Xna.Framework.Vector2.Zero));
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
}
