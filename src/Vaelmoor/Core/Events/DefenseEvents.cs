using Microsoft.Xna.Framework;
using Vaelmoor.Components;

namespace Vaelmoor;

/// <summary>
/// Published by the combat system when a hit was defended. <see cref="Systems.DefenseSystem"/> spends the block
/// stamina and staggers the attacker on a parry, so the two systems never call each other directly
/// (AGENTS.md event-driven rule).
/// </summary>
public readonly struct HitDefendedEvent
{
    public HitDefendedEvent(int defenderId, int attackerId, DefenseOutcome outcome)
    {
        DefenderId = defenderId;
        AttackerId = attackerId;
        Outcome = outcome;
    }

    /// <summary>Entity that defended the hit.</summary>
    public int DefenderId { get; }

    /// <summary>Entity whose attack was defended.</summary>
    public int AttackerId { get; }

    /// <summary>How the hit was defended.</summary>
    public DefenseOutcome Outcome { get; }
}

/// <summary>Published when a Stalker dashes behind an attacking enemy. SFX and VFX subscribe to it.</summary>
public readonly struct ShadowstepEvent
{
    public ShadowstepEvent(int defenderId, int attackerId, Vector2 position)
    {
        DefenderId = defenderId;
        AttackerId = attackerId;
        Position = position;
    }

    /// <summary>Entity that stepped.</summary>
    public int DefenderId { get; }

    /// <summary>Attacking entity that the step moved behind.</summary>
    public int AttackerId { get; }

    /// <summary>World position that the defender landed on (entity center).</summary>
    public Vector2 Position { get; }
}

/// <summary>
/// Published when a WitchHunter dodge fires the automatic crossbow bolt. The projectile system (T2.5)
/// turns it into a real bolt, so this task never spawns projectiles itself.
/// </summary>
public readonly struct SnapShotFiredEvent
{
    public SnapShotFiredEvent(int shooterId, int targetId, Vector2 direction, float damage, float slowFactor, float slowDuration)
    {
        ShooterId = shooterId;
        TargetId = targetId;
        Direction = direction;
        Damage = damage;
        SlowFactor = slowFactor;
        SlowDuration = slowDuration;
    }

    /// <summary>Entity that fired the bolt.</summary>
    public int ShooterId { get; }

    /// <summary>Nearest enemy in front of the shooter at the moment the bolt left the crossbow.</summary>
    public int TargetId { get; }

    /// <summary>Normalized travel direction of the bolt.</summary>
    public Vector2 Direction { get; }

    /// <summary>Damage of the bolt.</summary>
    public float Damage { get; }

    /// <summary>Movement multiplier applied to a target that the bolt slows, for example <c>0.5</c>.</summary>
    public float SlowFactor { get; }

    /// <summary>Length of the slow in seconds.</summary>
    public float SlowDuration { get; }
}
