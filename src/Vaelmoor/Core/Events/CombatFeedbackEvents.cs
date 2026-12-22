using Microsoft.Xna.Framework;

namespace Vaelmoor;

/// <summary>
/// Published when a class dodge enters its active window (T11.2). Audio and other feedback subscribe instead of the
/// action state machine calling them directly.
/// </summary>
public readonly struct DodgeEvent
{
    public DodgeEvent(int entityId, Vector2 position)
    {
        EntityId = entityId;
        Position = position;
    }

    /// <summary>Entity that dodged.</summary>
    public int EntityId { get; }

    /// <summary>World position at the start of the dodge active window.</summary>
    public Vector2 Position { get; }
}

/// <summary>
/// Published when a non-player attacker begins the windup of a telegraphed strike (T11.2). Audio plays the dedicated
/// enemy windup cue from this event.
/// </summary>
public readonly struct EnemyAttackWindupEvent
{
    public EnemyAttackWindupEvent(int entityId, Vector2 position)
    {
        EntityId = entityId;
        Position = position;
    }

    /// <summary>Enemy that started the attack windup.</summary>
    public int EntityId { get; }

    /// <summary>World position of the enemy center when the windup started.</summary>
    public Vector2 Position { get; }
}
