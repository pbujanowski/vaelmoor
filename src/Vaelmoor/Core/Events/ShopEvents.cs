namespace Vaelmoor;

/// <summary>Kind of Quartermaster transaction that completed (T7.5).</summary>
public enum TransactionKind
{
    /// <summary>The player paid gold and received an item.</summary>
    Buy,

    /// <summary>The player handed an item over and received gold.</summary>
    Sell,

    /// <summary>The player paid gold and materials to forge an equipped weapon one level higher.</summary>
    Upgrade,
}

/// <summary>
/// Published by <see cref="Services.ShopService"/> after a successful buy, sell or forge (T7.5). Audio, floating
/// combat text and quest trackers subscribe to it instead of being called by the service (AGENTS.md event-driven rule).
/// </summary>
public readonly struct TransactionCompletedEvent
{
    public TransactionCompletedEvent(
        int playerId,
        string shopId,
        string itemId,
        int quantity,
        int goldDelta,
        TransactionKind kind)
    {
        PlayerId = playerId;
        ShopId = shopId ?? string.Empty;
        ItemId = itemId ?? string.Empty;
        Quantity = quantity;
        GoldDelta = goldDelta;
        Kind = kind;
    }

    /// <summary>Player whose inventory and purse changed.</summary>
    public int PlayerId { get; }

    /// <summary>Shop that handled the transaction; empty for a forge.</summary>
    public string ShopId { get; }

    /// <summary>Item bought, sold or forged.</summary>
    public string ItemId { get; }

    /// <summary>Number of items moved; one for a forge.</summary>
    public int Quantity { get; }

    /// <summary>Gold change: negative when the player paid, positive when the player was paid.</summary>
    public int GoldDelta { get; }

    public TransactionKind Kind { get; }
}

/// <summary>
/// Published by <see cref="Systems.InteractionSystem"/> when the interact key opens a conversation (T7.5). The game
/// and onboarding listen for it, so the interaction system stays independent of the UI.
/// </summary>
public readonly struct NpcInteractedEvent
{
    public NpcInteractedEvent(int playerId, int npcEntityId, string npcId)
    {
        PlayerId = playerId;
        NpcEntityId = npcEntityId;
        NpcId = npcId ?? string.Empty;
    }

    public int PlayerId { get; }

    public int NpcEntityId { get; }

    /// <summary>Data id of the NPC, for example <c>Quartermaster</c>.</summary>
    public string NpcId { get; }
}

/// <summary>
/// Published by <see cref="Systems.InteractionSystem"/> when the player picks the [Trade &amp; Forge] option in a
/// merchant conversation (T14.3). The game listens for it and opens <c>UI.ShopOverlay</c> for this shop id.
/// </summary>
public readonly struct ShopOpenRequestedEvent
{
    public ShopOpenRequestedEvent(int playerId, string npcId, string shopId)
    {
        PlayerId = playerId;
        NpcId = npcId ?? string.Empty;
        ShopId = shopId ?? string.Empty;
    }

    /// <summary>Player who picked the trade option.</summary>
    public int PlayerId { get; }

    /// <summary>Data id of the merchant NPC, for example <c>Quartermaster</c>.</summary>
    public string NpcId { get; }

    /// <summary>Shop id to open, for example <c>quartermaster_shop</c>.</summary>
    public string ShopId { get; }
}
