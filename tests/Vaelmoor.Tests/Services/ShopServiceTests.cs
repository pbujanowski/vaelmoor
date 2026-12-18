using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class ShopServiceTests
{
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items = ItemLoader.LoadItems();
    private readonly IReadOnlyDictionary<string, ShopDefinition> _shops = ShopService.LoadShops();
    private readonly UpgradeCatalog _upgrades = UpgradeCatalog.Load();
    private readonly ShopService _service;

    public ShopServiceTests()
    {
        _service = new ShopService(_entities, _events, _shops, _items, _upgrades);
    }

    private int CreatePlayer(int gold = 0, int maxSlots = 24)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new InventoryComponent(maxSlots) { Gold = gold });
        _entities.AddComponent(entity, new EquipmentComponent());
        return entity;
    }

    private static void AddItem(EntityManager entities, int entity, string itemId, int quantity, int upgradeLevel = 0)
    {
        InventoryComponent inventory = entities.GetPool<InventoryComponent>().Get(entity);
        inventory.Items.Add(new InventorySlot(itemId, quantity, upgradeLevel));
    }

    [Fact]
    public void ConstructorRejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new ShopService(null!, _events, _shops, _items));
        Assert.Throws<ArgumentNullException>(() => new ShopService(_entities, null!, _shops, _items));
        Assert.Throws<ArgumentNullException>(() => new ShopService(_entities, _events, null!, _items));
        Assert.Throws<ArgumentNullException>(() => new ShopService(_entities, _events, _shops, null!));
    }

    [Fact]
    public void TryBuyItemDeductsGoldAndAddsItem()
    {
        int player = CreatePlayer(gold: 100);
        TransactionCompletedEvent? received = null;
        _events.Subscribe<TransactionCompletedEvent>(e => received = e);

        Assert.True(_service.TryBuyItem(player, "quartermaster_shop", "HealingDraught"));
        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        Assert.Equal(65, inventory.Gold);
        Assert.Single(inventory.Items);
        Assert.Equal("HealingDraught", inventory.Items[0].ItemId);
        Assert.Equal(1, inventory.Items[0].Quantity);
        Assert.NotNull(received);
        Assert.Equal(TransactionKind.Buy, received!.Value.Kind);
        Assert.Equal(-35, received.Value.GoldDelta);
    }

    [Fact]
    public void TryBuyItemFailsWhenGoldInsufficient()
    {
        int player = CreatePlayer(gold: 10);
        InventoryComponent before = _entities.GetPool<InventoryComponent>().Get(player);
        int goldBefore = before.Gold;
        int countBefore = before.Items.Count;

        Assert.False(_service.TryBuyItem(player, "quartermaster_shop", "HealingDraught"));
        InventoryComponent after = _entities.GetPool<InventoryComponent>().Get(player);
        Assert.Equal(goldBefore, after.Gold);
        Assert.Equal(countBefore, after.Items.Count);
    }

    [Fact]
    public void TryBuyItemFailsWhenInventoryFull()
    {
        int player = CreatePlayer(gold: 100, maxSlots: 0);
        Assert.False(_service.TryBuyItem(player, "quartermaster_shop", "HealingDraught"));
        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        Assert.Equal(100, inventory.Gold);
        Assert.Empty(inventory.Items);
    }

    [Fact]
    public void TryBuyItemFailsForUnknownShopOrItem()
    {
        int player = CreatePlayer(gold: 100);
        Assert.False(_service.TryBuyItem(player, "missing_shop", "HealingDraught"));
        Assert.False(_service.TryBuyItem(player, "quartermaster_shop", "MissingItem"));
    }

    [Fact]
    public void TrySellItemPaysGoldAndRemovesItem()
    {
        int player = CreatePlayer(gold: 0);
        AddItem(_entities, player, "WolfPelt", 2);
        int sellPrice = _service.GetSellPrice("WolfPelt");
        Assert.True(sellPrice > 0);

        Assert.True(_service.TrySellItem(player, "WolfPelt", 1));
        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        Assert.Equal(sellPrice, inventory.Gold);
        Assert.Single(inventory.Items);
        Assert.Equal(1, inventory.Items[0].Quantity);
    }

    [Fact]
    public void TrySellItemFailsWhenNotEnoughOwned()
    {
        int player = CreatePlayer(gold: 0);
        AddItem(_entities, player, "WolfPelt", 1);
        Assert.False(_service.TrySellItem(player, "WolfPelt", 2));
    }

    [Fact]
    public void TryUpgradeEquippedWeaponConsumesAndIncrements()
    {
        int player = CreatePlayer(gold: 50);
        AddItem(_entities, player, "RustyBlade", 1);
        AddItem(_entities, player, "CorruptedIron", 2);
        ref EquipmentComponent equipment = ref _entities.GetPool<EquipmentComponent>().Get(player);
        equipment.MainHandItemId = "RustyBlade";

        TransactionCompletedEvent? received = null;
        _events.Subscribe<TransactionCompletedEvent>(e => received = e);

        Assert.True(_service.TryUpgradeEquippedWeapon(player));

        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        Assert.Equal(0, inventory.Gold);
        Assert.DoesNotContain(inventory.Items, s => s.ItemId == "CorruptedIron");
        Assert.Equal(1, inventory.Items.First(s => s.ItemId == "RustyBlade").UpgradeLevel);

        EquipmentComponent eq = _entities.GetPool<EquipmentComponent>().Get(player);
        Assert.Equal(1, eq.MainHandUpgradeLevel);
        Assert.Equal(4f, eq.MainHandDamageBonus);
        Assert.Equal(0.02f, eq.MainHandWindupReduction, 5);

        Assert.NotNull(received);
        Assert.Equal(TransactionKind.Upgrade, received!.Value.Kind);
    }

    [Fact]
    public void TryUpgradeEquippedWeaponUpdatesWeaponSlotEvenWhenMaterialsComeFirst()
    {
        int player = CreatePlayer(gold: 50);
        AddItem(_entities, player, "CorruptedIron", 2);
        AddItem(_entities, player, "RustyBlade", 1);
        ref EquipmentComponent equipment = ref _entities.GetPool<EquipmentComponent>().Get(player);
        equipment.MainHandItemId = "RustyBlade";

        Assert.True(_service.TryUpgradeEquippedWeapon(player));

        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        Assert.Single(inventory.Items);
        Assert.Equal("RustyBlade", inventory.Items[0].ItemId);
        Assert.Equal(1, inventory.Items[0].UpgradeLevel);
        Assert.Equal(0, inventory.Gold);
    }

    [Fact]
    public void TryUpgradeEquippedWeaponFailsWithoutMaterialsAndKeepsGold()
    {
        int player = CreatePlayer(gold: 50);
        AddItem(_entities, player, "RustyBlade", 1);
        ref EquipmentComponent equipment = ref _entities.GetPool<EquipmentComponent>().Get(player);
        equipment.MainHandItemId = "RustyBlade";

        Assert.False(_service.TryUpgradeEquippedWeapon(player));

        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        Assert.Equal(50, inventory.Gold);
        Assert.Equal(0, inventory.Items[0].UpgradeLevel);
        Assert.Equal(0, _entities.GetPool<EquipmentComponent>().Get(player).MainHandUpgradeLevel);
    }

    [Fact]
    public void MenuNavigationPressDownAdvancesShopCursorByOne()
    {
        MenuNavigationHelper navigation = default;
        int cursor = 0;

        int step = navigation.ReadVertical(1f, 0.016f);
        cursor += step;

        Assert.Equal(1, step);
        Assert.Equal(1, cursor);
    }

    [Fact]
    public void MenuNavigationHeldDownStaysAtOneBeforeInitialDelay()
    {
        MenuNavigationHelper navigation = default;
        int cursor = 0;

        cursor += navigation.ReadVertical(1f, 0.016f);

        float held = 0f;
        while (held + 0.06f < MenuNavigationHelper.InitialRepeatDelay - 0.0001f)
        {
            cursor += navigation.ReadVertical(1f, 0.06f);
            held += 0.06f;
        }

        Assert.Equal(1, cursor);
    }

    [Fact]
    public void MenuNavigationHeldDownRepeatsEveryRepeatIntervalAfterDelay()
    {
        MenuNavigationHelper navigation = default;
        int cursor = 0;

        cursor += navigation.ReadVertical(1f, 0.016f);
        Assert.Equal(1, cursor);

        // Consume the initial repeat delay (0.35s) in one frame.
        int firstRepeat = navigation.ReadVertical(1f, MenuNavigationHelper.InitialRepeatDelay);
        Assert.Equal(1, firstRepeat);
        cursor += firstRepeat;
        Assert.Equal(2, cursor);

        // Just under RepeatInterval: no step yet.
        Assert.Equal(0, navigation.ReadVertical(1f, MenuNavigationHelper.RepeatInterval * 0.5f));
        Assert.Equal(2, cursor);

        // Remaining RepeatInterval: steps exactly once.
        int nextRepeat = navigation.ReadVertical(1f, MenuNavigationHelper.RepeatInterval * 0.5f);
        Assert.Equal(1, nextRepeat);
        cursor += nextRepeat;
        Assert.Equal(3, cursor);
    }

    [Fact]
    public void MenuNavigationReleaseResetsTimerImmediately()
    {
        MenuNavigationHelper navigation = default;

        Assert.Equal(1, navigation.ReadVertical(1f, 0.016f));
        Assert.Equal(0, navigation.ReadVertical(0f, 0.016f));

        // A new press after release steps immediately, without waiting for the initial delay.
        Assert.Equal(1, navigation.ReadVertical(1f, 0.016f));
    }
}
