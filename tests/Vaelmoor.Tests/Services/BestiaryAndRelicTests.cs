using System.Globalization;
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

public sealed class BestiaryAndRelicTests : IDisposable
{
    private const float FrameTime = 1f / 60f;
    private const float BaseSpeed = 200f;
    private const string Compass = "ShatteredNavigatorsCompass";
    private const string IronBrand = "ExecutionersIronBrand";
    private const string LanternRelic = "WardensCagedEmber";
    private const string DreadRelic = "MireboundWhisperStone";
    private const string ParryRelic = "DuelistsBrokenOath";
    private const string CatalystRelic = "HollowTitheChalice";

    private static readonly string[] _newRelicIds = { LanternRelic, DreadRelic, ParryRelic, CatalystRelic };

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;

    public BestiaryAndRelicTests()
    {
        _input = new InputService(_source);
    }

    public void Dispose()
    {
    }

    [Fact]
    public void KnowledgeIncrementsAndUnlocksTiers()
    {
        BestiaryService bestiary = new(_entities, _events);
        bestiary.AwardKnowledge("DireWolf", 1);
        Assert.Equal(1, bestiary.GetKnowledge("DireWolf"));
        Assert.Equal(1, bestiary.GetTier("DireWolf"));

        bestiary.AwardKnowledge("DireWolf", 4);
        Assert.Equal(5, bestiary.GetKnowledge("DireWolf"));
        Assert.Equal(2, bestiary.GetTier("DireWolf"));

        bestiary.AwardKnowledge("DireWolf", 7);
        Assert.Equal(12, bestiary.GetKnowledge("DireWolf"));
        Assert.Equal(3, bestiary.GetTier("DireWolf"));
        Assert.True(bestiary.IsTierUnlocked("DireWolf", 3));
    }

