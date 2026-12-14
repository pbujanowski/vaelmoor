using Vaelmoor.Components;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class InventoryServiceTests
{
    private const string VanguardSword = "VanguardSword";
    private const string StalkerDagger = "StalkerDagger";
    private const string HunterLongbow = "HunterLongbow";
    private const string WitchHunterCrossbow = "WitchHunterCrossbow";
    private const string IronShield = "IronShield";
    private const string TravelShield = "TravelShield";
    private const string Lantern = "Lantern";
    private const string RaggedCloak = "RaggedCloak";
    private const string VanguardCuirass = "VanguardCuirass";
    private const string HealingDraught = "HealingDraught";
    private const string StaminaTonic = "StaminaTonic";
    private const string GraveMoss = "GraveMoss";
    private const string Elixir = "Elixir";
    private const string BanditCoin = "BanditCoin";

    private readonly EntityManager _entities = new();
    private readonly InventoryService _service;

    public InventoryServiceTests()
    {
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase)
        {
            [VanguardSword] = Weapon(VanguardSword, WeaponType.Sword, "Vanguard", 14f),
            [StalkerDagger] = Weapon(StalkerDagger, WeaponType.Dagger, "Stalker", 9f),
            [HunterLongbow] = Weapon(HunterLongbow, WeaponType.Bow, "WitchHunter", 11f),
            [WitchHunterCrossbow] = Weapon(WitchHunterCrossbow, WeaponType.Crossbow, "WitchHunter", 13f),
            [IronShield] = OffHand(IronShield, WeaponType.Shield, "Vanguard", 8f),
            [TravelShield] = OffHand(TravelShield, WeaponType.Shield, string.Empty, 4f),
            [Lantern] = OffHand(Lantern, WeaponType.Lantern, string.Empty, 0f),
            [RaggedCloak] = Armor(RaggedCloak, string.Empty, 2f),
            [VanguardCuirass] = Armor(VanguardCuirass, "Vanguard", 7f),
            [HealingDraught] = Consumable(HealingDraught, restoreHealth: 40f),
            [StaminaTonic] = Consumable(StaminaTonic, restoreStamina: 40f),
            [GraveMoss] = Consumable(GraveMoss, reduceDread: 25f),
            [Elixir] = Consumable(Elixir, restoreHealth: 30f, restoreStamina: 20f, reduceDread: 10f),
            [BanditCoin] = QuestItem(BanditCoin),
        };

        _service = new InventoryService(_entities, items);
    }

    [Fact]
    public void EquipWeaponSetsMainHand()
    {
        int entity = CreateEntity(owned: VanguardSword);

        Assert.True(_service.EquipItem(entity, VanguardSword));
        Assert.Equal(VanguardSword, GetEquipment(entity).MainHandItemId);
    }

    [Fact]
    public void EquipArmorSetsArmorSlot()
    {
        int entity = CreateEntity(owned: RaggedCloak);

        Assert.True(_service.EquipItem(entity, RaggedCloak));
        Assert.Equal(RaggedCloak, GetEquipment(entity).ArmorItemId);
    }

    [Theory]
    [InlineData(IronShield, "Vanguard")]
    [InlineData(Lantern, "Stalker")]
    [InlineData(TravelShield, "WitchHunter")]
    public void EquipOffHandSetsOffHandSlot(string itemId, string classId)
    {
        int entity = CreateEntity(classId, owned: itemId);

        Assert.True(_service.EquipItem(entity, itemId));
        Assert.Equal(itemId, GetEquipment(entity).OffHandItemId);
    }

    [Fact]
    public void EquipUsesTheCanonicalItemIdAndIsCaseInsensitive()
    {
        int entity = CreateEntity(owned: "vanguardsWORD");

        Assert.True(_service.EquipItem(entity, "vAnGuArDsWoRd"));
        Assert.Equal(VanguardSword, GetEquipment(entity).MainHandItemId);
    }

    [Fact]
    public void EquipFailsWhenItemIsNotOwned()
    {
        int entity = CreateEntity();

        Assert.False(_service.EquipItem(entity, VanguardSword));
        Assert.Equal(string.Empty, GetEquipment(entity).MainHandItemId);
    }

    [Fact]
    public void EquipFailsForUnknownItem()
    {
        int entity = CreateEntity();

        Assert.False(_service.EquipItem(entity, "MissingRelic"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EquipFailsForBlankItemId(string itemId)
    {
        int entity = CreateEntity(owned: VanguardSword);

        Assert.False(_service.EquipItem(entity, itemId));
    }

    [Fact]
    public void EquipFailsWhenClassRestrictionDoesNotMatch()
    {
        int entity = CreateEntity("Stalker", owned: VanguardSword);

        Assert.False(_service.EquipItem(entity, VanguardSword));
        Assert.Equal(string.Empty, GetEquipment(entity).MainHandItemId);
    }

    [Fact]
    public void EquipAllowsTheClassNamedByTheRestriction()
    {
        int entity = CreateEntity("WitchHunter", owned: HunterLongbow);

        Assert.True(_service.EquipItem(entity, HunterLongbow));
        Assert.Equal(HunterLongbow, GetEquipment(entity).MainHandItemId);
    }

    [Fact]
    public void EquipAllowsUnrestrictedItemsForEveryClass()
    {
        int entity = CreateEntity("Stalker", owned: Lantern);

        Assert.True(_service.EquipItem(entity, Lantern));
        Assert.Equal(Lantern, GetEquipment(entity).OffHandItemId);
    }

    [Fact]
    public void EquippingTwoHandedWeaponFreesTheOffHand()
    {
        int entity = CreateEntity("WitchHunter", owned: HunterLongbow);
        AddItem(entity, TravelShield, 1);

        Assert.True(_service.EquipItem(entity, TravelShield));
        Assert.True(_service.EquipItem(entity, HunterLongbow));

        EquipmentComponent equipment = GetEquipment(entity);
        Assert.Equal(HunterLongbow, equipment.MainHandItemId);
        Assert.Equal(string.Empty, equipment.OffHandItemId);
    }

    [Fact]
    public void EquippingCrossbowFreesTheOffHand()
    {
        int entity = CreateEntity("WitchHunter", owned: WitchHunterCrossbow);
        AddItem(entity, Lantern, 1);

        Assert.True(_service.EquipItem(entity, Lantern));
        Assert.True(_service.EquipItem(entity, WitchHunterCrossbow));

        EquipmentComponent equipment = GetEquipment(entity);
        Assert.Equal(WitchHunterCrossbow, equipment.MainHandItemId);
        Assert.Equal(string.Empty, equipment.OffHandItemId);
    }

    [Fact]
    public void EquippingOffHandWhileTwoHandedWeaponIsEquippedFails()
    {
        int entity = CreateEntity("WitchHunter", owned: HunterLongbow);
        AddItem(entity, TravelShield, 1);

        Assert.True(_service.EquipItem(entity, HunterLongbow));
        Assert.False(_service.EquipItem(entity, TravelShield));

        EquipmentComponent equipment = GetEquipment(entity);
        Assert.Equal(HunterLongbow, equipment.MainHandItemId);
        Assert.Equal(string.Empty, equipment.OffHandItemId);
    }

    [Fact]
    public void EquippingOneHandedWeaponAfterTwoHandedWeaponIsAllowed()
    {
        int entity = CreateEntity("WitchHunter", owned: HunterLongbow);
        AddItem(entity, VanguardSword, 1);

        Assert.True(_service.EquipItem(entity, HunterLongbow));

        // The class restriction is checked first, so swap the class of the entity for the one-handed sword test.
        SetClass(entity, "Vanguard");

        Assert.True(_service.EquipItem(entity, VanguardSword));
        Assert.Equal(VanguardSword, GetEquipment(entity).MainHandItemId);
    }

    [Theory]
    [InlineData(HealingDraught)]
    [InlineData(BanditCoin)]
    public void EquipFailsForItemsThatDoNotBelongInAnEquipmentSlot(string itemId)
    {
        int entity = CreateEntity(owned: itemId);

        Assert.False(_service.EquipItem(entity, itemId));
    }

    [Fact]
    public void EquipFailsWithoutEquipmentComponent()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, CreateStats("Vanguard"));
        InventoryComponent inventory = new();
        inventory.Items.Add(new InventorySlot(VanguardSword, 1));
        _entities.AddComponent(entity, inventory);

        Assert.False(_service.EquipItem(entity, VanguardSword));
    }

    [Fact]
    public void EquipFailsWithoutInventory()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, CreateStats("Vanguard"));
        _entities.AddComponent(entity, new EquipmentComponent());

        Assert.False(_service.EquipItem(entity, VanguardSword));
    }

    [Fact]
    public void EquipFailsForDestroyedEntity()
    {
        int entity = CreateEntity(owned: VanguardSword);
        _entities.DestroyEntity(entity);

        Assert.False(_service.EquipItem(entity, VanguardSword));
    }

    [Fact]
    public void EquipFailsWhenRestrictedItemHasNoStatsComponent()
    {
        int entity = _entities.CreateEntity();
        InventoryComponent inventory = new();
        inventory.Items.Add(new InventorySlot(VanguardSword, 1));
        _entities.AddComponent(entity, inventory);
        _entities.AddComponent(entity, new EquipmentComponent());

        Assert.False(_service.EquipItem(entity, VanguardSword));
    }

    [Fact]
    public void UseHealthConsumableRestoresAndClampsToMaximum()
    {
        int entity = CreateEntity(health: 80f, owned: HealingDraught);

        Assert.True(_service.UseConsumable(entity, HealingDraught));
        Assert.Equal(100f, GetStats(entity).CurrentHealth);
    }

    [Fact]
    public void UseStaminaConsumableRestoresAndClampsToMaximum()
    {
        int entity = CreateEntity(stamina: 70f, owned: StaminaTonic);

        Assert.True(_service.UseConsumable(entity, StaminaTonic));
        Assert.Equal(80f, GetStats(entity).CurrentStamina);
    }

    [Fact]
    public void UseDreadConsumableReducesDreadAndClampsAtZero()
    {
        int entity = CreateEntity(dread: 10f, owned: GraveMoss);

        Assert.True(_service.UseConsumable(entity, GraveMoss));
        Assert.Equal(0f, GetStats(entity).CurrentDread);
    }

    [Fact]
    public void UseConsumableAppliesEveryEffect()
    {
        int entity = CreateEntity(health: 50f, stamina: 40f, dread: 60f, owned: Elixir);

        Assert.True(_service.UseConsumable(entity, Elixir));

        StatsComponent stats = GetStats(entity);
        Assert.Equal(80f, stats.CurrentHealth);
        Assert.Equal(60f, stats.CurrentStamina);
        Assert.Equal(50f, stats.CurrentDread);
    }

    [Fact]
    public void UseConsumableDecrementsTheStack()
    {
        int entity = CreateEntity(health: 10f);
        AddItem(entity, HealingDraught, 3);

        Assert.True(_service.UseConsumable(entity, HealingDraught));

        InventoryComponent inventory = GetInventory(entity);
        InventorySlot slot = Assert.Single(inventory.Items);
        Assert.Equal(HealingDraught, slot.ItemId);
        Assert.Equal(2, slot.Quantity);
    }

    [Fact]
    public void UseConsumableRemovesTheLastItemOfTheStack()
    {
        int entity = CreateEntity(health: 10f, owned: HealingDraught);

        Assert.True(_service.UseConsumable(entity, HealingDraught));
        Assert.Empty(GetInventory(entity).Items);
    }

    [Fact]
    public void UseConsumableIsCaseInsensitive()
    {
        int entity = CreateEntity(health: 10f, owned: "healingdraught");

        Assert.True(_service.UseConsumable(entity, "HEALINGDRAUGHT"));
        Assert.Equal(50f, GetStats(entity).CurrentHealth);
    }

    [Fact]
    public void UseConsumableFailsWhenNotOwned()
    {
        int entity = CreateEntity(health: 10f);

        Assert.False(_service.UseConsumable(entity, HealingDraught));
        Assert.Equal(10f, GetStats(entity).CurrentHealth);
    }

    [Theory]
    [InlineData(VanguardSword)]
    [InlineData(BanditCoin)]
    public void UseConsumableFailsForNonConsumables(string itemId)
    {
        int entity = CreateEntity(owned: itemId);

        Assert.False(_service.UseConsumable(entity, itemId));
        Assert.Single(GetInventory(entity).Items);
    }

    [Fact]
    public void UseConsumableFailsForUnknownItem()
    {
        int entity = CreateEntity(owned: HealingDraught);

        Assert.False(_service.UseConsumable(entity, "MissingElixir"));
    }

    [Fact]
    public void UseConsumableFailsWithoutStatsComponent()
    {
        int entity = _entities.CreateEntity();
        InventoryComponent inventory = new();
        inventory.Items.Add(new InventorySlot(HealingDraught, 1));
        _entities.AddComponent(entity, inventory);
        _entities.AddComponent(entity, new EquipmentComponent());

        Assert.False(_service.UseConsumable(entity, HealingDraught));
        Assert.Single(inventory.Items);
    }

    [Fact]
    public void UseConsumableFailsWithoutInventory()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, CreateStats("Vanguard"));
        _entities.AddComponent(entity, new EquipmentComponent());

        Assert.False(_service.UseConsumable(entity, HealingDraught));
    }

    [Fact]
    public void UseConsumableFailsForDestroyedEntity()
    {
        int entity = CreateEntity(owned: HealingDraught);
        _entities.DestroyEntity(entity);

        Assert.False(_service.UseConsumable(entity, HealingDraught));
    }

    [Fact]
    public void ConstructorRejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new InventoryService(null!, new Dictionary<string, ItemDefinition>()));
        Assert.Throws<ArgumentNullException>(() => new InventoryService(_entities, null!));
    }

    private static ItemDefinition Weapon(string id, WeaponType weaponType, string requiredClass, float damage)
    {
        return new ItemDefinition
        {
            Id = id,
            NameKey = "item." + id + ".name",
            DescriptionKey = "item." + id + ".description",
            Type = ItemType.Weapon,
            WeaponType = weaponType,
            Damage = damage,
            RequiredClass = requiredClass,
        };
    }

    private static ItemDefinition OffHand(string id, WeaponType weaponType, string requiredClass, float defense)
    {
        return new ItemDefinition
        {
            Id = id,
            NameKey = "item." + id + ".name",
            DescriptionKey = "item." + id + ".description",
            Type = ItemType.OffHand,
            WeaponType = weaponType,
            Defense = defense,
            RequiredClass = requiredClass,
        };
    }

    private static ItemDefinition Armor(string id, string requiredClass, float defense)
    {
        return new ItemDefinition
        {
            Id = id,
            NameKey = "item." + id + ".name",
            DescriptionKey = "item." + id + ".description",
            Type = ItemType.Armor,
            Defense = defense,
            RequiredClass = requiredClass,
        };
    }

    private static ItemDefinition Consumable(
        string id,
        float restoreHealth = 0f,
        float restoreStamina = 0f,
        float reduceDread = 0f)
    {
        return new ItemDefinition
        {
            Id = id,
            NameKey = "item." + id + ".name",
            DescriptionKey = "item." + id + ".description",
            Type = ItemType.Consumable,
            RestoreHealth = restoreHealth,
            RestoreStamina = restoreStamina,
            ReduceDread = reduceDread,
        };
    }

    private static ItemDefinition QuestItem(string id)
    {
        return new ItemDefinition
        {
            Id = id,
            NameKey = "item." + id + ".name",
            DescriptionKey = "item." + id + ".description",
            Type = ItemType.QuestItem,
        };
    }

    private static StatsComponent CreateStats(string classId)
    {
        return new StatsComponent(classId, DefensiveStyle.ParryBlock)
        {
            Level = 1,
            CurrentHealth = 50f,
            MaxHealth = 100f,
            CurrentStamina = 40f,
            MaxStamina = 80f,
            CurrentDread = 60f,
        };
    }

    private int CreateEntity(
        string classId = "Vanguard",
        float health = 50f,
        float stamina = 40f,
        float dread = 60f,
        params string[] owned)
    {
        int entity = _entities.CreateEntity();

        StatsComponent stats = CreateStats(classId);
        stats.CurrentHealth = health;
        stats.CurrentStamina = stamina;
        stats.CurrentDread = dread;

        _entities.AddComponent(entity, stats);
        _entities.AddComponent(entity, new InventoryComponent());
        _entities.AddComponent(entity, new EquipmentComponent());

        for (int i = 0; i < owned.Length; i++)
        {
            AddItem(entity, owned[i], 1);
        }

        return entity;
    }

    private void AddItem(int entity, string itemId, int quantity)
    {
        GetInventory(entity).Items.Add(new InventorySlot(itemId, quantity));
    }

    private void SetClass(int entity, string classId)
    {
        ref StatsComponent stats = ref _entities.GetPool<StatsComponent>().Get(entity);
        stats.ClassId = classId;
    }

    private InventoryComponent GetInventory(int entity)
    {
        return _entities.GetPool<InventoryComponent>().Get(entity);
    }

    private EquipmentComponent GetEquipment(int entity)
    {
        return _entities.GetPool<EquipmentComponent>().Get(entity);
    }

    private StatsComponent GetStats(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity);
    }
}
