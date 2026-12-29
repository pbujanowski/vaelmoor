using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class SaveServiceTests : IDisposable
{
    private const string RustyBlade = "RustyBlade";
    private const string Lantern = "Lantern";
    private const string RaggedCloak = "RaggedCloak";
    private const string HealingDraught = "HealingDraught";

    private static readonly int[] _onePointProgress = { 1 };

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly Dictionary<string, EnemyDefinition> _enemies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, QuestDefinition> _quests = new(StringComparer.OrdinalIgnoreCase);
    private readonly QuestService _questService;
    private readonly InventoryService _inventoryService;
    private readonly SaveService _service;
    private readonly string _saveDirectory;

    public SaveServiceTests()
    {
        _saveDirectory = Path.Combine(Path.GetTempPath(), "vaelmoor-save-tests-" + Guid.NewGuid().ToString("N"));

        _enemies["DireWolf"] = new EnemyDefinition
        {
            Id = "DireWolf",
            Archetype = EnemyArchetype.Beast,
        };

        _quests["Hunt"] = Quest("Hunt", "Beast", 2);
        _quests["Gather"] = Quest("Gather", "GraveMoss", 3);

        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase)
        {
            [RustyBlade] = new ItemDefinition
            {
                Id = RustyBlade,
                NameKey = "item.rustyBlade.name",
                DescriptionKey = "item.rustyBlade.description",
                Type = ItemType.Weapon,
                WeaponType = WeaponType.Sword,
                Damage = 10f,
            },
            [Lantern] = new ItemDefinition
            {
                Id = Lantern,
                NameKey = "item.lantern.name",
                DescriptionKey = "item.lantern.description",
                Type = ItemType.OffHand,
                WeaponType = WeaponType.Lantern,
            },
            [RaggedCloak] = new ItemDefinition
            {
                Id = RaggedCloak,
                NameKey = "item.raggedCloak.name",
                DescriptionKey = "item.raggedCloak.description",
                Type = ItemType.Armor,
                Defense = 2f,
            },
            [HealingDraught] = new ItemDefinition
            {
                Id = HealingDraught,
                NameKey = "item.healingDraught.name",
                DescriptionKey = "item.healingDraught.description",
                Type = ItemType.Consumable,
                RestoreHealth = 40f,
            },
        };

        _questService = new QuestService(_entities, _events, _quests, _enemies);
        _inventoryService = new InventoryService(_entities, items);
        _service = new SaveService(_entities, _questService, _inventoryService, _saveDirectory);
    }

    public void Dispose()
    {
        _questService.Dispose();

        if (Directory.Exists(_saveDirectory))
        {
            Directory.Delete(_saveDirectory, recursive: true);
        }
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new SaveService(null!, _questService, _inventoryService, _saveDirectory));
        Assert.Throws<ArgumentNullException>(() => new SaveService(_entities, null!, _inventoryService, _saveDirectory));
        Assert.Throws<ArgumentNullException>(() => new SaveService(_entities, _questService, null!, _saveDirectory));
    }

    [Fact]
    public void DefaultDirectoryLivesUnderLocalApplicationData()
    {
        string directory = SaveService.GetDefaultSaveDirectory();

        Assert.EndsWith(SaveService.SavesFolderName, directory);
        Assert.StartsWith(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            directory);
    }

    [Fact]
    public void SaveFilePathUsesTheSingleSlotName()
    {
        Assert.Equal(Path.Combine(_saveDirectory, SaveService.SaveFileName), _service.SaveFilePath);
        Assert.Equal("save_slot_1.json", SaveService.SaveFileName);
    }

    [Fact]
    public void SaveWritesTheFileSoHasSaveIsTrue()
    {
        int player = CreatePlayer();

        Assert.False(_service.HasSave);
        Assert.True(_service.Save(player, "CursedWoods"));
        Assert.True(_service.HasSave);
        Assert.True(File.Exists(Path.Combine(_saveDirectory, "save_" + _service.ActiveSlotId + ".json")));
    }

    [Fact]
    public void SaveCreatesAMissingDirectory()
    {
        int player = CreatePlayer();
        string nested = Path.Combine(_saveDirectory, "nested", "save");
        SaveService service = new(_entities, _questService, _inventoryService, nested);

        Assert.True(service.Save(player));
        Assert.True(Directory.EnumerateFiles(nested, "save_*.json").Any());
    }

    [Fact]
    public void SaveAndLoadRoundTripThePlayerState()
    {
        int player = CreatePlayer();

        ref StatsComponent savedStats = ref _entities.GetPool<StatsComponent>().Get(player);
        savedStats.CurrentXP = 42;
        ref SkillComponent savedSkills = ref _entities.GetPool<SkillComponent>().Get(player);
        savedSkills.UnspentSkillPoints = 3;

        Assert.True(_service.Save(player, "CursedWoods"));

        SaveData data = Assert.IsType<SaveData>(_service.Load());
        Assert.Equal(SaveData.CurrentVersion, data.Version);
        Assert.Equal("Vanguard", data.ClassId);
        Assert.Equal(1, data.Level);
        Assert.Equal(42, data.CurrentXP);
        Assert.Equal(3, data.UnspentSkillPoints);
        Assert.Equal("CursedWoods", data.LastCampfireZoneId);
    }

    [Fact]
    public void VersionOneSaveLoadsWithDefaultSliceCounters()
    {
        Directory.CreateDirectory(_saveDirectory);
        File.WriteAllText(_service.SaveFilePath, "{ \"version\": 1, \"classId\": \"Vanguard\", \"level\": 3 }");

        SaveData? data = _service.Load();

        Assert.NotNull(data);
        Assert.Equal(1, data!.Version);
        Assert.Equal(3, data.Level);
        Assert.Equal(0f, data.DamageDealt);
        Assert.Equal(0, data.Deaths);
        Assert.Equal(0, data.BossAttempts);
        Assert.Equal(0, data.QuestsAccepted);
        Assert.Equal(0, data.GoldEarned);
        Assert.Empty(data.ZoneTimeSeconds);
        Assert.Equal(2, SaveData.CurrentVersion);
    }

    [Fact]
    public void SliceCountersRoundTripThroughCaptureAndApply()
    {
        int player = CreatePlayer();
        RunTelemetry telemetry = new(_entities, _events);
        SaveService service = new(_entities, _questService, _inventoryService, _saveDirectory, telemetry: telemetry);
        int enemy = CreateEnemy();

        _events.Publish(new DamageDealtEvent(player, enemy, 44f, false, Microsoft.Xna.Framework.Vector2.Zero));
        _events.Publish(new DamageDealtEvent(enemy, player, 11f, false, Microsoft.Xna.Framework.Vector2.Zero));
        _events.Publish(new ConsumableUsedEvent(player, HealingDraught, 20f));
        _events.Publish(new QuestAcceptedEvent(player, "Hunt"));
        _events.Publish(new ZoneChangedEvent("CursedWoods", "ambient_woods"));
        telemetry.Update(12f);

        Assert.True(service.Save(player, "CursedWoods"));
        SaveData data = Assert.IsType<SaveData>(service.Load());
        Assert.Equal(44f, data.DamageDealt, 3);
        Assert.Equal(11f, data.DamageTaken, 3);
        Assert.Equal(20f, data.HealingDone, 3);
        Assert.Equal(1, data.ItemUses);
        Assert.Equal(1, data.QuestsAccepted);
        Assert.Equal(12f, data.ZoneTimeSeconds["CursedWoods"], 3);

        telemetry.ResetRun();
        Assert.True(service.Apply(player, data));

        Assert.Equal(44f, telemetry.DamageDealt, 3);
        Assert.Equal(11f, telemetry.DamageTaken, 3);
        Assert.Equal(1, telemetry.ItemUses);
        Assert.Equal(1, telemetry.QuestsAccepted);
        Assert.Equal(12f, telemetry.GetZoneTime("CursedWoods"), 3);
        telemetry.Dispose();
    }

    [Fact]
    public void PersonalRecordsUpdateOnlyOnImprovementAndRoundTrip()
    {
        int player = CreatePlayer();
        _service.ActiveSlotId = "records-slot";

        Assert.True(_service.RecordRunOutcome(player, "Vanguard", 120f, 10, 1, out PersonalRecordUpdate first));
        Assert.True(first.AnyImproved);
        Assert.True(first.NewBestTime);
        Assert.True(first.NewMostKills);
        Assert.True(first.NewHighestCycle);

        // Slower, fewer kills and a lower cycle must not replace any record.
        Assert.False(_service.RecordRunOutcome(player, "Vanguard", 150f, 5, 0, out PersonalRecordUpdate worse));
        Assert.False(worse.AnyImproved);
        PersonalRecordSaveData afterWorse = Assert.IsType<PersonalRecordSaveData>(PersonalRecordRules.Find(_service.PersonalRecords, "Vanguard"));
        Assert.Equal(120f, afterWorse.BestTimeSeconds, 3);
        Assert.Equal(10, afterWorse.MostKills);
        Assert.Equal(1, afterWorse.HighestNewGamePlusCycle);

        Assert.True(_service.RecordRunOutcome(player, "Vanguard", 90f, 14, 2, out PersonalRecordUpdate second));
        Assert.True(second.NewBestTime);
        Assert.True(second.NewMostKills);
        Assert.True(second.NewHighestCycle);

        // A partial improvement updates only the improved field.
        Assert.True(_service.RecordRunOutcome(player, "Vanguard", 80f, 14, 1, out PersonalRecordUpdate partial));
        Assert.True(partial.NewBestTime);
        Assert.False(partial.NewMostKills);
        Assert.False(partial.NewHighestCycle);
        Assert.True(partial.AnyImproved);

        // Records are stored per class inside the same slot.
        Assert.True(_service.RecordRunOutcome(player, "Stalker", 200f, 7, 0, out _));

        SaveData data = Assert.IsType<SaveData>(_service.LoadSlot("records-slot"));
        PersonalRecordSaveData vanguard = Assert.IsType<PersonalRecordSaveData>(PersonalRecordRules.Find(data.ClassRecords, "Vanguard"));
        Assert.Equal(80f, vanguard.BestTimeSeconds, 3);
        Assert.Equal(14, vanguard.MostKills);
        Assert.Equal(2, vanguard.HighestNewGamePlusCycle);
        PersonalRecordSaveData stalker = Assert.IsType<PersonalRecordSaveData>(PersonalRecordRules.Find(data.ClassRecords, "Stalker"));
        Assert.Equal(200f, stalker.BestTimeSeconds, 3);
        Assert.Equal(7, stalker.MostKills);
        Assert.Equal(0, stalker.HighestNewGamePlusCycle);
    }

    [Fact]
    public void PersonalRecordsAreMigrationSafeAndRoundTripThroughApplyAndCapture()
    {
        Directory.CreateDirectory(_saveDirectory);
        File.WriteAllText(_service.SaveFilePath, "{ \"version\": 1, \"classId\": \"Vanguard\", \"level\": 3 }");

        SaveData legacy = Assert.IsType<SaveData>(_service.Load());
        Assert.NotNull(legacy.ClassRecords);
        Assert.Empty(legacy.ClassRecords);

        int player = CreatePlayer();
        Assert.True(_service.Apply(player, legacy));
        Assert.Empty(_service.PersonalRecords);
        string slotId = _service.ActiveSlotId;
        Assert.False(string.IsNullOrWhiteSpace(slotId));
        Assert.True(_service.RecordRunOutcome(player, "Vanguard", 60f, 8, 1, out _));

        SaveData captured = Assert.IsType<SaveData>(_service.Capture(player));
        PersonalRecordSaveData capturedRecord = Assert.IsType<PersonalRecordSaveData>(PersonalRecordRules.Find(captured.ClassRecords, "Vanguard"));
        Assert.Equal(60f, capturedRecord.BestTimeSeconds, 3);
        Assert.Equal(8, capturedRecord.MostKills);
        Assert.Equal(1, capturedRecord.HighestNewGamePlusCycle);

        SaveData reloaded = Assert.IsType<SaveData>(_service.LoadSlot(slotId));
        Assert.True(_service.Apply(player, reloaded));
        PersonalRecordSaveData applied = Assert.IsType<PersonalRecordSaveData>(PersonalRecordRules.Find(_service.PersonalRecords, "Vanguard"));
        Assert.Equal(60f, applied.BestTimeSeconds, 3);
        Assert.Equal(8, applied.MostKills);
        Assert.Equal(1, applied.HighestNewGamePlusCycle);
    }

    [Fact]
    public void LoadReturnsNullWithoutASaveFile()
    {
        Assert.Null(_service.Load());
        Assert.False(_service.TryLoad(CreatePlayer()));
    }

    [Fact]
    public void LoadReturnsNullForInvalidJsonWithoutThrowing()
    {
        Directory.CreateDirectory(_saveDirectory);
        File.WriteAllText(_service.SaveFilePath, "{ not json");

        Assert.Null(_service.Load());
    }

    [Fact]
    public void LoadRefusesANewerSaveVersion()
    {
        Directory.CreateDirectory(_saveDirectory);
        File.WriteAllText(_service.SaveFilePath, "{ \"version\": 999 }");

        Assert.Null(_service.Load());
    }

    [Fact]
    public void CaptureReturnsTheInventoryEquipmentAndSkills()
    {
        int player = CreatePlayer();
        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        inventory.Items.Add(new InventorySlot(HealingDraught, 2));
        InventorySlot empty = new(string.Empty, 5);
        inventory.Items.Add(empty);

        ref EquipmentComponent equipment = ref _entities.GetPool<EquipmentComponent>().Get(player);
        equipment.MainHandItemId = RustyBlade;

        _entities.GetPool<SkillComponent>().Get(player).UnlockedSkills["swordMastery"] = 2;

        SaveData data = Assert.IsType<SaveData>(_service.Capture(player));

        InventoryItemSaveData slot = Assert.Single(data.InventoryItems);
        Assert.Equal(HealingDraught, slot.ItemId);
        Assert.Equal(2, slot.Quantity);
        Assert.Equal(RustyBlade, data.EquippedItems.MainHandItemId);
        Assert.Equal(2, data.UnlockedSkills["swordMastery"]);
    }

    [Fact]
    public void CaptureReturnsNullForADestroyedEntity()
    {
        int player = CreatePlayer();
        _entities.DestroyEntity(player);

        Assert.Null(_service.Capture(player));
        Assert.False(_service.Save(player));
    }

    [Fact]
    public void ApplyCopiesStatsInventoryEquipmentAndSkillsOntoAnotherPlayer()
    {
        int source = CreatePlayer();
        ref StatsComponent sourceStats = ref _entities.GetPool<StatsComponent>().Get(source);
        sourceStats.Level = 4;
        sourceStats.CurrentXP = 120;
        sourceStats.NextLevelXP = 340;
        sourceStats.Strength = 9;
        sourceStats.Dexterity = 7;
        sourceStats.Vitality = 6;
        sourceStats.Endurance = 5;
        sourceStats.CurrentHealth = 70f;
        sourceStats.MaxHealth = 140f;
        sourceStats.CurrentStamina = 30f;
        sourceStats.MaxStamina = 110f;
        sourceStats.CurrentDread = 25f;
        sourceStats.LanternFuel = 37.5f;

        InventoryComponent sourceInventory = _entities.GetPool<InventoryComponent>().Get(source);
        sourceInventory.Items.Add(new InventorySlot(RustyBlade, 1));
        sourceInventory.Items.Add(new InventorySlot(Lantern, 1));
        sourceInventory.Items.Add(new InventorySlot(RaggedCloak, 1));
        ref EquipmentComponent sourceEquipment = ref _entities.GetPool<EquipmentComponent>().Get(source);
        sourceEquipment.MainHandItemId = RustyBlade;

        ref SkillComponent sourceSkills = ref _entities.GetPool<SkillComponent>().Get(source);
        sourceSkills.UnspentAttributePoints = 2;
        sourceSkills.UnspentSkillPoints = 1;
        sourceSkills.UnlockedSkills["swordMastery"] = 2;
        sourceSkills.UnlockedSkills["unused"] = 0;

        SaveData data = Assert.IsType<SaveData>(_service.Capture(source, "CursedWoods"));

        int target = CreatePlayer();
        Assert.True(_service.Apply(target, data));

        StatsComponent stats = _entities.GetPool<StatsComponent>().Get(target);
        Assert.Equal(4, stats.Level);
        Assert.Equal(120, stats.CurrentXP);
        Assert.Equal(340, stats.NextLevelXP);
        Assert.Equal(9, stats.Strength);
        Assert.Equal(7, stats.Dexterity);
        Assert.Equal(6, stats.Vitality);
        Assert.Equal(5, stats.Endurance);
        Assert.Equal(70f, stats.CurrentHealth);
        Assert.Equal(140f, stats.MaxHealth);
        Assert.Equal(30f, stats.CurrentStamina);
        Assert.Equal(110f, stats.MaxStamina);
        Assert.Equal(25f, stats.CurrentDread);
        Assert.Equal(37.5f, stats.LanternFuel);

        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(target);
        Assert.Equal(3, inventory.Items.Count);
        Assert.Contains(inventory.Items, slot => slot.ItemId == Lantern && slot.Quantity == 1);

        EquipmentComponent equipment = _entities.GetPool<EquipmentComponent>().Get(target);
        Assert.Equal(RustyBlade, equipment.MainHandItemId);

        SkillComponent skills = _entities.GetPool<SkillComponent>().Get(target);
        Assert.Equal(2, skills.UnspentAttributePoints);
        Assert.Equal(1, skills.UnspentSkillPoints);
        Assert.Equal(2, skills.UnlockedSkills["swordMastery"]);
        Assert.False(skills.UnlockedSkills.ContainsKey("unused"));
    }

    [Fact]
    public void ApplyClampsVitalsAndDreadIntoValidRanges()
    {
        int player = CreatePlayer();
        SaveData data = new()
        {
            ClassId = "Vanguard",
            Level = 0,
            CurrentXP = -50,
            CurrentHealth = 999f,
            MaxHealth = 100f,
            CurrentStamina = -20f,
            MaxStamina = 80f,
            CurrentDread = 500f,
            Attributes = new AttributeSaveData { Strength = -3 },
        };

        Assert.True(_service.Apply(player, data));

        StatsComponent stats = _entities.GetPool<StatsComponent>().Get(player);
        Assert.Equal(1, stats.Level);
        Assert.Equal(0, stats.CurrentXP);
        Assert.Equal(100f, stats.CurrentHealth);
        Assert.Equal(0f, stats.CurrentStamina);
        Assert.Equal(StatsComponent.MaxDread, stats.CurrentDread);
        Assert.Equal(0, stats.Strength);
    }

    [Fact]
    public void SaveAndLoadRoundTripLanternFuel()
    {
        int player = CreatePlayer();
        _entities.GetPool<StatsComponent>().Get(player).LanternFuel = 42f;

        Assert.True(_service.Save(player));

        SaveData data = Assert.IsType<SaveData>(_service.Load());
        Assert.Equal(42f, data.LanternFuel);
    }

    [Fact]
    public void ApplyClampsLanternFuelIntoTheFlaskRange()
    {
        int player = CreatePlayer();

        SaveData overfull = new() { LanternFuel = 500f };
        Assert.True(_service.Apply(player, overfull));
        Assert.Equal(StatsComponent.MaxLanternFuel, _entities.GetPool<StatsComponent>().Get(player).LanternFuel);

        SaveData negative = new() { LanternFuel = -20f };
        Assert.True(_service.Apply(player, negative));
        Assert.Equal(0f, _entities.GetPool<StatsComponent>().Get(player).LanternFuel);
    }

    [Fact]
    public void ApplyDefaultsALegacySaveWithoutLanternFuelToAFullFlask()
    {
        Directory.CreateDirectory(_saveDirectory);
        File.WriteAllText(_service.SaveFilePath, "{ \"version\": 1 }");

        SaveData data = Assert.IsType<SaveData>(_service.Load());
        Assert.Equal(StatsComponent.MaxLanternFuel, data.LanternFuel);

        int player = CreatePlayer();
        _entities.GetPool<StatsComponent>().Get(player).LanternFuel = 10f;
        Assert.True(_service.Apply(player, data));
        Assert.Equal(StatsComponent.MaxLanternFuel, _entities.GetPool<StatsComponent>().Get(player).LanternFuel);
    }

    [Fact]
    public void ApplyKeepsClassPoolsWhenTheSaveHasNoUsableMaximum()
    {
        int player = CreatePlayer();
        StatsComponent before = _entities.GetPool<StatsComponent>().Get(player);
        SaveData data = new()
        {
            MaxHealth = 0f,
            MaxStamina = float.NaN,
        };

        Assert.True(_service.Apply(player, data));

        StatsComponent stats = _entities.GetPool<StatsComponent>().Get(player);
        Assert.Equal(before.MaxHealth, stats.MaxHealth);
        Assert.Equal(before.MaxStamina, stats.MaxStamina);
    }

    [Fact]
    public void ApplyRestoresActiveAndCompletedQuests()
    {
        Assert.True(_questService.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(CreateEnemy(), CreatePlayer()));
        Assert.True(_questService.AcceptQuest("Gather"));

        int source = CreatePlayer();
        SaveData data = Assert.IsType<SaveData>(_service.Capture(source));
        Assert.Equal(2, data.ActiveQuests.Count);

        QuestService restored = new(_entities, _events, _quests, _enemies);
        SaveService service = new(_entities, restored, _inventoryService, _saveDirectory);
        int target = CreatePlayer();

        Assert.True(service.Apply(target, data));

        Assert.Equal(QuestState.InProgress, restored.GetState("Hunt"));
        Assert.Equal(QuestState.InProgress, restored.GetState("Gather"));
        Assert.Equal(1, restored.FindActiveQuest("Hunt")!.GetObjectiveProgress(0));

        restored.Dispose();
    }

    [Fact]
    public void ApplyRestoresCompletedQuestsSoTheyCannotBeAcceptedAgain()
    {
        Assert.True(_questService.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(CreateEnemy(), CreatePlayer()));
        _events.Publish(new EntityDiedEvent(CreateEnemy(), CreatePlayer()));
        Assert.True(_questService.TryTurnIn("Hunt", out _));

        SaveData data = Assert.IsType<SaveData>(_service.Capture(CreatePlayer()));

        QuestService restored = new(_entities, _events, _quests, _enemies);
        SaveService service = new(_entities, restored, _inventoryService, _saveDirectory);

        Assert.True(service.Apply(CreatePlayer(), data));

        Assert.Equal(QuestState.Completed, restored.GetState("Hunt"));
        Assert.False(restored.AcceptQuest("Hunt"));

        restored.Dispose();
    }

    [Fact]
    public void ApplyRejectsUnknownOrDeadEntities()
    {
        SaveData data = new();

        Assert.False(_service.Apply(EntityManager.InvalidEntity, data));
        Assert.False(_service.Apply(999, data));

        int player = CreatePlayer();
        _entities.DestroyEntity(player);

        Assert.False(_service.Apply(player, data));
    }

    [Fact]
    public void ApplySkipsUnknownSavedSkillAndQuestIds()
    {
        int player = CreatePlayer();
        SaveData data = new()
        {
            ActiveQuests = new List<ActiveQuestSaveData>
            {
                new() { QuestId = "Missing", ObjectiveProgress = _onePointProgress },
                new() { QuestId = string.Empty },
            },
            CompletedQuestIds = new List<string> { "Missing", string.Empty },
        };

        Assert.True(_service.Apply(player, data));

        Assert.Empty(_questService.ActiveQuests);
        Assert.Empty(_questService.CompletedQuestIds);
    }

    [Fact]
    public void TryLoadAppliesTheStoredSlot()
    {
        int source = CreatePlayer();
        ref StatsComponent sourceStats = ref _entities.GetPool<StatsComponent>().Get(source);
        sourceStats.CurrentXP = 77;
        Assert.True(_service.Save(source));

        int target = CreatePlayer();
        Assert.True(_service.TryLoad(target));

        Assert.Equal(77, _entities.GetPool<StatsComponent>().Get(target).CurrentXP);
    }

    [Fact]
    public void SavingTwiceOverwritesTheSlot()
    {
        int player = CreatePlayer();
        Assert.True(_service.Save(player));
        ref StatsComponent savedStats = ref _entities.GetPool<StatsComponent>().Get(player);
        savedStats.CurrentXP = 10;
        Assert.True(_service.Save(player));

        SaveData data = Assert.IsType<SaveData>(_service.Load());
        Assert.Equal(10, data.CurrentXP);
    }

    [Fact]
    public void CaptureWritesAndApplyRestoresOnboardingStep()
    {
        int player = CreatePlayer();
        _service.OnboardingStep = 3;

        SaveData data = Assert.IsType<SaveData>(_service.Capture(player));
        Assert.Equal(3, data.OnboardingStep);

        Assert.True(_service.Save(data));
        _service.OnboardingStep = 0;
        Assert.True(_service.TryLoad(player));
        Assert.Equal(3, _service.OnboardingStep);
    }

    [Fact]
    public void ApplyClampsOnboardingStepAndResetClearsIt()
    {
        int player = CreatePlayer();

        Assert.True(_service.Apply(player, new SaveData { OnboardingStep = 99 }));
        Assert.Equal(Vaelmoor.UI.OnboardingDirector.CompletedStepIndex, _service.OnboardingStep);

        _service.ResetOnboarding();
        Assert.Equal(0, _service.OnboardingStep);
    }

    [Fact]
    public void NewGamePlusClearsOnboardingStep()
    {
        SaveData current = new() { ClassId = "Vanguard", MaxHealth = 100f, MaxStamina = 80f, OnboardingStep = 5 };

        SaveData next = Assert.IsType<SaveData>(_service.CreateNewGamePlusSave(current));

        Assert.Equal(0, next.OnboardingStep);
        Assert.Equal(1, next.NewGamePlusCycle);
    }

    private int CreatePlayer()
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new TransformComponent(Microsoft.Xna.Framework.Vector2.Zero));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            Level = 1,
            NextLevelXP = 100,
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 80f,
            MaxStamina = 80f,
            StaminaRegenRate = 16f,
        });
        _entities.AddComponent(player, new InventoryComponent());
        _entities.AddComponent(player, new EquipmentComponent());
        _entities.AddComponent(player, new SkillComponent());

        return player;
    }

    private int CreateEnemy()
    {
        int enemy = _entities.CreateEntity();

        _entities.AddComponent(enemy, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 10f,
        });

        return enemy;
    }

    private static QuestDefinition Quest(string id, string targetId, int requiredCount)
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
                    Type = id == "Gather" ? QuestObjectiveType.CollectItem : QuestObjectiveType.KillArchetype,
                    TargetId = targetId,
                    RequiredCount = requiredCount,
                },
            },
            Rewards = new QuestRewardDefinition(),
        };
    }
}
