namespace Vaelmoor.Components;

/// <summary>
/// Result of the defensive check that a hit goes through. The combat system reports it in
/// <see cref="HitDefendedEvent"/> and <see cref="Systems.DefenseSystem"/> reacts to it.
/// </summary>
public enum DefenseOutcome
{
    /// <summary>The hit was not defended.</summary>
    None,

    /// <summary>Vanguard block: damage reduced by <see cref="DefenseComponent.BlockedDamageMultiplier"/> at a stamina cost.</summary>
    Blocked,

    /// <summary>Vanguard parry: no damage and no stamina cost; the attacker is staggered.</summary>
    Parried,

    /// <summary>Invulnerability frames from a dodge or a shadowstep: no damage.</summary>
    Evaded,
}

/// <summary>
/// Current defensive state of an entity, written every frame by <see cref="Systems.DefenseSystem"/> and read by
/// the combat system when a hit lands. Pure data: no gameplay rules live here. The timers and the
/// <see cref="DodgePerkApplied"/> bookkeeping belong to the defense system.
/// </summary>
public struct DefenseComponent
{
    /// <summary>Rigid defensive mechanic of the class; kept in sync with <see cref="StatsComponent.DefensiveStyle"/>.</summary>
    public DefensiveStyle Style;

    /// <summary>True while the entity holds Block and is free to defend.</summary>
    public bool BlockHeld;

    /// <summary>True while a block actually reduces damage; only <see cref="DefensiveStyle.ParryBlock"/> blocks.</summary>
    public bool IsBlocking;

    /// <summary>Damage multiplier applied to a blocked frontal hit.</summary>
    public float BlockedDamageMultiplier;

    /// <summary>Seconds left in which an incoming frontal hit is parried instead of blocked; zero when no parry is ready.</summary>
    public float ParryWindowRemaining;

    /// <summary>Seconds left of invulnerability frames; while positive, incoming hits are evaded.</summary>
    public float InvulnerabilityRemaining;

    /// <summary>True once the class dodge perk (shadowstep or snap shot) ran for the running dodge.</summary>
    public bool DodgePerkApplied;

    /// <summary>Creates the state of a class that has not defended yet.</summary>
    public DefenseComponent(DefensiveStyle style)
    {
        this = default;
        Style = style;
    }
}
