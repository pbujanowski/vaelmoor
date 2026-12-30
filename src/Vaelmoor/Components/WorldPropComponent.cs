using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>Kind of interactive world prop decoded from a zone layout or <c>zones.json</c> (T8.1).</summary>
public enum WorldPropKind
{
    /// <summary>Hidden light-revealed trap that snaps shut on the first body that steps on it.</summary>
    BearTrap,

    /// <summary>Solid barrel that explodes into a burning oil patch when struck with light or fire.</summary>
    OilBarrel,

    /// <summary>Solid shortcut gate that opens permanently from the reverse side.</summary>
    OneWayGate,

    /// <summary>Readable lore tablet.</summary>
    LoreTablet,

    /// <summary>Corpse clue that awards bestiary knowledge when inspected.</summary>
    CorpseClue,

    /// <summary>Lore altar that awards bestiary knowledge when inspected.</summary>
    LoreAltar,

    /// <summary>Solid merchant stall workstation of the Quartermaster (T15.4).</summary>
    MerchantStall,

    /// <summary>Solid alchemy table workstation of the Moss Witch (T15.4).</summary>
    AlchemyTable,

    /// <summary>Solid guard post workstation of the Warden (T15.4).</summary>
    GuardPost,

    /// <summary>Ashen brazier that starts the Trial of Ash boss rush in camp (T21.3).</summary>
    TrialBrazier,

    /// <summary>Wayside shrine with one-shot authored bargains, drawn with the lore altar prop (T26.4).</summary>
    Shrine,

    /// <summary>Sparring post that opens the reward-suppressed camp training waves (T26.6).</summary>
    TrainingPost,
}

/// <summary>
/// State of one interactive world prop (T8.1). Pure data: <see cref="Systems.WorldPropSystem"/> owns the
/// visibility, trigger, explosion and unlocking rules.
/// </summary>
public struct WorldPropComponent
{
    /// <summary>What the prop does.</summary>
    public WorldPropKind Kind;

    /// <summary>True after a trap snapped shut or a barrel exploded.</summary>
    public bool IsTriggered;

    /// <summary>True while a one-way gate is unlocked and its collider is passable.</summary>
    public bool IsOpen;

    /// <summary>True when the prop stays almost invisible until the player's lit lantern reaches it.</summary>
    public bool RequiresLightToSpot;

    /// <summary>Trigger, interaction or explosion radius in pixels.</summary>
    public float EffectRadius;

    /// <summary>Localization key of the readable text of a <see cref="WorldPropKind.LoreTablet"/>.</summary>
    public string LoreKey;

    /// <summary>Bestiary archetype this prop teaches when inspected.</summary>
    public string ArchetypeId;

    /// <summary>Stable id of a one-way shortcut, used as the save key in <c>SaveData.UnlockedShortcuts</c>.</summary>
    public string PropId;

    /// <summary>Normalized direction from a one-way gate toward its permanently blocked side.</summary>
    public Vector2 LockedSide;
}

/// <summary>
/// Temporary burning oil hazard left after an oil barrel explodes (T8.1). Pure data:
/// <see cref="Systems.WorldPropSystem"/> ticks the duration and applies the fire damage to entities inside the radius.
/// </summary>
public struct BurningOilComponent
{
    /// <summary>Entity that caused the explosion, used as the source of the damage events.</summary>
    public int SourceId;

    /// <summary>Seconds the fire still burns.</summary>
    public float Remaining;

    /// <summary>Radius of the burning patch in pixels.</summary>
    public float Radius;

    /// <summary>Fire damage per second to every entity inside <see cref="Radius"/>.</summary>
    public float DamagePerSecond;

    /// <summary>Damage not yet reported, so floating text gets one event per whole point of fire damage.</summary>
    public float PendingDamage;

    public BurningOilComponent(int sourceId, float remaining, float radius, float damagePerSecond)
    {
        SourceId = sourceId;
        Remaining = MathF.Max(remaining, 0f);
        Radius = MathF.Max(radius, 0f);
        DamagePerSecond = MathF.Max(damagePerSecond, 0f);
        PendingDamage = 0f;
    }
}
