namespace Vaelmoor.Components;

/// <summary>One stack of items in an inventory.</summary>
public struct InventorySlot
{
    /// <summary>Highest forge upgrade a weapon stack can reach (T7.5).</summary>
    public const int MaxUpgradeLevel = 3;

    /// <summary>Identifier of the item, for example <c>BeastHide</c>.</summary>
    public string ItemId;

    /// <summary>Number of items in the stack; always positive for an occupied slot.</summary>
    public int Quantity;

    /// <summary>
    /// Forge upgrade of the stack in the <c>0..<see cref="MaxUpgradeLevel"/></c> range (T7.5). Weapons start at
    /// zero and the Quartermaster raises it one step at a time; every other item keeps zero.
    /// </summary>
    public int UpgradeLevel;

    public InventorySlot(string itemId, int quantity)
        : this(itemId, quantity, upgradeLevel: 0)
    {
    }

    public InventorySlot(string itemId, int quantity, int upgradeLevel)
    {
        ItemId = itemId ?? string.Empty;
        Quantity = quantity;
        UpgradeLevel = Math.Clamp(upgradeLevel, 0, MaxUpgradeLevel);
    }
}

/// <summary>
/// Carried items of an entity (T3.5 adds the pickup target, T4.1 extends it with equipment rules).
/// Pure data: <see cref="Systems.LootSystem"/> stacks a collected item into an existing slot or appends a new
/// slot, respecting <see cref="MaxSlots"/>. The list is created with its full capacity, so a pickup inside the
/// slot limit does not allocate while the game is running.
/// </summary>
public sealed class InventoryComponent
{
    /// <summary>Default number of item stacks a player can carry.</summary>
    public const int DefaultMaxSlots = 24;

    /// <summary>Occupied and free slots; only the first <c>Items.Count</c> entries are used.</summary>
    public List<InventorySlot> Items;

    /// <summary>Maximum number of stacks; no item is collected once the inventory is full.</summary>
    public int MaxSlots;

    /// <summary>Coins carried by the entity (T7.5); never negative.</summary>
    public int Gold;

    /// <summary>Equipped cursed relic id (T8.4); empty when none.</summary>
    public string EquippedRelicId;

    public InventoryComponent()
        : this(DefaultMaxSlots)
    {
    }

    public InventoryComponent(int maxSlots)
    {
        MaxSlots = Math.Max(maxSlots, 0);
        Items = new List<InventorySlot>(MaxSlots);
        EquippedRelicId = string.Empty;
    }
}
