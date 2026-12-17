using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class NewGamePlusSaveTests : IDisposable
{
    private const string RustyBlade = "RustyBlade";
    private const string IronShield = "IronShield";
    private const string RaggedCloak = "RaggedCloak";
    private const string Lantern = "Lantern";
    private const string HealingDraught = "HealingDraught";
    private static readonly string[] _shortcutIds = { "AshSwampGate" };

    private readonly string _saveDirectory;
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly Dictionary<string, EnemyDefinition> _enemies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, QuestDefinition> _quests = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items = ItemLoader.LoadItems();
    private readonly QuestService _questService;
    private readonly InventoryService _inventoryService;
    private readonly BestiaryService _bestiary;
    private readonly WorldPropSystem _worldProps;
    private readonly RunTelemetry _telemetry;
    private readonly SaveService _service;

    public NewGamePlusSaveTests()
    {
        _saveDirectory = Path.Combine(Path.GetTempPath(), "vaelmoor-ngplus-save-" + Guid.NewGuid().ToString("N"));

        _enemies["DireWolf"] = new EnemyDefinition
        {
            Id = "DireWolf",
            Archetype = EnemyArchetype.Beast,
        };

        _quests["Hunt"] = new QuestDefinition
        {
            Id = "Hunt",
            TitleKey = "quest.hunt.title",
            DescriptionKey = "quest.hunt.description",
            Objectives = new[]
            {
                new QuestObjectiveDefinition
                {
                    Type = QuestObjectiveType.KillArchetype,
                    TargetId = "Beast",
                    RequiredCount = 2,
                },
            },
        };
        _quests["Gather"] = new QuestDefinition
        {
            Id = "Gather",
            TitleKey = "quest.gather.title",
            DescriptionKey = "quest.gather.description",
            Objectives = new[]
            {
                new QuestObjectiveDefinition
                {
                    Type = QuestObjectiveType.CollectItem,
                    TargetId = "GraveMoss",
                    RequiredCount = 1,
                },
            },
        };

        _questService = new QuestService(_entities, _events, _quests, _enemies);
        _inventoryService = new InventoryService(_entities, _items, UpgradeCatalog.Load());
        _bestiary = new BestiaryService(_entities, _events);
        _worldProps = new WorldPropSystem(_entities, _events, _bestiary);
        _telemetry = new RunTelemetry(_entities, _events);
        _service = new SaveService(
            _entities,
            _questService,
            _inventoryService,
            _saveDirectory,
            worldProps: _worldProps,
            bestiary: _bestiary,
            telemetry: _telemetry,
            events: _events);
    }

    public void Dispose()
    {
        _service.Dispose();
        _telemetry.Dispose();
        _bestiary.Dispose();
        _questService.Dispose();

        if (Directory.Exists(_saveDirectory))
        {
            Directory.Delete(_saveDirectory, recursive: true);
        }
    }

    [Fact]
    public void CreateNewGamePlusSaveCarriesOverProgressAndResetsRunState()
    {
        int player = CreatePlayer();
        PopulateProgress(player);

        SaveData next = Assert.IsType<SaveData>(_service.CreateNewGamePlusSave(player));

        Assert.Equal(1, next.NewGamePlusCycle);
        Assert.True(next.HasCompletedCampaign);
        Assert.Equal("VaelmoorCamp", next.LastCampfireZoneId);
        Assert.Equal("Vanguard", next.ClassId);
        Assert.Equal(4, next.Level);
        Assert.Equal(120, next.CurrentXP);
        Assert.Equal(340, next.NextLevelXP);
        Assert.Equal(2, next.UnspentAttributePoints);
        Assert.Equal(1, next.UnspentSkillPoints);
        Assert.Equal(18, next.Attributes.Strength);
        Assert.Equal(10, next.Attributes.Dexterity);
        Assert.Equal(18, next.Attributes.Vitality);
        Assert.Equal(14, next.Attributes.Endurance);
        Assert.Equal(2, next.UnlockedSkills["swordMastery"]);
        Assert.Equal(450, next.Gold);
        Assert.Equal("ExecutionersIronBrand", next.EquippedRelicId);
        Assert.Equal(RustyBlade, next.EquippedItems.MainHandItemId);
        Assert.Equal(IronShield, next.EquippedItems.OffHandItemId);
        Assert.Equal(RaggedCloak, next.EquippedItems.ArmorItemId);

        InventoryItemSaveData? blade = null;

        foreach (InventoryItemSaveData slot in next.InventoryItems)
        {
            if (slot.ItemId == RustyBlade)
            {
                blade = slot;
            }
        }

        Assert.NotNull(blade);
        Assert.Equal(1, blade.Quantity);
        Assert.Equal(2, blade.UpgradeLevel);
        Assert.Contains(next.InventoryItems, slot => slot.ItemId == HealingDraught && slot.Quantity == 2);
        Assert.Equal(7, next.BestiaryKnowledge["DireWolf"]);

        Assert.Empty(next.ActiveQuests);
        Assert.Empty(next.CompletedQuestIds);
        Assert.Empty(next.WorldFlags);
        Assert.Empty(next.UnlockedShortcuts);
        Assert.Empty(next.ResolvedBranches);
        Assert.Equal(1f, next.CampUpgradeCostMultiplier, 3);
        Assert.Equal(1f, next.DreadAccumulationMultiplier, 3);
        Assert.Equal(1f, next.LanternFuelEfficiencyMultiplier, 3);
        Assert.Equal(1f, next.AllDamageMultiplier, 3);
        Assert.Equal(0f, next.MinDreadFloor, 3);
        Assert.Equal(0f, next.CurrentDread, 3);
        Assert.Equal(StatsComponent.MaxLanternFuel, next.LanternFuel, 3);
        Assert.Equal(220f, next.CurrentHealth, 3);
        Assert.Equal(220f, next.MaxHealth, 3);
        Assert.Equal(120f, next.CurrentStamina, 3);
        Assert.Equal(120f, next.MaxStamina, 3);
        Assert.Equal(0, next.EnemiesSlain);
        Assert.Equal(0, next.ParriesLanded);
        Assert.Equal(0f, next.PlayTimeSeconds);

        Assert.Equal(1, _service.NewGamePlusCycle);
        Assert.True(_service.HasCompletedCampaign);
        Assert.Equal(1, _telemetry.NewGamePlusCycle);
        Assert.Equal(0, _telemetry.EnemiesSlain);
        Assert.Equal(0, _telemetry.ParriesLanded);
        Assert.Equal(0f, _telemetry.PlayTimeSeconds);

        SaveData written = Assert.IsType<SaveData>(_service.Load());
        Assert.Equal(1, written.NewGamePlusCycle);
        Assert.True(written.HasCompletedCampaign);
        Assert.Equal("VaelmoorCamp", written.LastCampfireZoneId);
        Assert.Equal(7, written.BestiaryKnowledge["DireWolf"]);

        Assert.True(_service.Apply(player, next));

        StatsComponent stats = _entities.GetPool<StatsComponent>().Get(player);
        Assert.Equal(4, stats.Level);
        Assert.Equal(120, stats.CurrentXP);
        Assert.Equal(18, stats.Strength);
        Assert.Equal(10, stats.Dexterity);
        Assert.Equal(18, stats.Vitality);
        Assert.Equal(14, stats.Endurance);
        Assert.Equal(220f, stats.MaxHealth, 3);
        Assert.Equal(220f, stats.CurrentHealth, 3);
        Assert.Equal(120f, stats.MaxStamina, 3);
        Assert.Equal(120f, stats.CurrentStamina, 3);
        Assert.Equal(0f, stats.CurrentDread, 3);
        Assert.Equal(StatsComponent.MaxLanternFuel, stats.LanternFuel, 3);
        Assert.Equal(0f, stats.MinDreadFloor, 3);
        Assert.Equal(1f, stats.DreadAccumulationMultiplier, 3);
        Assert.Equal(1f, stats.LanternFuelEfficiencyMultiplier, 3);
        Assert.Equal(1f, stats.AllDamageMultiplier, 3);

        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        Assert.Equal(450, inventory.Gold);
        Assert.Equal("ExecutionersIronBrand", inventory.EquippedRelicId);
        InventorySlot? bladeSlot = null;

        foreach (InventorySlot slot in inventory.Items)
        {
            if (slot.ItemId == RustyBlade)
            {
                bladeSlot = slot;
            }
        }

        Assert.NotNull(bladeSlot);
        Assert.Equal(2, bladeSlot.Value.UpgradeLevel);
        Assert.Contains(
            inventory.Items,
            slot => slot.ItemId == HealingDraught && slot.Quantity == 2);

        EquipmentComponent equipment = _entities.GetPool<EquipmentComponent>().Get(player);
        Assert.Equal(RustyBlade, equipment.MainHandItemId);
        Assert.Equal(2, equipment.MainHandUpgradeLevel);
        Assert.Equal(IronShield, equipment.OffHandItemId);
        Assert.Equal(RaggedCloak, equipment.ArmorItemId);

        SkillComponent skills = _entities.GetPool<SkillComponent>().Get(player);
        Assert.Equal(2, skills.UnspentAttributePoints);
        Assert.Equal(1, skills.UnspentSkillPoints);
        Assert.Equal(2, skills.UnlockedSkills["swordMastery"]);

        Assert.Empty(_questService.ActiveQuests);
        Assert.Empty(_questService.CompletedQuestIds);
        Assert.Empty(_questService.WorldFlags);
        Assert.Empty(_questService.ResolvedBranches);
        Assert.Equal(1f, _questService.CampUpgradeCostMultiplier, 3);
        Assert.Empty(_worldProps.UnlockedShortcuts);
        Assert.Equal(7, _bestiary.GetKnowledge("DireWolf"));
        Assert.Equal(1, _telemetry.NewGamePlusCycle);
        Assert.Equal(0, _telemetry.EnemiesSlain);
        Assert.Equal(0, _telemetry.ParriesLanded);
        Assert.Equal(0f, _telemetry.PlayTimeSeconds);
    }

    [Fact]
    public void CreateNewGamePlusSaveIncrementsTheCycleOnEveryPilgrimage()
    {
        int player = CreatePlayer();

        SaveData first = Assert.IsType<SaveData>(_service.CreateNewGamePlusSave(player));
        Assert.Equal(1, first.NewGamePlusCycle);
        Assert.True(_service.Apply(player, first));

        SaveData second = Assert.IsType<SaveData>(_service.CreateNewGamePlusSave(player));

        Assert.Equal(2, second.NewGamePlusCycle);
        Assert.Equal(2, _service.NewGamePlusCycle);
        Assert.Equal(2, _telemetry.NewGamePlusCycle);
        Assert.Equal(2, Assert.IsType<SaveData>(_service.Load()).NewGamePlusCycle);
    }

    [Fact]
    public void CreateNewGamePlusSaveReturnsNullWithoutAPlayerSnapshot()
    {
        Assert.Null(_service.CreateNewGamePlusSave(EntityManager.InvalidEntity));

        int dead = CreatePlayer();
        _entities.DestroyEntity(dead);

        Assert.Null(_service.CreateNewGamePlusSave(dead));
        Assert.False(_service.HasSave);
    }

    [Fact]
    public void ApplyRestoresCycleTelemetryAndCampaignFlag()
    {
        int player = CreatePlayer();
        SaveData data = new()
        {
            ClassId = "Vanguard",
            Level = 3,
            CurrentXP = 40,
            NextLevelXP = 200,
            MaxHealth = 160f,
            MaxStamina = 110f,
            StaminaRegenRate = 16f,
            LanternFuel = StatsComponent.MaxLanternFuel,
            NewGamePlusCycle = 2,
            HasCompletedCampaign = true,
            EnemiesSlain = 9,
            ParriesLanded = 4,
            PlayTimeSeconds = 123.5f,
        };

        Assert.True(_service.Apply(player, data));

        Assert.Equal(2, _service.NewGamePlusCycle);
        Assert.True(_service.HasCompletedCampaign);
        Assert.Equal(2, _telemetry.NewGamePlusCycle);
        Assert.Equal(9, _telemetry.EnemiesSlain);
        Assert.Equal(4, _telemetry.ParriesLanded);
        Assert.Equal(123.5f, _telemetry.PlayTimeSeconds, 3);

        SaveData captured = Assert.IsType<SaveData>(_service.Capture(player));
        Assert.Equal(2, captured.NewGamePlusCycle);
        Assert.True(captured.HasCompletedCampaign);
        Assert.Equal(9, captured.EnemiesSlain);
        Assert.Equal(4, captured.ParriesLanded);
        Assert.Equal(123.5f, captured.PlayTimeSeconds, 3);
    }

    [Fact]
    public void SaveLoadRoundTripRestoresEveryPersistedProgressionState()
    {
        int source = CreatePlayer();
        PopulateProgress(source);

        int wolf = _entities.CreateEntity();
        _entities.AddComponent(wolf, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 10f,
        });
        _events.Publish(new EntityDiedEvent(wolf, source));
        _service.NewGamePlusCycle = 2;

        Assert.True(_service.Save(source, "AshSwamp"));

        EntityManager entities = new();
        EventBus events = new();
        using QuestService quests = new(entities, events, _quests, _enemies);
        InventoryService inventory = new(entities, _items, UpgradeCatalog.Load());
        using BestiaryService bestiary = new(entities, events);
        using RunTelemetry telemetry = new(entities, events);
        WorldPropSystem worldProps = new(entities, events, bestiary);
        using SaveService save = new(
            entities,
            quests,
            inventory,
            _saveDirectory,
            worldProps: worldProps,
            bestiary: bestiary,
            telemetry: telemetry,
            events: events);

        SaveData loaded = Assert.IsType<SaveData>(save.Load());
        Assert.Equal("Vanguard", loaded.ClassId);
        Assert.Equal(4, loaded.Level);
        Assert.Equal(120, loaded.CurrentXP);
        Assert.Equal(340, loaded.NextLevelXP);
        Assert.Equal(18, loaded.Attributes.Strength);
        Assert.Equal(10, loaded.Attributes.Dexterity);
        Assert.Equal(18, loaded.Attributes.Vitality);
        Assert.Equal(14, loaded.Attributes.Endurance);
        Assert.Equal(2, loaded.UnlockedSkills["swordMastery"]);
        Assert.Equal(450, loaded.Gold);
        Assert.Equal("ExecutionersIronBrand", loaded.EquippedRelicId);
        Assert.Equal("AshSwamp", loaded.LastCampfireZoneId);
        Assert.Equal(2, loaded.NewGamePlusCycle);
        Assert.Contains("warden_trusted", loaded.WorldFlags);
        Assert.Contains("AshSwampGate", loaded.UnlockedShortcuts);
        Assert.Equal(8, loaded.BestiaryKnowledge["DireWolf"]);
        Assert.Equal("B", loaded.ResolvedBranches["Hunt"]);
        Assert.Equal(0.8f, loaded.CampUpgradeCostMultiplier, 3);
        ActiveQuestSaveData savedQuest = Assert.Single(loaded.ActiveQuests);
        Assert.Equal("Hunt", savedQuest.QuestId);
        Assert.Equal(1, savedQuest.ObjectiveProgress[0]);
        Assert.Contains("Gather", loaded.CompletedQuestIds);

        int target = CreatePlayer(entities);
        Assert.True(save.Apply(target, loaded));

        StatsComponent stats = entities.GetPool<StatsComponent>().Get(target);
        Assert.Equal(4, stats.Level);
        Assert.Equal(120, stats.CurrentXP);
        Assert.Equal(18, stats.Strength);
        Assert.Equal(10, stats.Dexterity);
        Assert.Equal(18, stats.Vitality);
        Assert.Equal(14, stats.Endurance);
        Assert.Equal(220f, stats.MaxHealth, 3);
        Assert.Equal(180f, stats.CurrentHealth, 3);
        Assert.Equal(120f, stats.MaxStamina, 3);
        Assert.Equal(90f, stats.CurrentStamina, 3);
        Assert.Equal(72f, stats.CurrentDread, 3);
        Assert.Equal(18f, stats.LanternFuel, 3);
        Assert.Equal(0.8f, stats.DreadAccumulationMultiplier, 3);
        Assert.Equal(1.2f, stats.LanternFuelEfficiencyMultiplier, 3);
        Assert.Equal(1.1f, stats.AllDamageMultiplier, 3);
        Assert.Equal(5f, stats.MinDreadFloor, 3);

        InventoryComponent restoredInventory = entities.GetPool<InventoryComponent>().Get(target);
        Assert.Equal(450, restoredInventory.Gold);
        Assert.Equal("ExecutionersIronBrand", restoredInventory.EquippedRelicId);
        Assert.Contains(restoredInventory.Items, slot => slot.ItemId == RustyBlade && slot.Quantity == 1 && slot.UpgradeLevel == 2);
        Assert.Contains(restoredInventory.Items, slot => slot.ItemId == HealingDraught && slot.Quantity == 2);

        EquipmentComponent equipment = entities.GetPool<EquipmentComponent>().Get(target);
        Assert.Equal(RustyBlade, equipment.MainHandItemId);
        Assert.Equal(2, equipment.MainHandUpgradeLevel);
        Assert.Equal(IronShield, equipment.OffHandItemId);
        Assert.Equal(RaggedCloak, equipment.ArmorItemId);

        SkillComponent skills = entities.GetPool<SkillComponent>().Get(target);
        Assert.Equal(2, skills.UnspentAttributePoints);
        Assert.Equal(1, skills.UnspentSkillPoints);
        Assert.Equal(2, skills.UnlockedSkills["swordMastery"]);

        Assert.Equal(QuestState.InProgress, quests.GetState("Hunt"));
        Assert.Equal(1, quests.FindActiveQuest("Hunt")!.GetObjectiveProgress(0));
        Assert.Equal(QuestState.Completed, quests.GetState("Gather"));
        Assert.Contains("warden_trusted", quests.WorldFlags);
        Assert.Equal("B", quests.ResolvedBranches["Hunt"]);
        Assert.Equal(0.8f, quests.CampUpgradeCostMultiplier, 3);
        Assert.Contains("AshSwampGate", worldProps.UnlockedShortcuts);
        Assert.Equal(8, bestiary.GetKnowledge("DireWolf"));
        Assert.Equal(2, telemetry.NewGamePlusCycle);
        Assert.Equal(3, telemetry.EnemiesSlain);
        Assert.Equal(1, telemetry.ParriesLanded);
        Assert.Equal(42.5f, telemetry.PlayTimeSeconds, 3);
        Assert.Equal(2, save.NewGamePlusCycle);
    }

    [Fact]
    public void CampaignVictoryEventMarksTheCampaignCompletedAndKeepsTheHighestCycle()
    {
        _events.Publish(new CampaignVictoryEvent(2, 12, 5, 90f));

        Assert.True(_service.HasCompletedCampaign);
        Assert.Equal(2, _service.NewGamePlusCycle);

        _events.Publish(new CampaignVictoryEvent(1, 1, 0, 10f));

        Assert.True(_service.HasCompletedCampaign);
        Assert.Equal(2, _service.NewGamePlusCycle);
    }

    [Fact]
    public void LoadingASaveWithTheCampaignFlagPermanentlyUnlocksPilgrimage()
    {
        _service.Save(new SaveData
        {
            ClassId = "Vanguard",
            HasCompletedCampaign = true,
        });

        SaveData loaded = Assert.IsType<SaveData>(_service.Load());
        Assert.True(_service.HasCompletedCampaign);
        Assert.True(loaded.HasCompletedCampaign);
        Assert.True(_service.HasCompletedCampaign);
    }

    private void PopulateProgress(int player)
    {
        Assert.True(_inventoryService.EquipItem(player, RustyBlade));
        Assert.True(_inventoryService.EquipItem(player, IronShield));
        Assert.True(_inventoryService.EquipItem(player, RaggedCloak));

        Assert.True(_questService.AcceptQuest("Hunt"));
        _questService.RestoreCompletedQuest("Gather");
        _questService.SetWorldFlag("warden_trusted");
        _questService.RestoreResolvedBranches(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Hunt"] = "B",
        });
        _questService.RestoreCampUpgradeCostMultiplier(0.8f);
        _worldProps.RestoreUnlockedShortcuts(_shortcutIds);

        int dummy = _entities.CreateEntity();
        _entities.AddComponent(dummy, new StatsComponent("Dummy", DefensiveStyle.ParryBlock));
        _events.Publish(new HitDefendedEvent(player, dummy, DefenseOutcome.Parried));
        _events.Publish(new EntityDiedEvent(dummy, player));
        _telemetry.Update(42.5f);

        int dummyTwo = _entities.CreateEntity();
        _entities.AddComponent(dummyTwo, new StatsComponent("Dummy", DefensiveStyle.ParryBlock));
        _events.Publish(new EntityDiedEvent(dummyTwo, player));

        _bestiary.RestoreKnowledge(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["DireWolf"] = 7,
        });

        Assert.Equal(2, _telemetry.EnemiesSlain);
        Assert.Equal(1, _telemetry.ParriesLanded);
        Assert.Equal(42.5f, _telemetry.PlayTimeSeconds, 3);
    }

    private int CreatePlayer()
    {
        return CreatePlayer(_entities);
    }

    private static int CreatePlayer(EntityManager entities)
    {
        int player = entities.CreateEntity();

        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            Level = 4,
            CurrentXP = 120,
            NextLevelXP = 340,
            Strength = 18,
            Dexterity = 10,
            Vitality = 18,
            Endurance = 14,
            MaxHealth = 220f,
            CurrentHealth = 180f,
            MaxStamina = 120f,
            CurrentStamina = 90f,
            StaminaRegenRate = 16f,
            CurrentDread = 72f,
            LanternFuel = 18f,
            DreadAccumulationMultiplier = 0.8f,
            LanternFuelEfficiencyMultiplier = 1.2f,
            AllDamageMultiplier = 1.1f,
            MinDreadFloor = 5f,
        });
        entities.AddComponent(player, new InventoryComponent
        {
            Gold = 450,
            EquippedRelicId = "ExecutionersIronBrand",
        });
        entities.AddComponent(player, new EquipmentComponent());
        entities.AddComponent(player, new SkillComponent(2, 1));

        InventoryComponent inventory = entities.GetPool<InventoryComponent>().Get(player);
        inventory.Items.Add(new InventorySlot(RustyBlade, 1, 2));
        inventory.Items.Add(new InventorySlot(IronShield, 1));
        inventory.Items.Add(new InventorySlot(RaggedCloak, 1));
        inventory.Items.Add(new InventorySlot(Lantern, 1));
        inventory.Items.Add(new InventorySlot(HealingDraught, 2));

        SkillComponent skills = entities.GetPool<SkillComponent>().Get(player);
        skills.UnlockedSkills["swordMastery"] = 2;

        return player;
    }
}
