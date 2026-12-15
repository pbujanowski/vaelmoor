using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests;

public sealed class LanternEconomyTests
{
    private const float FrameTime = 1f / 60f;

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly StealthSystem _stealth;

    public LanternEconomyTests()
    {
        _input = new InputService(_source);
        _stealth = new StealthSystem(_entities, _input, events: _events);
    }

    [Fact]
    public void LitLanternDrainsFuelOverTime()
    {
        int player = CreatePlayer(lanternFuel: 100f, isLanternLit: true);

        Step(10f);

        float expected = 100f - (StealthSystem.LanternFuelDrainPerSecond * 10f);
        Assert.Equal(expected, StatsOf(player).LanternFuel, 3);
        Assert.True(StealthOf(player).IsLanternLit);
    }

    [Fact]
    public void UnlitLanternDoesNotDrainFuel()
    {
        int player = CreatePlayer(lanternFuel: 100f, isLanternLit: false);

        Step(10f);

        Assert.Equal(100f, StatsOf(player).LanternFuel, 3);
    }

    [Fact]
    public void EmptyFlaskExtinguishesTheLantern()
    {
        int player = CreatePlayer(lanternFuel: 1f, isLanternLit: true);

        Step(1f);

        Assert.Equal(0f, StatsOf(player).LanternFuel, 3);
        Assert.False(StealthOf(player).IsLanternLit);
    }

    [Fact]
    public void FuelDrainDoesNotGoBelowZero()
    {
        int player = CreatePlayer(lanternFuel: 0.5f, isLanternLit: true);

        Step(5f);

        Assert.Equal(0f, StatsOf(player).LanternFuel, 3);
        Assert.False(StealthOf(player).IsLanternLit);
    }

    [Fact]
    public void EmptyFlaskCannotBeLitAgain()
    {
        int player = CreatePlayer(lanternFuel: 0f, isLanternLit: false);

        StepWithKeys(FrameTime, Keys.F);

        Assert.False(StealthOf(player).IsLanternLit);
    }

    [Fact]
    public void LitLanternExtinguishesAfterAboutEightySeconds()
    {
        int player = CreatePlayer(lanternFuel: StatsComponent.MaxLanternFuel, isLanternLit: true);

        Step(82f);
        Assert.True(StealthOf(player).IsLanternLit);
        Assert.True(StatsOf(player).LanternFuel > 0f);

        Step(2f);
        Assert.False(StealthOf(player).IsLanternLit);
        Assert.Equal(0f, StatsOf(player).LanternFuel, 3);
    }

    [Fact]
    public void PressingLanternWithNoOilPublishesANotification()
    {
        List<LanternUnavailableEvent> events = new();
        _events.Subscribe<LanternUnavailableEvent>(events.Add);
        CreatePlayer(lanternFuel: 0f, isLanternLit: false);

        StepWithKeys(FrameTime, Keys.F);

        LanternUnavailableEvent notification = Assert.Single(events);
        Assert.Equal(LanternUnavailableReason.NoOil, notification.Reason);
    }

    [Fact]
    public void BurningOutTheLastOilPublishesANotification()
    {
        List<LanternUnavailableEvent> events = new();
        _events.Subscribe<LanternUnavailableEvent>(events.Add);
        CreatePlayer(lanternFuel: 0.5f, isLanternLit: true);

        Step(1f);

        LanternUnavailableEvent notification = Assert.Single(events);
        Assert.Equal(LanternUnavailableReason.NoOil, notification.Reason);
    }

    [Fact]
    public void RestingAtCampfireRefillsLanternFuelToFull()
    {
        int player = CreatePlayer(lanternFuel: 12f, isLanternLit: false);
        CreateCampfire(new Vector2(0f, 30f));
        CampfireSystem campfire = new(_entities, _events, _input);
        List<CampfireRestedEvent> rests = new();
        _events.Subscribe<CampfireRestedEvent>(rests.Add);

        _source.Keyboard = new KeyboardState(Keys.E);
        _input.Update();
        campfire.Update(0f);
        _source.Keyboard = new KeyboardState();
        _input.Update();

        Assert.Single(rests);
        Assert.Equal(StatsComponent.MaxLanternFuel, StatsOf(player).LanternFuel, 3);
    }

    [Fact]
    public void CampfireRestDoesNotExceedMaxLanternFuel()
    {
        int player = CreatePlayer(lanternFuel: StatsComponent.MaxLanternFuel, isLanternLit: false);
        CreateCampfire(new Vector2(0f, 30f));
        CampfireSystem campfire = new(_entities, _events, _input);

        _source.Keyboard = new KeyboardState(Keys.E);
        _input.Update();
        campfire.Update(0f);
        _source.Keyboard = new KeyboardState();
        _input.Update();

        Assert.Equal(StatsComponent.MaxLanternFuel, StatsOf(player).LanternFuel, 3);
    }

