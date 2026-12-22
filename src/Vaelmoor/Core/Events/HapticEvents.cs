using Microsoft.Xna.Framework;

namespace Vaelmoor;

/// <summary>
/// Published by <see cref="Systems.DefenseSystem"/> when a hit is parried (T10.10). Haptic feedback subscribes to it
/// instead of being called directly by the defense system.
/// </summary>
public readonly struct ParrySuccessEvent
{
    public ParrySuccessEvent(int defenderId, int attackerId)
    {
        DefenderId = defenderId;
        AttackerId = attackerId;
    }

    /// <summary>Entity that parried the hit.</summary>
    public int DefenderId { get; }

    /// <summary>Entity whose attack was parried.</summary>
    public int AttackerId { get; }
}

/// <summary>
/// Published by combat systems when the player takes damage (T10.10). Haptic feedback subscribes to it instead of
/// being called directly by the combat system.
/// </summary>
public readonly struct PlayerDamagedEvent
{
    public PlayerDamagedEvent(int playerId, float amount, Vector2 hitDirection)
    {
        PlayerId = playerId;
        Amount = amount;
        HitDirection = hitDirection;
    }

    /// <summary>Player entity that took damage.</summary>
    public int PlayerId { get; }

    /// <summary>Damage applied to the player.</summary>
    public float Amount { get; }

    /// <summary>Normalized direction of the hit, from the attacker toward the player.</summary>
    public Vector2 HitDirection { get; }
}

/// <summary>
/// Published by <see cref="Systems.BossSystem"/> when a boss enters a new combat phase (T10.10). Haptic feedback
/// and audio subscribe to it instead of being called directly by the boss system.
/// </summary>
public readonly struct BossPhaseChangedEvent
{
    public BossPhaseChangedEvent(int bossId, int newPhase)
    {
        BossId = bossId;
        NewPhase = newPhase;
    }

    /// <summary>Boss entity whose phase changed.</summary>
    public int BossId { get; }

    /// <summary>Phase the boss just entered.</summary>
    public int NewPhase { get; }
}
