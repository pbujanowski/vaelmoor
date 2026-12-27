using System.Runtime.CompilerServices;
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

namespace Vaelmoor.Tests.Services;

public sealed class VowsTests : IDisposable
{
    private static readonly string[] _allVowIds = { "UnlitPilgrim", "Dreadbound", "Bloodprice", "AshenOath" };
    private static readonly string[] _unlitOnly = { "UnlitPilgrim" };
    private static readonly string[] _dreadboundOnly = { "Dreadbound" };
    private static readonly string[] _bloodpriceOnly = { "Bloodprice" };
    private static readonly string[] _ashenOnly = { "AshenOath" };
    private static readonly string[] _unlitAndDreadbound = { "UnlitPilgrim", "Dreadbound" };
    private static readonly string[] _unlitAndAshen = { "UnlitPilgrim", "AshenOath" };
    private static readonly string[] _tierTwo = { "UnlitPilgrim", "Dreadbound" };
    private static readonly string[] _tierThree = { "UnlitPilgrim", "Dreadbound", "Bloodprice" };
    private static readonly string[] _unknownWithUnlitAndAshen = { "UnlitPilgrim", "AshenOath", "UnknownVow" };

    private readonly string _directory;

    public VowsTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-vows-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void ShippedVowsContainExactlyTheFourAuthoredEntries()
    {
        IReadOnlyDictionary<string, VowDefinition> vows = VowLoader.LoadVows();

        Assert.Equal(4, vows.Count);
        Assert.Equal(_allVowIds.OrderBy(id => id, StringComparer.OrdinalIgnoreCase), vows.Keys.OrderBy(id => id, StringComparer.OrdinalIgnoreCase));

        Assert.Equal(4, VowCatalog.Default.Count);

        for (int i = 0; i < _allVowIds.Length; i++)
        {
            VowDefinition vow = vows[_allVowIds[i]];

            Assert.Equal(i + 1, vow.AscensionTier);
            Assert.False(string.IsNullOrWhiteSpace(vow.NameKey));
            Assert.False(string.IsNullOrWhiteSpace(vow.DescKey));
            Assert.False(string.IsNullOrWhiteSpace(vow.FlavorKey));
        }
    }

    [Fact]
    public void ShippedVowsCarryExactAuthoredNumbers()
    {
        IReadOnlyDictionary<string, VowDefinition> vows = VowLoader.LoadVows();

        VowDefinition unlit = vows["UnlitPilgrim"];
        Assert.True(unlit.LanternStartsDry);
        Assert.Equal(0.65f, unlit.LanternFuelEfficiencyMultiplier, 3);
        Assert.Equal(1.5f, unlit.PlayerGoldMultiplier, 3);
        Assert.Equal(0.1f, unlit.RelicDropChanceBonus, 3);

        VowDefinition dreadbound = vows["Dreadbound"];
        Assert.Equal(50f, dreadbound.MinDreadFloor, 3);
        Assert.Equal(0.2f, dreadbound.RelicDropChanceBonus, 3);

        VowDefinition bloodprice = vows["Bloodprice"];
        Assert.Equal(1.25f, bloodprice.EnemyDamageMultiplier, 3);
        Assert.Equal(1.5f, bloodprice.EnemyXpMultiplier, 3);

        VowDefinition ashenOath = vows["AshenOath"];
        Assert.Equal(25, ashenOath.CampfireRestGoldCost);
        Assert.Equal(2f, ashenOath.BossGoldMultiplier, 3);
    }