    [Fact]
    public void LanternOilRestoresFiftyFuelAndStacksUpToFive()
    {
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase)
        {
            ["LanternOil"] = new ItemDefinition
            {
                Id = "LanternOil",
                NameKey = "item.lanternOil.name",
                DescriptionKey = "item.lanternOil.description",
                Type = ItemType.Consumable,
                RestoreLanternFuel = 50f,
                MaxStack = 5,
            },
        };
        InventoryService inventory = new(_entities, items);
        int player = CreateInventoryEntity(fuel: 20f, "LanternOil", quantity: 2);

        Assert.True(inventory.UseConsumable(player, "LanternOil"));

        Assert.Equal(70f, StatsOf(player).LanternFuel, 3);
        InventorySlot slot = Assert.Single(InventoryOf(player).Items);
        Assert.Equal(1, slot.Quantity);
    }

    [Fact]
    public void LanternOilClampsAtMaxFuel()
    {
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase)
        {
            ["LanternOil"] = new ItemDefinition
            {
                Id = "LanternOil",
                NameKey = "item.lanternOil.name",
                DescriptionKey = "item.lanternOil.description",
                Type = ItemType.Consumable,
                RestoreLanternFuel = 50f,
                MaxStack = 5,
            },
        };
        InventoryService inventory = new(_entities, items);
        int player = CreateInventoryEntity(fuel: 80f, "LanternOil");

        Assert.True(inventory.UseConsumable(player, "LanternOil"));

        Assert.Equal(StatsComponent.MaxLanternFuel, StatsOf(player).LanternFuel, 3);
    }

    [Fact]
    public void SedativeTinctureReducesDreadWithoutLight()
    {
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase)
        {
            ["SedativeTincture"] = new ItemDefinition
            {
                Id = "SedativeTincture",
                NameKey = "item.sedativeTincture.name",
                DescriptionKey = "item.sedativeTincture.description",
                Type = ItemType.Consumable,
                ReduceDread = 40f,
            },
        };
        InventoryService inventory = new(_entities, items);
        int player = CreateInventoryEntity(fuel: 100f, "SedativeTincture", dread: 70f);

        Assert.False(StealthOf(player).IsLanternLit);
        Assert.True(inventory.UseConsumable(player, "SedativeTincture"));

        Assert.Equal(30f, StatsOf(player).CurrentDread, 3);
        Assert.Empty(InventoryOf(player).Items);
    }

    [Fact]
    public void SedativeTinctureClampsDreadAtZero()
    {
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase)
        {
            ["SedativeTincture"] = new ItemDefinition
            {
                Id = "SedativeTincture",
                NameKey = "item.sedativeTincture.name",
                DescriptionKey = "item.sedativeTincture.description",
                Type = ItemType.Consumable,
                ReduceDread = 40f,
            },
        };
        InventoryService inventory = new(_entities, items);
        int player = CreateInventoryEntity(fuel: 100f, "SedativeTincture", dread: 15f);

        Assert.True(inventory.UseConsumable(player, "SedativeTincture"));

        Assert.Equal(0f, StatsOf(player).CurrentDread, 3);
    }

    [Fact]
    public void WhetstoneGrantsMeleeDamageBonusForThirtySeconds()
    {
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Whetstone"] = new ItemDefinition
            {
                Id = "Whetstone",
                NameKey = "item.whetstone.name",
                DescriptionKey = "item.whetstone.description",
                Type = ItemType.Consumable,
                MeleeDamageBonus = 0.15f,
                BuffDuration = 30f,
            },
        };
        InventoryService inventory = new(_entities, items);
        int player = CreateInventoryEntity(fuel: 100f, "Whetstone");

        Assert.True(inventory.UseConsumable(player, "Whetstone"));

        Assert.Equal(1.15f, StatsOf(player).MeleeDamageMultiplier, 3);
        Assert.Equal(30f, StatsOf(player).MeleeDamageBuffRemaining, 3);
    }

    [Fact]
    public void DreadThresholdBandsMatchTheSpec()
    {
        Assert.Equal(DreadThreshold.Composed, StealthSystem.GetDreadThreshold(0f));
        Assert.Equal(DreadThreshold.Composed, StealthSystem.GetDreadThreshold(49.99f));
        Assert.Equal(DreadThreshold.Rattled, StealthSystem.GetDreadThreshold(50f));
        Assert.Equal(DreadThreshold.Rattled, StealthSystem.GetDreadThreshold(79.99f));
        Assert.Equal(DreadThreshold.Terrified, StealthSystem.GetDreadThreshold(80f));
        Assert.Equal(DreadThreshold.Terrified, StealthSystem.GetDreadThreshold(StatsComponent.MaxDread));
    }

    [Theory]
    [InlineData(49f, 1f)]
    [InlineData(50f, 0.75f)]
    [InlineData(79f, 0.75f)]
    [InlineData(80f, 0.5f)]
    [InlineData(100f, 0.5f)]
    public void DreadBandSetsStaminaRegenMultiplier(float dread, float expectedMultiplier)
    {
        int player = CreatePlayer(lanternFuel: 100f, isLanternLit: false, dread: dread, zoneKind: ZoneKind.Safe);

        Step(FrameTime);

        Assert.Equal(expectedMultiplier, StatsOf(player).StaminaRegenMultiplier, 3);
    }

    [Fact]
    public void RattledDreadSlowsStaminaRecoveryDuringGameplay()
    {
        int player = CreatePlayer(lanternFuel: 100f, isLanternLit: false, dread: 60f, zoneKind: ZoneKind.Safe);
        ActionStateSystem actionStates = new(_entities, _input);

        Step(FrameTime);
        actionStates.Update(1f);

        float expected = StatsOf(player).StaminaRegenRate * StealthSystem.RattledStaminaRegenMultiplier;
        Assert.Equal(expected, StatsOf(player).CurrentStamina, 3);
    }

    [Fact]
    public void TerrifiedDreadHalvesStaminaRecoveryDuringGameplay()
    {
        int player = CreatePlayer(lanternFuel: 100f, isLanternLit: false, dread: 90f, zoneKind: ZoneKind.Safe);
        ActionStateSystem actionStates = new(_entities, _input);

        Step(FrameTime);
        actionStates.Update(1f);

        float expected = StatsOf(player).StaminaRegenRate * StealthSystem.TerrifiedStaminaRegenMultiplier;
        Assert.Equal(expected, StatsOf(player).CurrentStamina, 3);
    }

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(49f, 1f)]
    [InlineData(50f, 1f)]
    [InlineData(79.99f, 1f)]
    [InlineData(80f, 1.15f)]
    [InlineData(100f, 1.15f)]
    public void TerrifiedDreadRaisesIncomingDamage(float dread, float expectedMultiplier)
    {
        Assert.Equal(expectedMultiplier, StealthSystem.GetIncomingDamageMultiplier(dread), 3);
    }

    [Fact]
    public void CrossingFiftyAndEightyDreadPublishesThresholdEvents()
    {
        List<DreadThresholdChangedEvent> events = new();
        _events.Subscribe<DreadThresholdChangedEvent>(events.Add);
        CreatePlayer(lanternFuel: 100f, isLanternLit: false, dread: 49f, zoneKind: ZoneKind.Dark);

        // Dark zone raises Dread by 6 per second: 1/6 s crosses 50, another 5 s crosses 80.
        Step(0.2f);
        Assert.Single(events);
        Assert.Equal(DreadThreshold.Composed, events[0].Previous);
        Assert.Equal(DreadThreshold.Rattled, events[0].Current);

        Step(10f);
        Assert.Equal(2, events.Count);
        Assert.Equal(DreadThreshold.Rattled, events[1].Previous);
        Assert.Equal(DreadThreshold.Terrified, events[1].Current);
    }

    private int CreatePlayer(
        float lanternFuel,
        bool isLanternLit,
        float dread = 0f,
        ZoneKind? zoneKind = null)
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        _entities.AddComponent(player, new VelocityComponent(180f));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new FactionComponent(Faction.Player));
        _entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 0f,
            MaxStamina = 100f,
            StaminaRegenRate = 10f,
            CurrentDread = dread,
            LanternFuel = lanternFuel,
        });
        _entities.AddComponent(player, new StealthComponent(isLanternLit));

        if (zoneKind is ZoneKind kind)
        {
            _entities.AddComponent(player, new ZoneComponent(
                "CursedWoods",
                kind,
                "zone/woods/ground",
                "world/wall",
                "ambient/woods"));
        }

        return player;
    }

    private int CreateInventoryEntity(
        float fuel,
        string itemId,
        int quantity = 1,
        float dread = 0f)
    {
        int entity = CreatePlayer(fuel, isLanternLit: false, dread: dread);
        InventoryComponent inventory = new();
        inventory.Items.Add(new InventorySlot(itemId, quantity));
        _entities.AddComponent(entity, inventory);
        _entities.AddComponent(entity, new EquipmentComponent());
        return entity;
    }

    private void CreateCampfire(Vector2 position)
    {
        int campfire = _entities.CreateEntity();
        _entities.AddComponent(campfire, new TransformComponent(position));
        _entities.AddComponent(campfire, new CampfireComponent(
            "Camp",
            "CursedWoods",
            CampfireComponent.DefaultInteractRange,
            autoSave: false,
            respawnsZoneEnemies: false));
    }

    private void Step(float dt)
    {
        _source.Keyboard = new KeyboardState();
        _input.Update();
        _stealth.Update(dt);
    }

    private void StepWithKeys(float dt, params Keys[] keys)
    {
        _source.Keyboard = new KeyboardState(keys);
        _input.Update();
        _stealth.Update(dt);
    }

    private StatsComponent StatsOf(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity);
    }

    private StealthComponent StealthOf(int entity)
    {
        return _entities.GetPool<StealthComponent>().Get(entity);
    }

    private InventoryComponent InventoryOf(int entity)
    {
        return _entities.GetPool<InventoryComponent>().Get(entity);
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
