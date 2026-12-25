using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.Integration;

/// <summary>
/// V5 audit suite for Phase 16–18: hitstop timing, world lore notes and the journal lore tab, ritual catalyst
/// resource costs, the Sunken Catacombs shortcut network, the BrazierWick oil economy and forge damage previews.
/// Runs fully headless without a GraphicsDevice.
/// </summary>
#pragma warning disable CA1707 // Type name follows the V5 task spec.
public sealed class Phase16_18AuditTests
#pragma warning restore CA1707
{
    private const float FrameTime = 1f / 60f;
    private static readonly string _localizationDirectory =
        Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");

    [Fact]
    public void HitstopTimerTriggersForTheLongestRequestAndCountsDownToIdle()
    {
        HitstopTimer timer = new();
        Assert.False(timer.IsActive);

        timer.Trigger(0.05f);
        Assert.True(timer.IsActive);
        Assert.Equal(0.05f, timer.RemainingSeconds, 3);

        // A shorter request never cuts an active freeze short.
        timer.Trigger(0.02f);
        Assert.Equal(0.05f, timer.RemainingSeconds, 3);

        timer.Update(0.02f);
        Assert.True(timer.IsActive);
        Assert.Equal(0.03f, timer.RemainingSeconds, 3);

        timer.Update(0.5f);
        Assert.False(timer.IsActive);
        Assert.Equal(0f, timer.RemainingSeconds, 3);

        timer.Trigger(0.1f);
        timer.Reset();
        Assert.False(timer.IsActive);
    }

    [Fact]
    public void CatalystsSpendLanternFuelDreadAndHealthAndRefuseUnaffordableCasts()
    {
        List<string> warnings = new();
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(warnings.Add);
        Assert.Empty(warnings);
        Assert.Equal(CatalystResource.LanternFuel, items["CinderCenser"].CatalystResource);
        Assert.Equal(CatalystResource.Dread, items["VoidIdol"].CatalystResource);
        Assert.Equal(CatalystResource.Health, items["BloodChalice"].CatalystResource);

        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        PlayerAbilitySystem abilities = new(entities, input, items, events);

        int player = CreatePlayer(entities, Vector2.Zero, health: 100f, lanternFuel: 100f, dread: 10f);
        int target = CreateEnemy(entities, new Vector2(30f, 0f), health: 50f);

        // CinderCenser burns LanternFuel and ignites the target in the facing cone.
        Assert.True(abilities.TryCast(player, items["CinderCenser"]));
        Assert.Equal(85f, StatsOf(entities, player).LanternFuel, 3);
        Assert.Equal(42f, StatsOf(entities, target).CurrentHealth, 3);
        Assert.True(entities.HasComponent<BurnComponent>(target));

        // VoidIdol adds Dread to the caster instead of spending it.
        Assert.True(abilities.TryCast(player, items["VoidIdol"]));
        Assert.Equal(28f, StatsOf(entities, player).CurrentDread, 3);

        // BloodChalice pays with health and deals heavy damage in the narrow spine.
        Assert.True(abilities.TryCast(player, items["BloodChalice"]));
        Assert.Equal(86f, StatsOf(entities, player).CurrentHealth, 3);
        Assert.Equal(18f, StatsOf(entities, target).CurrentHealth, 3);

        // No oil, nearly empty flask: the censer refuses and spends nothing.
        ref StatsComponent stats = ref entities.GetPool<StatsComponent>().Get(player);
        stats.LanternFuel = 0f;
        Assert.False(abilities.TryCast(player, items["CinderCenser"]));
        Assert.Equal(0f, StatsOf(entities, player).LanternFuel, 3);

        // The blood cost never kills the caster, and a refused cast spends nothing.
        stats.CurrentHealth = items["BloodChalice"].CatalystCost;
        Assert.False(abilities.TryCast(player, items["BloodChalice"]));
        Assert.Equal(items["BloodChalice"].CatalystCost, StatsOf(entities, player).CurrentHealth, 3);
    }

    [Fact]
    public void BrazierWickCutsLanternOilBurnByTwentyPercentWithoutAllocating()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        StealthSystem stealth = new(entities, input, events: events);

        int wickBearer = CreateLanternPlayer(entities, lanternFuel: 100f, carriesWick: true);
        int plainWalker = CreateLanternPlayer(entities, lanternFuel: 100f, carriesWick: false);

        for (int i = 0; i < 10; i++)
        {
            stealth.Update(FrameTime);
        }

        float burned = StealthSystem.LanternFuelDrainPerSecond * FrameTime * 10f;
        Assert.Equal(100f - (burned * StealthSystem.BrazierWickDrainMultiplier), StatsOf(entities, wickBearer).LanternFuel, 3);
        Assert.Equal(100f - burned, StatsOf(entities, plainWalker).LanternFuel, 3);
        Assert.Equal(0.8f, StealthSystem.BrazierWickDrainMultiplier, 3);

        // Steady-state lantern drain with the inventory scan stays allocation-free.
        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 120; i++)
        {
            stealth.Update(FrameTime);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void AllSixLoreNotesAppearInTheJournalLoreTabOnceDiscovered()
    {
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();
        List<string> loreKeys = new();

        foreach (ZoneDefinition zone in zones.Values)
        {
            for (int i = 0; i < zone.Props.Count; i++)
            {
                ZonePropDefinition prop = zone.Props[i];

                if (prop.Kind == WorldPropKind.LoreTablet && !string.IsNullOrWhiteSpace(prop.LoreKey))
                {
                    loreKeys.Add(prop.LoreKey);
                }
            }
        }

        Assert.Equal(6, loreKeys.Count);

        LocalizationService english = LocalizationService.Load(_localizationDirectory, "en");
        LocalizationService polish = LocalizationService.Load(_localizationDirectory, "pl");

        foreach (string key in loreKeys)
        {
            Assert.False(string.IsNullOrWhiteSpace(english.Get(key + ".title")));
            Assert.False(string.IsNullOrWhiteSpace(english.Get(key + ".body")));
            Assert.False(string.IsNullOrWhiteSpace(polish.Get(key + ".title")));
            Assert.False(string.IsNullOrWhiteSpace(polish.Get(key + ".body")));
            Assert.DoesNotContain('—', polish.Get(key + ".title"));
            Assert.DoesNotContain('—', polish.Get(key + ".body"));
        }

        EntityManager entities = new();
        EventBus events = new();
        BestiaryService bestiary = new(entities, events);

        for (int i = 0; i < loreKeys.Count; i++)
        {
            bestiary.AddKnowledge(loreKeys[i], 1);
        }

        using JournalOverlay journal = new(localization: english, zones: zones, bestiary: bestiary, entities: entities);
        journal.Open();
        journal.SetTab(JournalTab.Lore);

        Assert.Equal(loreKeys.Count, journal.LoreCount);
        Assert.Contains(journal.SelectedLoreKey, loreKeys);
        Assert.False(string.IsNullOrWhiteSpace(journal.SelectedLoreTitle));
        Assert.False(string.IsNullOrWhiteSpace(journal.SelectedLoreBody));
    }

    [Fact]
    public void SunkenCatacombsShortcutNetworkConnectsCampWoodsAndTheCrypt()
    {
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();
        ZoneDefinition camp = zones["VaelmoorCamp"];
        ZoneDefinition woods = zones["CursedWoods"];
        ZoneDefinition catacombs = zones["SunkenCatacombs"];

        Assert.Contains(camp.Portals, portal => portal.TargetZoneId == "SunkenCatacombs");
        Assert.Contains(woods.Portals, portal => portal.TargetZoneId == "SunkenCatacombs");
        Assert.Contains(catacombs.Portals, portal => portal.TargetZoneId == "VaelmoorCamp");
        Assert.Contains(catacombs.Portals, portal => portal.TargetZoneId == "CursedWoods");

        Assert.True(catacombs.IsSubterranean);
        Assert.False(camp.IsSubterranean);
        Assert.False(woods.IsSubterranean);
        Assert.True(catacombs.AmbientDarkness >= 0.8f);
        Assert.Equal("CryptWarden", catacombs.BossEnemyId);

        Assert.Contains(camp.Props, prop => prop.Kind == WorldPropKind.OneWayGate && prop.ShortcutId == "SunkenCatacombsGate");
        Assert.Contains(catacombs.Props, prop => prop.Kind == WorldPropKind.OneWayGate && prop.ShortcutId == "SunkenCatacombsGate");

        // Every shortcut landing tile names an entry point the target zone actually declares.
        foreach (ZoneDefinition zone in zones.Values)
        {
            for (int i = 0; i < zone.Portals.Count; i++)
            {
                ZonePortalDefinition portal = zone.Portals[i];
                Assert.True(zones.ContainsKey(portal.TargetZoneId), $"{zone.Id} links to unknown zone '{portal.TargetZoneId}'.");
                Assert.True(
                    zones[portal.TargetZoneId].EntryPoints.ContainsKey(portal.TargetEntryTag),
                    $"{zone.Id} links to missing entry '{portal.TargetEntryTag}' in {portal.TargetZoneId}.");
            }
        }

        Assert.True(woods.EntryPoints.ContainsKey("from_catacombs"));
        Assert.True(camp.EntryPoints.ContainsKey("from_catacombs"));
    }

    [Fact]
    public void ForgePreviewReportsAPositiveDamageDeltaOnTheEquippedWeapon()
    {
        EntityManager entities = new();
        EventBus events = new();
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();
        IReadOnlyDictionary<string, ShopDefinition> shops = ShopService.LoadShops();
        UpgradeCatalog upgrades = UpgradeCatalog.Load();
        ShopService shop = new(entities, events, shops, items, upgrades);

        int player = entities.CreateEntity();
        entities.AddComponent(player, new InventoryComponent());
        entities.AddComponent(player, new EquipmentComponent { MainHandItemId = "RustyBlade" });

        Assert.True(shop.TryGetForgePreview(player, out float currentDamage, out float nextDamage, out string weaponItemId));
        Assert.Equal("RustyBlade", weaponItemId);
        Assert.True(currentDamage > 0f);
        Assert.True(nextDamage > currentDamage);

        // A player without an equipped weapon has no forge preview at all.
        int emptyHanded = entities.CreateEntity();
        entities.AddComponent(emptyHanded, new InventoryComponent());
        entities.AddComponent(emptyHanded, new EquipmentComponent());
        Assert.False(shop.TryGetForgePreview(emptyHanded, out _, out _));
    }

    private static int CreatePlayer(EntityManager entities, Vector2 position, float health, float lanternFuel, float dread)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(position, Vector2.UnitX));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = health,
            MaxHealth = health,
            CurrentStamina = 100f,
            MaxStamina = 100f,
            LanternFuel = lanternFuel,
            CurrentDread = dread,
        });
        return player;
    }

    private static int CreateEnemy(EntityManager entities, Vector2 position, float health)
    {
        int enemy = entities.CreateEntity();
        entities.AddComponent(enemy, new TransformComponent(position, -Vector2.UnitX));
        entities.AddComponent(enemy, new FactionComponent(Faction.HostileMonster));
        entities.AddComponent(enemy, new StatsComponent("SwampLurker", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = health,
            MaxHealth = health,
        });
        return enemy;
    }

    private static int CreateLanternPlayer(EntityManager entities, float lanternFuel, bool carriesWick)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
            LanternFuel = lanternFuel,
        });
        entities.AddComponent(player, new StealthComponent(isLanternLit: true));

        InventoryComponent inventory = new();

        if (carriesWick)
        {
            inventory.Items.Add(new InventorySlot(StealthSystem.BrazierWickItemId, 1));
        }

        entities.AddComponent(player, inventory);
        return player;
    }

    private static StatsComponent StatsOf(EntityManager entities, int entity)
    {
        return entities.GetPool<StatsComponent>().Get(entity);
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
