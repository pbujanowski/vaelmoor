namespace Vaelmoor.Components;

/// <summary>
/// Combat allegiance of an entity. All non-neutral factions are mutually hostile, so beasts, bandits and
/// monsters fight each other as well as the player (AGENTS.md inter-faction warfare).
/// </summary>
public enum Faction
{
    /// <summary>The player-controlled entity.</summary>
    Player,

    /// <summary>Hostile wildlife, for example dire wolves.</summary>
    HostileBeast,

    /// <summary>Hostile humans, for example bandits.</summary>
    HostileBandit,

    /// <summary>Hostile monsters, for example ghouls.</summary>
    HostileMonster,

    /// <summary>Non-combat NPC that nothing attacks.</summary>
    NeutralNPC,
}

/// <summary>
/// Faction membership and combat awareness of an entity. Pure data; the AI and stealth systems read the
/// faction, while detection (T3.4) owns the awareness flag that enables stealth openers.
/// </summary>
public struct FactionComponent
{
    /// <summary>Allegiance used to decide whether an attack may target this entity.</summary>
    public Faction Faction;

    /// <summary>
    /// True while the entity has not detected the player. An unaware target always takes backstab damage
    /// from melee attacks, regardless of which way it is facing.
    /// </summary>
    public bool IsUnaware;

    public FactionComponent(Faction faction)
        : this(faction, isUnaware: false)
    {
    }

    public FactionComponent(Faction faction, bool isUnaware)
    {
        Faction = faction;
        IsUnaware = isUnaware;
    }

    /// <summary>
    /// True when this faction may damage <paramref name="other"/>. Neutral NPCs never fight and entities
    /// never attack their own faction.
    /// </summary>
    public readonly bool IsHostileTo(Faction other)
    {
        return IsHostile(Faction, other);
    }

    /// <summary>Directional version of <see cref="IsHostileTo(Faction)"/>.</summary>
    public readonly bool IsHostileTo(in FactionComponent other)
    {
        return IsHostile(Faction, other.Faction);
    }

    /// <summary>
    /// Faction matrix shared by melee, ranged and AI targeting. Every non-neutral faction is hostile to
    /// every other non-neutral faction, which enables dynamic Beasts vs Bandits vs Monsters encounters.
    /// </summary>
    public static bool IsHostile(Faction self, Faction other)
    {
        if (self == other)
        {
            return false;
        }

        return self != Faction.NeutralNPC && other != Faction.NeutralNPC;
    }
}
