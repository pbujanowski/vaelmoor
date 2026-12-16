using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>
/// One projectile in flight (T2.5). Pure data: <see cref="Systems.ProjectileSystem"/> spawns, moves and resolves it.
/// The projectile entity has a <see cref="ColliderComponent"/> and no <see cref="VelocityComponent"/>, so only the
/// projectile system moves it and no other system integrates it a second time.
/// </summary>
public struct ProjectileComponent
{
    /// <summary>Entity that fired the projectile; it never hits its own owner.</summary>
    public int OwnerId;

    /// <summary>Allegiance of the owner. Only entities that are hostile to this faction can be hit.</summary>
    public Faction OwnerFaction;

    /// <summary>Normalized travel direction, from the owner toward the target or the exact facing.</summary>
    public Vector2 Direction;

    /// <summary>Travel speed in pixels per second.</summary>
    public float Speed;

    /// <summary>Damage applied to the first hostile entity that the projectile hits.</summary>
    public float Damage;

    /// <summary>
    /// Movement multiplier applied to a hit target: <c>1</c> leaves the speed unchanged, <c>0.5</c> halves it.
    /// No slow is applied when the value is outside the <c>0..1</c> range.
    /// </summary>
    public float SlowEffect;

    /// <summary>Maximum travel distance in pixels. The projectile is destroyed once it covers it.</summary>
    public float MaxRange;

    /// <summary>Distance covered so far, in pixels.</summary>
    public float DistanceTraveled;

    /// <summary>Length of the slow in seconds; the slow is skipped when it is zero.</summary>
    public float SlowDuration;

    /// <summary>Dread added to the first target hit; <c>0</c> means no Dread (T6.5).</summary>
    public float DreadOnHit;

    /// <summary>True for bolts fired by the WitchHunter snap shot dodge; these may root the target (T7.6).</summary>
    public bool IsSnapShot;

    /// <summary>True for a fire projectile such as an ignited lantern throw; it detonates oil barrels (T8.1).</summary>
    public bool IsFire;

    public ProjectileComponent(
        int ownerId,
        Faction ownerFaction,
        Vector2 direction,
        float speed,
        float damage,
        float slowEffect,
        float maxRange)
        : this(ownerId, ownerFaction, direction, speed, damage, slowEffect, maxRange, 0f)
    {
    }

    public ProjectileComponent(
        int ownerId,
        Faction ownerFaction,
        Vector2 direction,
        float speed,
        float damage,
        float slowEffect,
        float maxRange,
        float slowDuration,
        float dreadOnHit = 0f,
        bool isSnapShot = false,
        bool isFire = false)
    {
        OwnerId = ownerId;
        OwnerFaction = ownerFaction;
        Direction = direction;
        Speed = speed;
        Damage = damage;
        SlowEffect = slowEffect;
        MaxRange = maxRange;
        DistanceTraveled = 0f;
        SlowDuration = slowDuration;
        DreadOnHit = dreadOnHit;
        IsSnapShot = isSnapShot;
        IsFire = isFire;
    }
}
