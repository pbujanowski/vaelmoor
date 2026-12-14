namespace Vaelmoor;

/// <summary>
/// Published by <see cref="Systems.LootSystem"/> when a world drop is added to an inventory (T3.5).
/// Quest tracking (T4.3), audio (T5.1) and floating text (T5.4) subscribe to it instead of being called
/// directly, so the pickup system stays decoupled from every side effect (AGENTS.md event-driven rule).
/// </summary>
public readonly struct ItemCollectedEvent
{
    public ItemCollectedEvent(int collectorId, string itemId, int quantity)
    {
        CollectorId = collectorId;
        ItemId = itemId ?? string.Empty;
        Quantity = quantity;
    }

    /// <summary>Entity whose inventory received the item.</summary>
    public int CollectorId { get; }

    /// <summary>Identifier of the collected item, for example <c>BeastHide</c>.</summary>
    public string ItemId { get; }

    /// <summary>Number of items added to the inventory by this pickup.</summary>
    public int Quantity { get; }
}
