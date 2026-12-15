namespace Vaelmoor.Components;

/// <summary>
/// A bow or crossbow in the hands of an entity (T2.5). Pure data: <see cref="Systems.ProjectileSystem"/> spawns
/// one projectile per attack swing from these values. The equipment system (T4.1) fills the same component from
/// <c>items.json</c>, so no system needs to know about equipment.
/// </summary>
public struct RangedWeaponComponent
{
    /// <summary>Placeholder damage of a shot until equipment supplies real weapon damage (T4.1).</summary>
    public const float DefaultDamage = 10f;

    /// <summary>Placeholder travel speed of a shot in pixels per second until equipment supplies it (T4.1).</summary>
    public const float DefaultProjectileSpeed = 420f;

    /// <summary>Placeholder travel range of a shot in pixels until equipment supplies it (T4.1).</summary>
    public const float DefaultMaxRange = 360f;

    /// <summary>Weapon type from the data files: <c>Bow</c> or <c>Crossbow</c>.</summary>
    public string WeaponType;

    /// <summary>Damage of one shot.</summary>
    public float Damage;

    /// <summary>Travel speed of one shot in pixels per second.</summary>
    public float ProjectileSpeed;

    /// <summary>Maximum travel distance of one shot in pixels.</summary>
    public float MaxRange;

    /// <summary>Slow multiplier of one shot: <c>1</c> is no slow, <c>0.5</c> halves the speed.</summary>
    public float SlowEffect;

    /// <summary>Length of the slow in seconds.</summary>
    public float SlowDuration;

    /// <summary>Dread added to a target hit by a shot; <c>0</c> means no Dread (T6.5).</summary>
    public float DreadOnHit;

    /// <summary>
    /// Set by the projectile system once the current active swing fired; cleared when the swing ends, so one
    /// swing fires exactly one projectile.
    /// </summary>
    public bool HasFiredThisSwing;

    public RangedWeaponComponent(string weaponType)
        : this(weaponType, DefaultDamage, DefaultProjectileSpeed, DefaultMaxRange, 1f, 0f)
    {
    }

    public RangedWeaponComponent(string weaponType, float damage, float projectileSpeed, float maxRange)
        : this(weaponType, damage, projectileSpeed, maxRange, 1f, 0f)
    {
    }

    public RangedWeaponComponent(
        string weaponType,
        float damage,
        float projectileSpeed,
        float maxRange,
        float slowEffect,
        float slowDuration,
        float dreadOnHit = 0f)
    {
        WeaponType = weaponType ?? string.Empty;
        Damage = damage;
        ProjectileSpeed = projectileSpeed;
        MaxRange = maxRange;
        SlowEffect = slowEffect;
        SlowDuration = slowDuration;
        DreadOnHit = dreadOnHit;
        HasFiredThisSwing = false;
    }
}