    [Fact]
    public void EnemyDeathAwardsBestiaryKnowledgeThroughTheEventBusAndIgnoresPlayers()
    {
        using BestiaryService bestiary = new(_entities, _events);

        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new TransformComponent(Vector2.Zero));
        _entities.AddComponent(enemy, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock));
        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(1, bestiary.GetKnowledge("DireWolf"));

        int player = CreatePlayer();
        _events.Publish(new EntityDiedEvent(player, EntityManager.InvalidEntity));

        Assert.Equal(0, bestiary.GetKnowledge("Vanguard"));
    }

    [Fact]
    public void CorpseClueAndLoreAltarInspectionAwardsThreeKnowledgeAndPublishesBanner()
    {
        using BestiaryService bestiary = new(_entities, _events);
        WorldPropSystem system = new(_entities, _events, _input, bestiary);
        List<WorldPropMessageEvent> messages = new();
        _events.Subscribe<WorldPropMessageEvent>(messages.Add);

        int player = CreatePlayer();
        int clue = CreateInspectionProp(WorldPropKind.CorpseClue, new Vector2(30f, 0f), "DireWolf");
        int altar = CreateInspectionProp(WorldPropKind.LoreAltar, new Vector2(30f, 0f), "CultistAcolyte");

        Step(system, Keys.E);

        Assert.Equal(BestiaryService.CorpseClueKnowledgeAward, bestiary.GetKnowledge("DireWolf"));
        Assert.Equal(BestiaryService.Tier1Threshold, bestiary.GetTier("DireWolf"));
        Assert.True(_entities.GetPool<WorldPropComponent>().Get(clue).IsTriggered);
        Assert.Equal(clue, system.LastInspectedProp);
        Assert.Equal("DireWolf", system.LastInspectedArchetype);
        Assert.Equal(WorldPropMessageKind.LoreDiscovered, system.LastMessageKind);
        Assert.Equal(WorldPropMessageKind.LoreDiscovered, Assert.Single(messages).Kind);

        Step(system, Keys.None);
        Step(system, Keys.E);

        Assert.Equal(BestiaryService.CorpseClueKnowledgeAward, bestiary.GetKnowledge("CultistAcolyte"));
        Assert.True(_entities.GetPool<WorldPropComponent>().Get(altar).IsTriggered);
        Assert.Equal(altar, system.LastInspectedProp);
        Assert.Equal(2, messages.Count);
    }

    [Fact]
    public void InspectedCorpseClueCannotBeInspectedTwice()
    {
        using BestiaryService bestiary = new(_entities, _events);
        WorldPropSystem system = new(_entities, _events, _input, bestiary);
        CreatePlayer();
        CreateInspectionProp(WorldPropKind.CorpseClue, new Vector2(30f, 0f), "DireWolf");

        Step(system, Keys.E);
        Step(system, Keys.None);
        Step(system, Keys.E);

        Assert.Equal(BestiaryService.CorpseClueKnowledgeAward, bestiary.GetKnowledge("DireWolf"));
    }

    [Fact]
    public void RelicEquipAndUnequipStayRestrictedToSafeZonesOrCampfires()
    {
        InventoryService inventoryService = new(_entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        int darkPlayer = CreatePlayerWithZone(ZoneKind.Dark);
        Assert.False(inventoryService.EquipRelic(darkPlayer, Compass));
        Assert.False(inventoryService.UnequipRelic(darkPlayer));

        int safePlayer = CreatePlayerWithZone(ZoneKind.Safe);
        Assert.True(inventoryService.EquipRelic(safePlayer, Compass));
        Assert.Equal(Compass, _entities.GetPool<InventoryComponent>().Get(safePlayer).EquippedRelicId);
        Assert.True(inventoryService.UnequipRelic(safePlayer));
        Assert.Equal(string.Empty, _entities.GetPool<InventoryComponent>().Get(safePlayer).EquippedRelicId);

        int wanderer = CreatePlayerWithZone(ZoneKind.Dark);
        Assert.False(inventoryService.EquipRelic(wanderer, Compass));
        int campfire = _entities.CreateEntity();
        _entities.AddComponent(campfire, new TransformComponent(new Vector2(40f, 0f)));
        _entities.AddComponent(campfire, new CampfireComponent("Camp", "Test") { InteractRange = 72f });
        Assert.True(inventoryService.EquipRelic(wanderer, Compass));
    }

    [Fact]
    public void BestiaryKnowledgeAndEquippedRelicPersistThroughSaveData()
    {
        using BestiaryService bestiary = new(_entities, _events);
        bestiary.AwardKnowledge("DireWolf", 5);

        int player = CreatePlayer();
        _entities.GetPool<InventoryComponent>().Get(player).EquippedRelicId = Compass;

        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-best-" + Guid.NewGuid().ToString("N"));
        InventoryService inventoryService = new(_entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        SaveService save = new(_entities, new QuestService(_entities, _events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>()), inventoryService, directory, bestiary: bestiary);

        try
        {
            Assert.True(save.Save(player));
            SaveData data = save.Load()!;
            Assert.Equal(5, data.BestiaryKnowledge["DireWolf"]);
            Assert.Equal(Compass, data.EquippedRelicId);

            using BestiaryService restoredBestiary = new(_entities, _events);
            SaveService restoredSave = new(_entities, new QuestService(_entities, _events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>()), inventoryService, directory, bestiary: restoredBestiary);
            int target = CreatePlayer();
            Assert.True(restoredSave.Apply(target, data));
            Assert.Equal(5, restoredBestiary.GetKnowledge("DireWolf"));
            Assert.Equal(Compass, _entities.GetPool<InventoryComponent>().Get(target).EquippedRelicId);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void ShatteredCompassDisablesGuardButPreservesBackstep()
    {
        Assert.True(RelicCatalog.TryGet(null, Compass, out RelicDefinition compass));
        Assert.False(compass.CanBlock);
        Assert.False(compass.CanParry);

        int guarded = CreateRelicPlayer(Compass);
        _entities.AddComponent(guarded, new DefenseComponent(DefensiveStyle.ParryBlock) { GuardCapable = true });
        ref ActionStateComponent guardState = ref _entities.GetPool<ActionStateComponent>().Get(guarded);
        guardState.CurrentState = ActionState.Blocking;
        DefenseSystem defense = new(_entities, _events, _input);
        defense.Update(FrameTime);

        DefenseComponent defenseState = _entities.GetPool<DefenseComponent>().Get(guarded);
        Assert.False(defenseState.IsGuarding);
        Assert.False(defenseState.IsBlocking);
        Assert.False(defenseState.BlockHeld);

        int runner = CreateRelicPlayer(Compass);
        ActionStateSystem actions = new(_entities, _input, _events);
        Step(actions, Keys.Space);

        ActionStateComponent state = _entities.GetPool<ActionStateComponent>().Get(runner);
        Assert.Equal(ActionState.Backstep, state.CurrentState);
        float expectedCost = ActionStateSystem.BackstepStaminaCost * compass.BackstepStaminaCostMultiplier;
        Assert.Equal(100f - expectedCost, _entities.GetPool<StatsComponent>().Get(runner).CurrentStamina, 3);
    }

    [Fact]
    public void EquippedRelicsApplyTheirMultipliersFromRelicsJson()
    {
        Assert.True(RelicCatalog.TryGet(null, IronBrand, out RelicDefinition brand));
        Assert.True(RelicCatalog.TryGet(null, Compass, out RelicDefinition compass));

        int attacker = CreateRelicPlayer(IronBrand);
        ActionStateSystem actions = new(_entities, _input, _events);
        Step(actions, Keys.J);

        ActionStateComponent state = _entities.GetPool<ActionStateComponent>().Get(attacker);
        Assert.Equal(ActionStateSystem.AttackWindupDuration * brand.WindupDurationMultiplier, state.WindupDuration, 4);

        int runner = CreateRelicPlayer(Compass);
        MovementSystem movement = new(_entities, _input);
        Step(movement, Keys.W);

        Vector2 velocity = _entities.GetPool<VelocityComponent>().Get(runner).Velocity;
        Assert.Equal(-BaseSpeed * compass.MovementSpeedMultiplier, velocity.Y, 3);
    }

    [Fact]
    public void ShatteredCompassRevealsBearTrapsInUnlitDarkness()
    {
        WorldPropSystem system = new(_entities, _events, _input);
        int trap = CreateInspectionProp(WorldPropKind.BearTrap, new Vector2(400f, 0f), string.Empty);
        _entities.AddComponent(trap, new SpriteComponent("prop_bear_trap"));
        int player = CreatePlayer();
        _entities.AddComponent(player, new StealthComponent());

        system.Update(0f);
        Assert.Equal(31, _entities.GetPool<SpriteComponent>().Get(trap).Tint.A);

        _entities.GetPool<InventoryComponent>().Get(player).EquippedRelicId = Compass;
        system.Update(0f);
        Assert.Equal(255, _entities.GetPool<SpriteComponent>().Get(trap).Tint.A);
    }

    [Fact]
    public void EliteEnemiesGetHalfMoreHealthAndAnEliteTint()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock)
        {
            MaxHealth = 40f,
            CurrentHealth = 40f,
        });
        _entities.AddComponent(enemy, new SpriteComponent("enemy_direwolf"));

        DataLoader.MakeElite(_entities, enemy);

        StatsComponent stats = _entities.GetPool<StatsComponent>().Get(enemy);
        Assert.True(stats.IsElite);
        Assert.Equal(40f * DataLoader.EliteHealthMultiplier, stats.MaxHealth, 3);
        Assert.Equal(stats.MaxHealth, stats.CurrentHealth, 3);
        Assert.Equal(DataLoader.EliteTint, _entities.GetPool<SpriteComponent>().Get(enemy).Tint);
    }

    [Fact]
    public void BestiaryOverlayTogglesOnTheBKeyAndCyclesEntries()
    {
        using BestiaryService bestiary = new(_entities, _events);
        BestiaryOverlay overlay = new(bestiary);
        Assert.True(overlay.ArchetypeIds.Count > 1);

        _source.Keyboard = new KeyboardState(Keys.B);
        _input.Update();
        overlay.Update(FrameTime, _input);
        Assert.True(overlay.IsOpen);
        Assert.Equal(0, overlay.SelectedIndex);

        _source.Keyboard = new KeyboardState(Keys.S);
        _input.Update();
        overlay.Update(FrameTime, _input);
        Assert.Equal(1, overlay.SelectedIndex);

        _source.Keyboard = new KeyboardState();
        _input.Update();
        overlay.Update(FrameTime, _input);
        _source.Keyboard = new KeyboardState(Keys.B);
        _input.Update();
        overlay.Update(FrameTime, _input);
        Assert.False(overlay.IsOpen);
    }

    [Fact]
    public void ShippedRelicCatalogShipsEightRelicsWithUniqueIdsNamesAndEffects()
    {
        IReadOnlyDictionary<string, RelicDefinition> relics = RelicCatalog.Default;
        Assert.Equal(8, relics.Count);
        Assert.Equal(relics.Count, relics.Values.Select(relic => relic.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(relics.Count, relics.Values.Select(relic => relic.NameKey).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        HashSet<string> signatures = new(StringComparer.Ordinal);

        foreach (RelicDefinition relic in relics.Values)
        {
            string signature = string.Join(
                '|',
                relic.MovementSpeedMultiplier.ToString("R", CultureInfo.InvariantCulture),
                relic.BackstepStaminaCostMultiplier.ToString("R", CultureInfo.InvariantCulture),
                relic.TrapsVisibleInDarkness,
                relic.CanBlock,
                relic.CanParry,
                relic.ParryStaminaRestore.ToString("R", CultureInfo.InvariantCulture),
                relic.ParryHeal.ToString("R", CultureInfo.InvariantCulture),
                relic.IncomingDamageMultiplier.ToString("R", CultureInfo.InvariantCulture),
                relic.LanternFuelConsumptionMultiplier.ToString("R", CultureInfo.InvariantCulture),
                relic.LanternBurnsNearby,
                relic.DreadGainMultiplierWhenExtinguished.ToString("R", CultureInfo.InvariantCulture),
                relic.MeleeDamageMultiplier.ToString("R", CultureInfo.InvariantCulture),
                relic.InstantGuardBreakOnStaggered,
                relic.WindupDurationMultiplier.ToString("R", CultureInfo.InvariantCulture),
                relic.LanternLitDamageMultiplier.ToString("R", CultureInfo.InvariantCulture),
                relic.LanternUnlitDamageMultiplier.ToString("R", CultureInfo.InvariantCulture),
                relic.DreadDamageMultiplierBonus.ToString("R", CultureInfo.InvariantCulture),
                relic.CatalystPowerMultiplier.ToString("R", CultureInfo.InvariantCulture));

            Assert.True(signatures.Add(signature), $"Relic '{relic.Id}' duplicates the effects of another relic.");
        }
    }

    [Fact]
    public void NewRelicsAreReferencedByRareValidDropTableEntries()
    {
        IReadOnlyDictionary<string, RelicDefinition> relics = RelicLoader.LoadRelics();
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();
        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables();

        foreach (DropTableDefinition table in tables.Values)
        {
            foreach (DropEntry entry in table.Drops)
            {
                Assert.True(
                    items.ContainsKey(entry.ItemId) || relics.ContainsKey(entry.ItemId),
                    $"Drop table '{table.Id}' references unknown item or relic '{entry.ItemId}'.");
            }
        }

        foreach (string relicId in _newRelicIds)
        {
            Assert.True(relics.ContainsKey(relicId), $"Missing relic '{relicId}'.");
            List<DropEntry> entries = new();

            foreach (DropTableDefinition table in tables.Values)
            {
                foreach (DropEntry entry in table.Drops)
                {
                    if (string.Equals(entry.ItemId, relicId, StringComparison.OrdinalIgnoreCase))
                    {
                        entries.Add(entry);
                    }
                }
            }

            Assert.NotEmpty(entries);

            foreach (DropEntry entry in entries)
            {
                Assert.Equal(1, entry.MinQuantity);
                Assert.Equal(1, entry.MaxQuantity);
                Assert.InRange(entry.Chance, 0.005f, 0.03f);
            }
        }
    }

    [Fact]
    public void RelicLocalizationKeysMatchBetweenEnglishAndPolish()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        Dictionary<string, string> english = ReadLocalization(Path.Combine(localizationDirectory, "en.json"));
        Dictionary<string, string> polish = ReadLocalization(Path.Combine(localizationDirectory, "pl.json"));

        Assert.Equal(english.Keys.OrderBy(key => key, StringComparer.Ordinal), polish.Keys.OrderBy(key => key, StringComparer.Ordinal));

        foreach (RelicDefinition relic in RelicCatalog.Default.Values)
        {
            AssertRelicKey(english, relic.NameKey);
            AssertRelicKey(polish, relic.NameKey);
            AssertRelicKey(english, relic.DescriptionKey);
            AssertRelicKey(polish, relic.DescriptionKey);
            AssertRelicKey(english, relic.BlessingKey);
            AssertRelicKey(polish, relic.BlessingKey);
            AssertRelicKey(english, relic.CurseKey);
            AssertRelicKey(polish, relic.CurseKey);
        }

        foreach (string relicId in _newRelicIds)
        {
            RelicDefinition relic = RelicCatalog.Default[relicId];
            Assert.False(string.IsNullOrWhiteSpace(relic.FlavorKey));
            AssertRelicKey(english, relic.FlavorKey);
            AssertRelicKey(polish, relic.FlavorKey);
            Assert.NotEqual(english[relic.FlavorKey], polish[relic.FlavorKey]);
            Assert.NotEqual(english[relic.DescriptionKey], polish[relic.DescriptionKey]);
            Assert.DoesNotContain('—', polish[relic.FlavorKey]);
        }
    }

    [Fact]
    public void NewRelicFlavorResolvesWithAtLeastTwoSentencesInBothLocales()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        Dictionary<string, string> english = ReadLocalization(Path.Combine(localizationDirectory, "en.json"));
        Dictionary<string, string> polish = ReadLocalization(Path.Combine(localizationDirectory, "pl.json"));

        foreach (string relicId in _newRelicIds)
        {
            RelicDefinition relic = RelicCatalog.Default[relicId];
            Assert.True(english.TryGetValue(relic.FlavorKey, out string? enFlavor), $"Missing English flavor '{relic.FlavorKey}'.");
            Assert.True(polish.TryGetValue(relic.FlavorKey, out string? plFlavor), $"Missing Polish flavor '{relic.FlavorKey}'.");
            Assert.True(Regex.Count(enFlavor!, @"[.!?]") >= 2, $"English flavor for '{relic.Id}' needs at least 2 sentences.");
            Assert.True(Regex.Count(plFlavor!, @"[.!?]") >= 2, $"Polish flavor for '{relic.Id}' needs at least 2 sentences.");
            Assert.True(Regex.Count(english[relic.DescriptionKey], @"[.!?]") >= 2, $"English description for '{relic.Id}' needs at least 2 sentences.");
            Assert.True(Regex.Count(polish[relic.DescriptionKey], @"[.!?]") >= 2, $"Polish description for '{relic.Id}' needs at least 2 sentences.");
        }
    }

    [Fact]
    public void NewRelicEffectsStayWithinSanityBoundsAndCarryTheirArchetypeTwist()
    {
        foreach (RelicDefinition relic in RelicCatalog.Default.Values)
        {
            Assert.InRange(relic.MovementSpeedMultiplier, 0.5f, 2f);
            Assert.InRange(relic.BackstepStaminaCostMultiplier, 0.5f, 2f);
            Assert.InRange(relic.ParryStaminaRestore, 0f, 40f);
            Assert.InRange(relic.ParryHeal, 0f, 20f);
            Assert.InRange(relic.IncomingDamageMultiplier, 1f, 2f);
            Assert.InRange(relic.LanternFuelConsumptionMultiplier, 0.5f, 2f);
            Assert.InRange(relic.DreadGainMultiplierWhenExtinguished, 1f, 2f);
            Assert.InRange(relic.MeleeDamageMultiplier, 0.5f, 2f);
            Assert.InRange(relic.WindupDurationMultiplier, 0.5f, 2f);
            Assert.InRange(relic.LanternLitDamageMultiplier, 0.5f, 2f);
            Assert.InRange(relic.LanternUnlitDamageMultiplier, 0.5f, 2f);
            Assert.InRange(relic.DreadDamageMultiplierBonus, 0f, 1f);
            Assert.InRange(relic.CatalystPowerMultiplier, 0.5f, 2f);
        }

        RelicDefinition lantern = RelicCatalog.Default[LanternRelic];
        Assert.True(lantern.LanternLitDamageMultiplier > 1f);
        Assert.True(lantern.LanternUnlitDamageMultiplier < 1f);
        Assert.True(lantern.LanternFuelConsumptionMultiplier > 1f);

        RelicDefinition dread = RelicCatalog.Default[DreadRelic];
        Assert.True(dread.DreadDamageMultiplierBonus > 0f);
        Assert.True(dread.DreadGainMultiplierWhenExtinguished > 1f);
        Assert.True(dread.IncomingDamageMultiplier > 1f);

        RelicDefinition parry = RelicCatalog.Default[ParryRelic];
        Assert.True(parry.InstantGuardBreakOnStaggered);
        Assert.True(parry.ParryStaminaRestore > 0f);
        Assert.True(parry.BackstepStaminaCostMultiplier > 1f);

        RelicDefinition catalyst = RelicCatalog.Default[CatalystRelic];
        Assert.True(catalyst.CatalystPowerMultiplier > 1f);
        Assert.True(catalyst.MeleeDamageMultiplier < 1f);
    }

    [Fact]
    public void NewRelicLanternAndDreadMultipliersFollowTheRules()
    {
        Assert.True(RelicCatalog.TryGet(null, LanternRelic, out RelicDefinition lantern));
        Assert.Equal(lantern.LanternLitDamageMultiplier, RelicCatalog.GetLanternDreadDamageMultiplier(in lantern, lanternLit: true, dread: 0f), 4);
        Assert.Equal(lantern.LanternUnlitDamageMultiplier, RelicCatalog.GetLanternDreadDamageMultiplier(in lantern, lanternLit: false, dread: 100f), 4);

        Assert.True(RelicCatalog.TryGet(null, DreadRelic, out RelicDefinition dread));
        Assert.Equal(1f, RelicCatalog.GetLanternDreadDamageMultiplier(in dread, lanternLit: false, dread: 0f), 4);
        Assert.Equal(1f + (dread.DreadDamageMultiplierBonus * 0.5f), RelicCatalog.GetLanternDreadDamageMultiplier(in dread, lanternLit: false, dread: 50f), 4);
        Assert.Equal(1f + dread.DreadDamageMultiplierBonus, RelicCatalog.GetLanternDreadDamageMultiplier(in dread, lanternLit: false, dread: 100f), 4);
        Assert.Equal(1f + dread.DreadDamageMultiplierBonus, RelicCatalog.GetLanternDreadDamageMultiplier(in dread, lanternLit: true, dread: 250f), 4);
        Assert.Equal(1f, RelicCatalog.GetLanternDreadDamageMultiplier(in dread, lanternLit: false, dread: -25f), 4);
    }

    [Fact]
    public void NewRelicsRollDeterministicallyFromSeededLootTables()
    {
        EntityManager entities = new();
        EventBus events = new();
        InputService input = new(new FakeInputSource());
        Dictionary<string, EnemyDefinition> enemies = new(StringComparer.OrdinalIgnoreCase)
        {
            ["RelicCarrier"] = new EnemyDefinition { Id = "RelicCarrier", DropTableId = "RelicDrops" },
        };
        DropEntry[] entries = _newRelicIds
            .Select(id => new DropEntry { ItemId = id, MinQuantity = 1, MaxQuantity = 1, Chance = 1f })
            .ToArray();
        Dictionary<string, DropTableDefinition> tables = new(StringComparer.OrdinalIgnoreCase)
        {
            ["RelicDrops"] = new DropTableDefinition { Id = "RelicDrops", Drops = entries },
        };
        using LootSystem loot = new(entities, events, enemies, tables, input, new Random(2026));

        int enemy = entities.CreateEntity();
        entities.AddComponent(enemy, new TransformComponent(Vector2.Zero));
        entities.AddComponent(enemy, new StatsComponent("RelicCarrier", DefensiveStyle.ParryBlock) { MaxHealth = 10f });

        events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        ComponentPool<WorldDropComponent> drops = entities.GetPool<WorldDropComponent>();
        Assert.Equal(_newRelicIds.Length, drops.Entities.Length);
        HashSet<string> dropped = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < drops.Entities.Length; i++)
        {
            dropped.Add(drops.Get(drops.Entities[i]).ItemId);
        }

        foreach (string relicId in _newRelicIds)
        {
            Assert.Contains(relicId, dropped);
        }
    }

    [Fact]
    public void CatalystRelicEmpowersCatalystDamage()
    {
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();
        ItemDefinition chalice = items["BloodChalice"];

        int caster = CreatePlayer();
        _entities.AddComponent(caster, new FactionComponent(Faction.Player));
        _entities.AddComponent(caster, new EquipmentComponent { OffHandItemId = "BloodChalice" });
        _entities.GetPool<InventoryComponent>().Get(caster).EquippedRelicId = CatalystRelic;

        int target = _entities.CreateEntity();
        _entities.AddComponent(target, new TransformComponent(new Vector2(40f, 0f)));
        _entities.AddComponent(target, new StatsComponent("MireGhoul", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        _entities.AddComponent(target, new FactionComponent(Faction.HostileMonster));

        PlayerAbilitySystem ability = new(_entities, _input, items, _events);
        Assert.True(ability.TryCast(caster, chalice));

        float expected = 100f - (chalice.CatalystDamage * RelicCatalog.Default[CatalystRelic].CatalystPowerMultiplier);
        Assert.Equal(expected, _entities.GetPool<StatsComponent>().Get(target).CurrentHealth, 3);
    }

    [Fact]
    public void ZoneBestiaryCompletionAwardsBoonExactlyOnceAndSetsZoneMultiplier()
    {
        using BestiaryService bestiary = new(_entities, _events);
        List<BestiaryBoonUnlockedEvent> unlocked = new();
        _events.Subscribe<BestiaryBoonUnlockedEvent>(unlocked.Add);

        Assert.True(bestiary.TryGetZoneReward("CursedWoods", out BestiaryZoneRewardDefinition reward));
        Assert.Equal(0, bestiary.GetZoneMasteredCount("CursedWoods"));
        Assert.Equal(reward.ArchetypeIds.Count, bestiary.GetZoneArchetypeCount("CursedWoods"));

        for (int i = 0; i < reward.ArchetypeIds.Count; i++)
        {
            bestiary.AddKnowledge(reward.ArchetypeIds[i], BestiaryService.Tier3Threshold);
        }

        Assert.True(bestiary.IsZoneRewardUnlocked("CursedWoods"));
        Assert.Equal(reward.ArchetypeIds.Count, bestiary.GetZoneMasteredCount("CursedWoods"));
        Assert.Equal(0.5f, bestiary.GetZoneDryLanternDreadMultiplier("CursedWoods"), 4);
        Assert.Equal(1f, bestiary.GetZoneDryLanternDreadMultiplier("AshSwamp"), 4);
        Assert.False(bestiary.IsEpilogueUnlocked);
        BestiaryBoonUnlockedEvent first = Assert.Single(unlocked);
        Assert.Equal("CursedWoods", first.ZoneId);
        Assert.Equal("HollowwoodVigil", first.BoonId);
        Assert.False(first.AllZonesComplete);

        bestiary.AddKnowledge(reward.ArchetypeIds[0], 50);
        bestiary.AwardKnowledge(reward.ArchetypeIds[1], 50);
        Assert.Single(unlocked);
    }

    [Fact]
    public void ZoneProgressCountsOnlyFullyMasteredArchetypes()
    {
        using BestiaryService bestiary = new(_entities, _events);
        Assert.True(bestiary.TryGetZoneReward("AshSwamp", out BestiaryZoneRewardDefinition reward));
        string first = reward.ArchetypeIds[0];
        bestiary.AddKnowledge(first, BestiaryService.Tier2Threshold);
        Assert.Equal(BestiaryService.CompletionTier - 1, bestiary.GetTier(first));
        Assert.Equal(0, bestiary.GetZoneMasteredCount("AshSwamp"));

        bestiary.AddKnowledge(first, BestiaryService.Tier3Threshold - BestiaryService.Tier2Threshold);
        Assert.Equal(BestiaryService.CompletionTier, bestiary.GetTier(first));
        Assert.Equal(1, bestiary.GetZoneMasteredCount("AshSwamp"));
        Assert.False(bestiary.IsZoneRewardUnlocked("AshSwamp"));
    }

    [Fact]
    public void ZoneBoonsAndEpiloguePersistThroughSaveData()
    {
        using BestiaryService bestiary = new(_entities, _events);
        CompleteAllZones(bestiary);
        Assert.True(bestiary.IsEpilogueUnlocked);
        Assert.Equal(bestiary.ZoneRewards.Count, bestiary.UnlockedZoneRewardCount);

        int player = CreatePlayer();
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-boon-" + Guid.NewGuid().ToString("N"));
        InventoryService inventoryService = new(_entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        SaveService save = new(_entities, new QuestService(_entities, _events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>()), inventoryService, directory, bestiary: bestiary);

        try
        {
            Assert.True(save.Save(player));
            SaveData data = save.Load()!;
            Assert.True(data.BestiaryRewardsMigrated);
            Assert.Equal(bestiary.ZoneRewards.Count, data.UnlockedBestiaryBoonIds.Count);
            Assert.Contains("HollowwoodVigil", data.UnlockedBestiaryBoonIds);

            using BestiaryService restored = new(_entities, _events);
            SaveService restoredSave = new(_entities, new QuestService(_entities, _events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>()), inventoryService, directory, bestiary: restored);
            int target = CreatePlayer();
            Assert.True(restoredSave.Apply(target, data));
            Assert.True(restored.IsEpilogueUnlocked);
            Assert.True(restored.IsZoneRewardUnlocked("CharredAbbey"));
            Assert.Equal(1.25f, restored.GetZoneLanternDreadDecayMultiplier("CharredAbbey"), 4);
            Assert.Equal(0.75f, restored.GetZoneDreadRiseMultiplier("BlackmireBastion"), 4);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void LegacySaveMigrationFlagSkipsRetroactiveBoonsAndStaysMigrated()
    {
        using BestiaryService bestiary = new(_entities, _events);
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-migrate-" + Guid.NewGuid().ToString("N"));
        InventoryService inventoryService = new(_entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        SaveService save = new(_entities, new QuestService(_entities, _events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>()), inventoryService, directory, bestiary: bestiary);

        try
        {
            int source = CreatePlayer();
            Assert.True(save.Save(source));
            SaveData legacy = save.Load()!;
            legacy.BestiaryKnowledge.Clear();

            Assert.True(bestiary.TryGetZoneReward("CursedWoods", out BestiaryZoneRewardDefinition reward));

            for (int i = 0; i < reward.ArchetypeIds.Count; i++)
            {
                legacy.BestiaryKnowledge[reward.ArchetypeIds[i]] = BestiaryService.Tier3Threshold;
            }

            legacy.UnlockedBestiaryBoonIds.Clear();
            legacy.BestiaryRewardsMigrated = false;

            using BestiaryService migrated = new(_entities, _events);
            SaveService restoredSave = new(_entities, new QuestService(_entities, _events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>()), inventoryService, directory, bestiary: migrated);
            int target = CreatePlayer();
            Assert.True(restoredSave.Apply(target, legacy));
            Assert.True(legacy.BestiaryRewardsMigrated);
            Assert.False(migrated.IsZoneRewardUnlocked("CursedWoods"));
            Assert.Equal(1f, migrated.GetZoneDryLanternDreadMultiplier("CursedWoods"), 4);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void GlobalBestiaryCompletionUnlocksAuthoredEpilogueInJournalLoreTab()
    {
        using BestiaryService bestiary = new(_entities, _events);
        List<BestiaryBoonUnlockedEvent> unlocked = new();
        _events.Subscribe<BestiaryBoonUnlockedEvent>(unlocked.Add);
        CompleteAllZones(bestiary);

        Assert.Equal(bestiary.ZoneRewards.Count, unlocked.Count);
        Assert.True(unlocked[^1].AllZonesComplete);
        Assert.True(bestiary.IsEpilogueUnlocked);

        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        LocalizationService english = LocalizationService.Load(localizationDirectory, "en");
        using JournalOverlay journal = new(localization: english, bestiary: bestiary, entities: _entities);
        journal.Open();
        journal.SetTab(JournalTab.Lore);

        Assert.Equal("bestiary.epilogue", journal.SelectedLoreKey);
        Assert.Equal(english.Get(bestiary.EpilogueTitleKey), journal.SelectedLoreTitle);
        Assert.Equal(english.Get(bestiary.EpilogueTextKey), journal.SelectedLoreBody);
        Assert.True(Regex.Count(journal.SelectedLoreBody, @"[.!?]") >= 2);
    }

    [Fact]
    public void ZoneBoonsStayWithinSanityBoundsAndCoverEveryBestiaryEntry()
    {
        using BestiaryService bestiary = new(_entities, _events);
        Assert.NotEmpty(bestiary.ZoneRewards);
        Assert.Equal(bestiary.Bestiary.Count, CountCoveredArchetypes(bestiary));

        HashSet<string> zones = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> boons = new(StringComparer.OrdinalIgnoreCase);

        foreach (BestiaryZoneRewardDefinition reward in bestiary.ZoneRewards)
        {
            Assert.True(zones.Add(reward.ZoneId), $"Duplicate zone reward '{reward.ZoneId}'.");
            Assert.True(boons.Add(reward.BoonId), $"Duplicate boon '{reward.BoonId}'.");
            Assert.False(string.IsNullOrWhiteSpace(reward.NameKey));
            Assert.False(string.IsNullOrWhiteSpace(reward.DescriptionKey));
            Assert.NotEmpty(reward.ArchetypeIds);
            Assert.InRange(reward.DryLanternDreadMultiplier, BestiaryZoneRewardDefinition.MinBoonMultiplier, BestiaryZoneRewardDefinition.MaxBoonMultiplier);
            Assert.InRange(reward.DreadRiseMultiplier, BestiaryZoneRewardDefinition.MinBoonMultiplier, BestiaryZoneRewardDefinition.MaxBoonMultiplier);
            Assert.InRange(reward.LanternFuelEfficiencyMultiplier, BestiaryZoneRewardDefinition.MinBoonMultiplier, BestiaryZoneRewardDefinition.MaxBoonMultiplier);
            Assert.InRange(reward.LanternDreadDecayMultiplier, BestiaryZoneRewardDefinition.MinBoonMultiplier, BestiaryZoneRewardDefinition.MaxBoonMultiplier);
            Assert.InRange(reward.MonsterDamageMultiplier, BestiaryZoneRewardDefinition.MinBoonMultiplier, BestiaryZoneRewardDefinition.MaxBoonMultiplier);
            Assert.True(
                reward.DryLanternDreadMultiplier != 1f
                || reward.DreadRiseMultiplier != 1f
                || reward.LanternFuelEfficiencyMultiplier != 1f
                || reward.LanternDreadDecayMultiplier != 1f
                || reward.MonsterDamageMultiplier != 1f,
                $"Boon '{reward.BoonId}' has no mechanical effect.");
        }
    }

    [Fact]
    public void ZoneBoonAndEpilogueLocalizationResolveWithTwoSentencesInBothLocales()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        Dictionary<string, string> english = ReadLocalization(Path.Combine(localizationDirectory, "en.json"));
        Dictionary<string, string> polish = ReadLocalization(Path.Combine(localizationDirectory, "pl.json"));
        using BestiaryService bestiary = new(_entities, _events);

        foreach (BestiaryZoneRewardDefinition reward in bestiary.ZoneRewards)
        {
            AssertLocalizedProse(english, reward.NameKey);
            AssertLocalizedProse(english, reward.DescriptionKey);
            AssertLocalizedProse(polish, reward.NameKey);
            AssertLocalizedProse(polish, reward.DescriptionKey);
            Assert.True(Regex.Count(english[reward.DescriptionKey], @"[.!?]") >= 2, $"English boon '{reward.BoonId}' needs 2 sentences.");
            Assert.True(Regex.Count(polish[reward.DescriptionKey], @"[.!?]") >= 2, $"Polish boon '{reward.BoonId}' needs 2 sentences.");
        }

        AssertLocalizedProse(english, bestiary.EpilogueTitleKey);
        AssertLocalizedProse(english, bestiary.EpilogueTextKey);
        AssertLocalizedProse(polish, bestiary.EpilogueTitleKey);
        AssertLocalizedProse(polish, bestiary.EpilogueTextKey);
        Assert.True(Regex.Count(english[bestiary.EpilogueTextKey], @"[.!?]") >= 2);
        Assert.True(Regex.Count(polish[bestiary.EpilogueTextKey], @"[.!?]") >= 2);
        Assert.NotEqual(english[bestiary.EpilogueTextKey], polish[bestiary.EpilogueTextKey]);

        BestiaryDefinition? shepherd = bestiary.GetEntry("VoidShepherd");
        Assert.NotNull(shepherd);
        AssertLocalizedProse(english, shepherd!.LoreTextKey);
        AssertLocalizedProse(polish, shepherd.LoreTextKey);
        AssertLocalizedProse(english, shepherd.LightReactionKey);
        AssertLocalizedProse(polish, shepherd.LightReactionKey);
    }

    [Fact]
    public void CursedWoodsBoonHalvesDryLanternDreadRiseThroughStealthSystem()
    {
        using BestiaryService bestiary = new(_entities, _events);
        int player = CreatePlayer();
        _entities.AddComponent(player, new StealthComponent());
        _entities.AddComponent(player, new ZoneComponent("CursedWoods", ZoneKind.Dark, "g", "w", "a"));
        _entities.GetPool<StatsComponent>().Get(player).LanternFuel = 0f;
        StealthSystem stealth = new(_entities, _input, events: _events, bestiary: bestiary);

        stealth.Update(1f);
        Assert.Equal(StealthSystem.DreadRisePerSecond, _entities.GetPool<StatsComponent>().Get(player).CurrentDread, 3);

        CompleteAllZones(bestiary);
        int boosted = CreatePlayer();
        _entities.AddComponent(boosted, new StealthComponent());
        _entities.AddComponent(boosted, new ZoneComponent("CursedWoods", ZoneKind.Dark, "g", "w", "a"));
        _entities.GetPool<StatsComponent>().Get(boosted).LanternFuel = 0f;

        stealth.Update(1f);
        Assert.Equal(StealthSystem.DreadRisePerSecond * 0.5f, _entities.GetPool<StatsComponent>().Get(boosted).CurrentDread, 3);
    }

    private static int CountCoveredArchetypes(BestiaryService bestiary)
    {
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);

        foreach (BestiaryZoneRewardDefinition reward in bestiary.ZoneRewards)
        {
            foreach (string archetypeId in reward.ArchetypeIds)
            {
                Assert.True(bestiary.Bestiary.ContainsKey(archetypeId), $"Unknown archetype '{archetypeId}' in zone reward '{reward.ZoneId}'.");
                Assert.True(ids.Add(archetypeId), $"Archetype '{archetypeId}' is required by more than one zone reward.");
            }
        }

        return ids.Count;
    }

    private static void CompleteAllZones(BestiaryService bestiary)
    {
        foreach (BestiaryZoneRewardDefinition reward in bestiary.ZoneRewards)
        {
            foreach (string archetypeId in reward.ArchetypeIds)
            {
                bestiary.AddKnowledge(archetypeId, BestiaryService.Tier3Threshold);
            }
        }
    }

    private static void AssertLocalizedProse(Dictionary<string, string> catalogue, string key)
    {
        Assert.True(catalogue.TryGetValue(key, out string? value), $"Missing localization key '{key}'.");
        Assert.False(string.IsNullOrWhiteSpace(value));
    }

    private static void AssertRelicKey(Dictionary<string, string> catalogue, string key)
    {
        Assert.True(catalogue.TryGetValue(key, out string? value), $"Missing localization key '{key}'.");
        Assert.False(string.IsNullOrWhiteSpace(value));
    }

    private static Dictionary<string, string> ReadLocalization(string path)
    {
        Dictionary<string, string>? data = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
        return data ?? throw new InvalidOperationException($"Could not parse '{path}'.");
    }

    private void Step(ActionStateSystem system, Keys keys)
    {
        _source.Keyboard = keys == Keys.None ? new KeyboardState() : new KeyboardState(keys);
        _input.Update();
        system.Update(FrameTime);
    }

    private void Step(MovementSystem system, Keys keys)
    {
        _source.Keyboard = keys == Keys.None ? new KeyboardState() : new KeyboardState(keys);
        _input.Update();
        system.Update(FrameTime);
    }

    private void Step(WorldPropSystem system, Keys keys)
    {
        _source.Keyboard = keys == Keys.None ? new KeyboardState() : new KeyboardState(keys);
        _input.Update();
        system.Update(0f);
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
            CurrentStamina = 100f,
            MaxStamina = 100f,
        });
        _entities.AddComponent(player, new InventoryComponent());
        _entities.AddComponent(player, new EquipmentComponent());
        _entities.AddComponent(player, new SkillComponent());
        return player;
    }

    private int CreateRelicPlayer(string relicId)
    {
        int player = CreatePlayer();
        _entities.GetPool<InventoryComponent>().Get(player).EquippedRelicId = relicId;
        _entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(player, new VelocityComponent(BaseSpeed));
        return player;
    }

    private int CreatePlayerWithZone(ZoneKind kind)
    {
        int player = CreatePlayer();
        _entities.AddComponent(player, new ZoneComponent("Test", kind, "g", "w", "a"));
        return player;
    }

    private int CreateInspectionProp(WorldPropKind kind, Vector2 position, string archetypeId)
    {
        int prop = _entities.CreateEntity();
        _entities.AddComponent(prop, new TransformComponent(position));
        _entities.AddComponent(prop, new WorldPropComponent
        {
            Kind = kind,
            EffectRadius = 72f,
            ArchetypeId = archetypeId,
        });
        return prop;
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