    [Fact]
    public void ModifierMathPerVowMatchesTheSpecification()
    {
        IReadOnlyDictionary<string, VowDefinition> vows = VowLoader.LoadVows();

        VowEffects unlit = VowCatalog.Evaluate(vows, _unlitOnly);
        Assert.True(unlit.LanternStartsDry);
        Assert.Equal(0.65f, unlit.LanternFuelEfficiencyMultiplier, 3);
        Assert.Equal(1.5f, unlit.PlayerGoldMultiplier, 3);
        Assert.Equal(0.1f, unlit.RelicDropChanceBonus, 3);
        Assert.Equal(1f, unlit.EnemyDamageMultiplier, 3);
        Assert.Equal(1f, unlit.EnemyXpMultiplier, 3);
        Assert.Equal(0, unlit.CampfireRestGoldCost);
        Assert.Equal(1f, unlit.BossGoldMultiplier, 3);

        VowEffects dreadbound = VowCatalog.Evaluate(vows, _dreadboundOnly);
        Assert.Equal(50f, dreadbound.MinDreadFloor, 3);
        Assert.Equal(0.2f, dreadbound.RelicDropChanceBonus, 3);
        Assert.False(dreadbound.LanternStartsDry);

        VowEffects bloodprice = VowCatalog.Evaluate(vows, _bloodpriceOnly);
        Assert.Equal(1.25f, bloodprice.EnemyDamageMultiplier, 3);
        Assert.Equal(1.5f, bloodprice.EnemyXpMultiplier, 3);

        VowEffects ashenOath = VowCatalog.Evaluate(vows, _ashenOnly);
        Assert.Equal(25, ashenOath.CampfireRestGoldCost);
        Assert.Equal(2f, ashenOath.BossGoldMultiplier, 3);

        VowEffects combined = VowCatalog.Evaluate(vows, _allVowIds);
        Assert.True(combined.LanternStartsDry);
        Assert.Equal(0.65f, combined.LanternFuelEfficiencyMultiplier, 3);
        Assert.Equal(1.5f, combined.PlayerGoldMultiplier, 3);
        Assert.Equal(0.3f, combined.RelicDropChanceBonus, 3);
        Assert.Equal(50f, combined.MinDreadFloor, 3);
        Assert.Equal(1.25f, combined.EnemyDamageMultiplier, 3);
        Assert.Equal(1.5f, combined.EnemyXpMultiplier, 3);
        Assert.Equal(25, combined.CampfireRestGoldCost);
        Assert.Equal(2f, combined.BossGoldMultiplier, 3);
    }

    [Fact]
    public void DreadboundSetsTheDreadFloorAndUnlitPilgrimBurnsFuelFasterOnPlayerStats()
    {
        VowEffects effects = VowCatalog.Evaluate(VowCatalog.Default, _unlitAndDreadbound);
        StatsComponent stats = new("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentDread = 10f,
            LanternFuel = StatsComponent.MaxLanternFuel,
        };

        if (effects.MinDreadFloor > 0f)
        {
            stats.MinDreadFloor = MathF.Max(stats.MinDreadFloor, effects.MinDreadFloor);
            stats.CurrentDread = MathF.Max(stats.CurrentDread, stats.MinDreadFloor);
        }

        stats.LanternFuelEfficiencyMultiplier = MathF.Max(stats.LanternFuelEfficiencyMultiplier, 0.001f)
            * effects.LanternFuelEfficiencyMultiplier;

        if (effects.LanternStartsDry)
        {
            stats.LanternFuel = 0f;
        }

        Assert.Equal(50f, stats.MinDreadFloor, 3);
        Assert.Equal(50f, stats.CurrentDread, 3);
        Assert.Equal(0.65f, stats.LanternFuelEfficiencyMultiplier, 3);
        Assert.True(stats.LanternFuelEfficiencyMultiplier < 1f);
        Assert.Equal(0f, stats.LanternFuel, 3);
    }

    [Fact]
    public void BloodpriceScalesEnemyDamageAndExperienceThroughSpawnHooks()
    {
        VowEffects bloodprice = VowCatalog.Evaluate(VowCatalog.Default, _bloodpriceOnly);
        EnemyDefinition wolf = new()
        {
            Id = "DireWolf",
            MaxHealth = 100f,
            Strength = 10,
            XPReward = 25,
        };

        StatsComponent stats = DataLoader.CreateEnemyStats(wolf, 0, null, bloodprice);

        Assert.Equal(1.25f, stats.AllDamageMultiplier, 3);
        Assert.Equal(38, stats.XPReward);
        Assert.Equal(1f, stats.GoldDropMultiplier, 3);
    }

    [Fact]
    public void UnlitPilgrimRaisesGoldAndAshenOathDoublesOnlyBossGold()
    {
        VowEffects unlit = VowCatalog.Evaluate(VowCatalog.Default, _unlitOnly);
        VowEffects ashen = VowCatalog.Evaluate(VowCatalog.Default, _ashenOnly);
        EnemyDefinition wolf = new() { Id = "DireWolf", MaxHealth = 60f, XPReward = 25 };
        EnemyDefinition boss = new() { Id = "CryptWarden", MaxHealth = 300f, XPReward = 200 };

        StatsComponent unlitWolf = DataLoader.CreateEnemyStats(wolf, 0, null, unlit);
        Assert.Equal(1.5f, unlitWolf.GoldDropMultiplier, 3);

        StatsComponent ashenWolf = DataLoader.CreateEnemyStats(wolf, 0, null, ashen);
        Assert.Equal(1f, ashenWolf.GoldDropMultiplier, 3);

        StatsComponent ashenBoss = DataLoader.CreateEnemyStats(boss, 0, null, ashen);
        Assert.Equal(2f, ashenBoss.GoldDropMultiplier, 3);

        StatsComponent combinedBoss = DataLoader.CreateEnemyStats(boss, 0, null, VowCatalog.Evaluate(VowCatalog.Default, _unlitAndAshen));
        Assert.Equal(3f, combinedBoss.GoldDropMultiplier, 3);
    }

