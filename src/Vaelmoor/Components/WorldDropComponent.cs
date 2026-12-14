namespace Vaelmoor.Components;

/// <summary>
/// One item lying in the world after an enemy died (T3.5). Pure data: <see cref="Systems.LootSystem"/> rolls the
/// drop table, advances <see cref="BobTimer"/> and destroys the entity once a player collects it.
/// The drop is drawn through its <see cref="SpriteComponent"/>, anchored at its center (center-origin rule).
/// </summary>
public struct WorldDropComponent
{
    /// <summary>Radius in pixels in which a player picks the item up without pressing the interact key.</summary>
    public const float DefaultPickupRadius = 24f;

    /// <summary>Interact range as a multiple of <see cref="PickupRadius"/>, for a deliberate pickup of a nearby item.</summary>
    public const float InteractRadiusMultiplier = 2f;

    /// <summary>Identifier of the dropped item, for example <c>BeastHide</c>.</summary>
    public string ItemId;

    /// <summary>Number of items represented by this drop.</summary>
    public int Quantity;

    /// <summary>Distance in pixels at which the item is collected automatically.</summary>
    public float PickupRadius;

    /// <summary>Seconds since the drop spawned; the renderer may use it for the bobbing animation.</summary>
    public float BobTimer;

    /// <summary>Creates a drop with the default pickup radius and a fresh bobbing animation.</summary>
    public WorldDropComponent(string itemId, int quantity)
        : this(itemId, quantity, DefaultPickupRadius, bobTimer: 0f)
    {
    }

    /// <summary>Creates a drop with an explicit pickup radius. Negative values are clamped to zero.</summary>
    public WorldDropComponent(string itemId, int quantity, float pickupRadius, float bobTimer = 0f)
    {
        ItemId = itemId ?? string.Empty;
        Quantity = Math.Max(quantity, 0);
        PickupRadius = MathF.Max(pickupRadius, 0f);
        BobTimer = MathF.Max(bobTimer, 0f);
    }
}
