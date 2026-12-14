using Microsoft.Xna.Framework;

namespace Vaelmoor;

/// <summary>
/// Published by combat systems after damage was applied to a target. Side effects such as floating combat
/// text, XP gain and SFX subscribe to this event instead of being called by the combat system directly
/// (AGENTS.md event-driven rule).
/// </summary>
public readonly struct DamageDealtEvent
{
    public DamageDealtEvent(int sourceId, int targetId, float amount, bool isCrit, Vector2 hitDirection)
    {
        SourceId = sourceId;
        TargetId = targetId;
        Amount = amount;
        IsCrit = isCrit;
        HitDirection = hitDirection;
    }

    /// <summary>Entity that dealt the damage.</summary>
    public int SourceId { get; }

    /// <summary>Entity that received the damage.</summary>
    public int TargetId { get; }

    /// <summary>Damage applied to the target, already scaled by attributes and backstab.</summary>
    public float Amount { get; }

    /// <summary>True for a critical hit. Directional melee backstabs report <see langword="true"/> here.</summary>
    public bool IsCrit { get; }

    /// <summary>Normalized direction of the hit, from the attacker toward the target.</summary>
    public Vector2 HitDirection { get; }
}

/// <summary>
/// Published by the combat system when a melee hit landed on the back of its target (T5.4). Floating combat
/// text and SFX subscribe to it, so <see cref="DamageDealtEvent"/> stays a plain damage report.
/// </summary>
public readonly struct BackstabEvent
{
    public BackstabEvent(int attackerId, int targetId)
    {
        AttackerId = attackerId;
        TargetId = targetId;
    }

    /// <summary>Entity that landed the backstab.</summary>
    public int AttackerId { get; }

    /// <summary>Entity that was hit from behind.</summary>
    public int TargetId { get; }
}

/// <summary>
/// Published when an entity's health reaches zero. Cleanup, loot, quest and XP systems react to it without
/// the combat system knowing about them.
/// </summary>
public readonly struct EntityDiedEvent
{
    public EntityDiedEvent(int entityId, int killerId)
    {
        EntityId = entityId;
        KillerId = killerId;
    }

    /// <summary>Entity whose health reached zero.</summary>
    public int EntityId { get; }

    /// <summary>Entity that dealt the killing blow.</summary>
    public int KillerId { get; }
}
