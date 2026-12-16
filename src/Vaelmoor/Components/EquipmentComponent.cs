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

    /// <summary>Forge upgrade of the main-hand weapon in the <c>0..InventorySlot.MaxUpgradeLevel</c> range (T7.5).</summary>
    public int MainHandUpgradeLevel;

    /// <summary>Flat damage the forge added to the main-hand weapon, already summed over every level (T7.5).</summary>
    public float MainHandDamageBonus;

    /// <summary>Seconds the forge shaved off the main-hand attack windup, already summed over every level (T7.5).</summary>
    public float MainHandWindupReduction;

    /// <summary>Creates an equipment set with every slot free and the baseline recovery.</summary>
    public EquipmentComponent()
    {
        MainHandItemId = string.Empty;
        OffHandItemId = string.Empty;
        ArmorItemId = string.Empty;
        RecoveryMultiplier = 1f;
        MainHandUpgradeLevel = 0;
        MainHandDamageBonus = 0f;
        MainHandWindupReduction = 0f;
    }
}