    [Fact]
    public void RelicDropChanceBonusDropsARelicFromANonEliteKill()
    {
        EntityManager entities = new();
        EventBus events = new();
        InputService input = new(new FakeInputSource());
        Dictionary<string, EnemyDefinition> enemies = new(StringComparer.OrdinalIgnoreCase)
        {
            ["DireWolf"] = new EnemyDefinition { Id = "DireWolf", DropTableId = "Empty" },
        };
        Dictionary<string, DropTableDefinition> tables = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Empty"] = new DropTableDefinition { Id = "Empty", Drops = Array.Empty<DropEntry>() },
        };
        using LootSystem loot = new(entities, events, enemies, tables, input, new Random(1337));

        int enemy = entities.CreateEntity();
        entities.AddComponent(enemy, new TransformComponent(Vector2.Zero));
        entities.AddComponent(enemy, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock) { MaxHealth = 10f });

        events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));
        Assert.Equal(0, entities.GetPool<WorldDropComponent>().Entities.Length);

        int second = entities.CreateEntity();
        entities.AddComponent(second, new TransformComponent(Vector2.Zero));
        entities.AddComponent(second, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock) { MaxHealth = 10f });

        loot.RelicDropChanceBonus = 1f;
        events.Publish(new EntityDiedEvent(second, EntityManager.InvalidEntity));

        ComponentPool<WorldDropComponent> drops = entities.GetPool<WorldDropComponent>();
        Assert.Equal(1, drops.Entities.Length);
        Assert.True(RelicCatalog.Default.ContainsKey(drops.Get(drops.Entities[0]).ItemId));
    }

    [Fact]
    public void AshenOathChargesGoldForRestingAndRefusesWhenThePurseIsTooLight()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        CampfireSystem campfire = new(entities, events, input) { RestGoldCost = 25 };
        List<CampfireRestedEvent> rests = new();
        events.Subscribe<CampfireRestedEvent>(rests.Add);

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 20f,
            MaxHealth = 100f,
            CurrentDread = 60f,
        });
        entities.AddComponent(player, new InventoryComponent { Gold = 30 });

        int fire = entities.CreateEntity();
        entities.AddComponent(fire, new TransformComponent(new Vector2(30f, 0f)));
        entities.AddComponent(fire, new CampfireComponent("Camp", "VaelmoorCamp"));

        PressInteract(source, input, campfire);

        Assert.Single(rests);
        Assert.Equal(5, entities.GetPool<InventoryComponent>().Get(player).Gold);
        Assert.Equal(100f, entities.GetPool<StatsComponent>().Get(player).CurrentHealth);

        entities.GetPool<InventoryComponent>().Get(player).Gold = 10;
        entities.GetPool<StatsComponent>().Get(player).CurrentHealth = 20f;

        PressInteract(source, input, campfire);

        Assert.Single(rests);
        Assert.Equal(10, entities.GetPool<InventoryComponent>().Get(player).Gold);
        Assert.Equal(20f, entities.GetPool<StatsComponent>().Get(player).CurrentHealth);
    }

    [Fact]
    public void SaveAndLoadRoundTripTheActiveVowsAndAscensionTier()
    {
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(entities, events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>());
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>());
        SaveService service = new(entities, quests, inventory, _directory);

        try
        {
            int player = CreatePlayer(entities);
            service.ActiveVowIds = new List<string>(_unlitAndAshen);
            service.AscensionTier = 4;

            Assert.True(service.Save(player));

            SaveData loaded = Assert.IsType<SaveData>(service.Load());
            Assert.Equal(_unlitAndAshen, loaded.ActiveVowIds);
            Assert.Equal(4, loaded.AscensionTier);

            service.ActiveVowIds = new List<string>();
            service.AscensionTier = 0;

            Assert.True(service.Apply(player, loaded));
            Assert.Equal(_unlitAndAshen, service.ActiveVowIds);
            Assert.Equal(4, service.AscensionTier);
        }
        finally
        {
            service.Dispose();
            quests.Dispose();
        }
    }

    [Fact]
    public void OldSaveWithoutVowFieldsLoadsWithNoVowsAndTierZero()
    {
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(entities, events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>());
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>());
        SaveService service = new(entities, quests, inventory, _directory);

        try
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(service.SaveFilePath, "{ \"version\": 1, \"classId\": \"Vanguard\" }");

            SaveData data = Assert.IsType<SaveData>(service.Load());
            Assert.Empty(data.ActiveVowIds);
            Assert.Equal(0, data.AscensionTier);

            int player = CreatePlayer(entities);
            Assert.True(service.Apply(player, data));
            Assert.Empty(service.ActiveVowIds);
            Assert.Equal(0, service.AscensionTier);
        }
        finally
        {
            service.Dispose();
            quests.Dispose();
        }
    }

    [Fact]
    public void NewGamePlusTierEnablesVowsAtOrBelowTheCycle()
    {
        Assert.Empty(VowCatalog.GetVowIdsForTier(VowCatalog.Default, 0));
        Assert.Equal(_unlitOnly, VowCatalog.GetVowIdsForTier(VowCatalog.Default, 1));
        Assert.Equal(_tierTwo, VowCatalog.GetVowIdsForTier(VowCatalog.Default, 2));
        Assert.Equal(_tierThree, VowCatalog.GetVowIdsForTier(VowCatalog.Default, 3));
        Assert.Equal(_allVowIds, VowCatalog.GetVowIdsForTier(VowCatalog.Default, 4));
        Assert.Equal(_allVowIds, VowCatalog.GetVowIdsForTier(VowCatalog.Default, 9));
        Assert.Empty(VowCatalog.GetVowIdsForTier(VowCatalog.Default, -3));

        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(entities, events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>());
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>());
        SaveService service = new(entities, quests, inventory, _directory);

        try
        {
            SaveData current = new() { ClassId = "Vanguard", MaxHealth = 100f, MaxStamina = 80f };

            for (int cycle = 1; cycle <= 6; cycle++)
            {
                SaveData next = Assert.IsType<SaveData>(service.CreateNewGamePlusSave(current));
                int expectedTier = Math.Min(cycle, VowCatalog.MaxAscensionTier);

                Assert.Equal(cycle, next.NewGamePlusCycle);
                Assert.Equal(expectedTier, next.AscensionTier);
                Assert.Equal(VowCatalog.GetVowIdsForTier(VowCatalog.Default, expectedTier), next.ActiveVowIds);
                current = next;
            }
        }
        finally
        {
            service.Dispose();
            quests.Dispose();
        }
    }

    [Fact]
    public void LocalizationCataloguesCarryTheSameVowKeysAndResolveThemInBothLocales()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        Dictionary<string, string> english = ReadJson(Path.Combine(localizationDirectory, "en.json"));
        Dictionary<string, string> polish = ReadJson(Path.Combine(localizationDirectory, "pl.json"));

        Assert.Equal(english.Keys.OrderBy(key => key, StringComparer.Ordinal), polish.Keys.OrderBy(key => key, StringComparer.Ordinal));

        foreach (VowDefinition vow in VowCatalog.Default.Values)
        {
            AssertVowKeys(english, vow);
            AssertVowKeys(polish, vow);
        }

        foreach (string id in _allVowIds)
        {
            VowDefinition vow = VowCatalog.Default[id];
            Assert.NotEqual(english[vow.FlavorKey], polish[vow.FlavorKey]);
        }
    }

    [Fact]
    public void EveryVowFlavorResolvesAndHasAtLeastTwoSentencesInBothLocales()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        Dictionary<string, string> english = ReadJson(Path.Combine(localizationDirectory, "en.json"));
        Dictionary<string, string> polish = ReadJson(Path.Combine(localizationDirectory, "pl.json"));

        foreach (VowDefinition vow in VowCatalog.Default.Values)
        {
            Assert.True(english.TryGetValue(vow.FlavorKey, out string? enFlavor), $"Missing English flavor '{vow.FlavorKey}'.");
            Assert.True(polish.TryGetValue(vow.FlavorKey, out string? plFlavor), $"Missing Polish flavor '{vow.FlavorKey}'.");
            Assert.True(CountSentences(enFlavor!) >= 2, $"English flavor for '{vow.Id}' needs at least 2 sentences.");
            Assert.True(CountSentences(plFlavor!) >= 2, $"Polish flavor for '{vow.Id}' needs at least 2 sentences.");
            Assert.False(string.IsNullOrWhiteSpace(english[vow.NameKey]));
            Assert.False(string.IsNullOrWhiteSpace(polish[vow.NameKey]));
            Assert.False(string.IsNullOrWhiteSpace(english[vow.DescKey]));
            Assert.False(string.IsNullOrWhiteSpace(polish[vow.DescKey]));
            Assert.DoesNotContain('—', plFlavor!);
        }
    }

    [Fact]
    public void PerFrameVowQueryDoesNotAllocate()
    {
        VowRunState state = new(VowCatalog.Default);
        state.SetActiveVows(_allVowIds);
        float warmup = 0f;

        for (int i = 0; i < 100; i++)
        {
            warmup += QueryVows(state);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        float total = 0f;

        for (int i = 0; i < 10000; i++)
        {
            total += QueryVows(state);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
        Assert.True(total > 0f);
        Assert.True(warmup > 0f);
    }

    [Fact]
    public void MissingOrInvalidVowFileFallsBackToTheShippedVowsWithAWarning()
    {
        List<string> warnings = new();
        IReadOnlyDictionary<string, VowDefinition> missing = VowLoader.LoadVows(Path.Combine(_directory, "missing"), warnings.Add);

        Assert.Equal(4, missing.Count);
        Assert.Single(warnings);
        Assert.Contains("not found", warnings[0], StringComparison.OrdinalIgnoreCase);

        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, VowLoader.VowsFileName), "{ not json");
        warnings.Clear();

        IReadOnlyDictionary<string, VowDefinition> invalid = VowLoader.LoadVows(_directory, warnings.Add);

        Assert.Equal(4, invalid.Count);
        Assert.Single(warnings);
        Assert.Contains("invalid JSON", warnings[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VowSelectionTogglesInMenuAndResetsOnReopen()
    {
        using MainMenuOverlay menu = new();
        menu.OpenVowSelect();
        Assert.Empty(menu.SelectedVowIds);

        menu.SetSelectedVows(_unknownWithUnlitAndAshen);
        Assert.Equal(_unlitAndAshen, menu.SelectedVowIds);

        menu.OpenVowSelect();
        Assert.Empty(menu.SelectedVowIds);
    }

    [Fact]
    public void JournalListsActiveVowsInTheLoreTab()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        LocalizationService localization = LocalizationService.Load(localizationDirectory, "en");
        VowRunState state = new(VowCatalog.Default);
        state.SetActiveVows(_unlitAndAshen);
        using JournalOverlay journal = new(localization: localization, vows: state);

        journal.Open();
        journal.SetTab(JournalTab.Lore);

        Assert.Equal(2, journal.LoreCount);
        Assert.Equal("vow.UnlitPilgrim", journal.SelectedLoreKey);
        Assert.Equal(localization.Get("vow.unlitPilgrim.name"), journal.SelectedLoreTitle);
        Assert.Equal(localization.Get("vow.unlitPilgrim.flavor"), journal.SelectedLoreBody);
    }

    private static int CreatePlayer(EntityManager entities)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            Level = 1,
            NextLevelXP = 100,
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 80f,
            MaxStamina = 80f,
            StaminaRegenRate = 16f,
        });
        entities.AddComponent(player, new InventoryComponent());
        entities.AddComponent(player, new EquipmentComponent());
        entities.AddComponent(player, new SkillComponent());
        return player;
    }

    private static void PressInteract(FakeInputSource source, InputService input, CampfireSystem system)
    {
        source.Keyboard = new KeyboardState(Keys.E);
        input.Update();
        system.Update(0f);
        source.Keyboard = new KeyboardState();
        input.Update();
    }

    private static void AssertVowKeys(Dictionary<string, string> catalogue, VowDefinition vow)
    {
        Assert.True(catalogue.TryGetValue(vow.NameKey, out string? name) && !string.IsNullOrWhiteSpace(name));
        Assert.True(catalogue.TryGetValue(vow.DescKey, out string? desc) && !string.IsNullOrWhiteSpace(desc));
        Assert.True(catalogue.TryGetValue(vow.FlavorKey, out string? flavor) && !string.IsNullOrWhiteSpace(flavor));
    }

    private static int CountSentences(string text)
    {
        return Regex.Count(text, @"[.!?]");
    }

    private static Dictionary<string, string> ReadJson(string path)
    {
        Dictionary<string, string>? data = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
        return data ?? throw new InvalidOperationException($"Could not parse '{path}'.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float QueryVows(VowRunState state)
    {
        VowEffects effects = state.GetEffects();
        float sum = effects.MinDreadFloor + effects.EnemyXpMultiplier + effects.PlayerGoldMultiplier + effects.LanternFuelEfficiencyMultiplier;

        if (state.HasVow("AshenOath"))
        {
            sum += effects.CampfireRestGoldCost;
        }

        if (state.HasVow("Dreadbound"))
        {
            sum += effects.RelicDropChanceBonus;
        }

        return sum;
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
