namespace Vaelmoor.Components;

/// <summary>
/// Currently equipped gear of an entity (T4.1). Pure data: <see cref="Services.InventoryService"/> writes it when an
/// item is equipped and combat/UI code reads it. An empty identifier means that slot is free; a two-handed
/// weapon (bow or crossbow) occupies the main hand and forces <see cref="OffHandItemId"/> to stay empty.
/// </summary>
public struct EquipmentComponent
{
    /// <summary>Weapon used by melee and ranged attacks, for example <c>RustyBlade</c>.</summary>
    public string MainHandItemId;

    /// <summary>Off-hand item, either a <c>Shield</c> or the <c>Lantern</c>.</summary>
    public string OffHandItemId;

    /// <summary>Worn body armor, for example <c>RaggedCloak</c>.</summary>
    public string ArmorItemId;

    /// <summary>
    /// Recovery multiplier of the equipped main-hand weapon (T6.4); <c>1.0</c> for the baseline. A faster weapon
    /// such as the Blessed Repeater stores a value below one, and <see cref="Systems.ActionStateSystem"/> scales the
    /// player's attack recovery with it.
    /// </summary>
    public float RecoveryMultiplier;

    /// <summary>Creates an equipment set with every slot free and the baseline recovery.</summary>
    public EquipmentComponent()
    {
        MainHandItemId = string.Empty;
        OffHandItemId = string.Empty;
        ArmorItemId = string.Empty;
        RecoveryMultiplier = 1f;
    }
}
