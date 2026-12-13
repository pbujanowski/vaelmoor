namespace Vaelmoor.Components;

/// <summary>
/// Active movement slow on an entity (T2.5). <see cref="Systems.ProjectileSystem"/> writes it when a slowing
/// projectile hits, and restores <see cref="VelocityComponent.BaseSpeed"/> when <see cref="RemainingSeconds"/>
/// runs out. Pure data.
/// </summary>
public struct SlowComponent
{
    /// <summary>Base speed before the slow, restored when the slow expires.</summary>
    public float OriginalBaseSpeed;

    /// <summary>Movement multiplier of the slow: <c>0.5</c> halves the speed.</summary>
    public float SpeedMultiplier;

    /// <summary>Seconds left before the slow expires.</summary>
    public float RemainingSeconds;

    public SlowComponent(float originalBaseSpeed, float speedMultiplier, float remainingSeconds)
    {
        OriginalBaseSpeed = originalBaseSpeed;
        SpeedMultiplier = speedMultiplier;
        RemainingSeconds = remainingSeconds;
    }
}
