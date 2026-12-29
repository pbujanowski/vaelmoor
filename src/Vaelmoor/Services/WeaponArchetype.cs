namespace Vaelmoor.Services;

/// <summary>
/// Resolved attack identity of one weapon (T26.2): phase timings, melee reach and the frontal arc as a cosine
/// threshold. Immutable value type; the runtime resolves it once per swing, so it never allocates.
/// </summary>
public readonly struct WeaponTiming
{
    public WeaponTiming(float windup, float active, float recovery, float reach, float arcDot)
    {
        Windup = windup;
        Active = active;
        Recovery = recovery;
        Reach = reach;
        ArcDot = arcDot;
    }

    /// <summary>Telegraph length of one attack, in seconds.</summary>
    public float Windup { get; }

    /// <summary>Damage window of one attack, in seconds.</summary>
    public float Active { get; }

    /// <summary>Cooldown after the damage window, in seconds.</summary>
    public float Recovery { get; }

    /// <summary>Melee reach in world pixels.</summary>
    public float Reach { get; }

    /// <summary>Cosine threshold of the frontal hit cone; a lower value is a wider arc.</summary>
    public float ArcDot { get; }

    /// <summary>Full attack cycle in seconds: <see cref="Windup"/> + <see cref="Active"/> + <see cref="Recovery"/>.</summary>
    public float CycleSeconds => Windup + Active + Recovery;
}

/// <summary>
/// Per-weapon attack identity (T26.2). A weapon may override <see cref="ItemDefinition.Windup"/>,
/// <see cref="ItemDefinition.Active"/>, <see cref="ItemDefinition.Recovery"/>, <see cref="ItemDefinition.Reach"/>
/// and <see cref="ItemDefinition.Arc"/>; every zero value falls back to the global combat tuning, so weapons
/// without overrides keep the shipped behaviour.
/// </summary>
public static class WeaponArchetype
{
    /// <summary>Highest half-angle a weapon may declare, in degrees.</summary>
    public const float MaxArcDegrees = 179f;

    /// <summary>Lowest half-angle a weapon may declare, in degrees.</summary>
    public const float MinArcDegrees = 1f;

    /// <summary>
    /// Resolves the attack timing of <paramref name="item"/>, falling back to
    /// <paramref name="tuning"/> (or the shipped defaults) for every value the item leaves at zero.
    /// The weapon recovery multiplier scales the recovery in both the override and the fallback path.
    /// </summary>
    public static WeaponTiming Resolve(ItemDefinition? item, CombatTuningConfig? tuning = null)
    {
        CombatTuningConfig config = tuning ?? CombatTuningConfig.Default;

        float windup = item is not null && item.Windup > 0f ? item.Windup : config.Action.AttackWindupDuration;
        float active = item is not null && item.Active > 0f ? item.Active : config.Action.AttackActiveDuration;

        float recoveryBase = item is not null && item.Recovery > 0f
            ? item.Recovery
            : config.Action.AttackRecoveryDuration;
        float recoveryScale = item is not null && item.RecoveryMultiplier > 0f
            ? Math.Clamp(item.RecoveryMultiplier, 0.1f, 1f)
            : 1f;

        float reach = item is not null && item.Reach > 0f ? item.Reach : config.Melee.DefaultWeaponRange;
        float arcDot = item is not null && item.Arc > 0f
            ? ArcToDot(item.Arc)
            : config.Melee.ConeDotThreshold;

        return new WeaponTiming(
            MathF.Max(windup, 0f),
            MathF.Max(active, 0f),
            MathF.Max(recoveryBase * recoveryScale, 0f),
            MathF.Max(reach, 0f),
            Math.Clamp(arcDot, -1f, 1f));
    }

    /// <summary>Converts a half-angle in degrees to the cosine threshold used by the melee cone check.</summary>
    public static float ArcToDot(float degrees)
    {
        float clamped = Math.Clamp(degrees, MinArcDegrees, MaxArcDegrees);
        return MathF.Cos(clamped * (MathF.PI / 180f));
    }
}
