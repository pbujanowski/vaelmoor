namespace Vaelmoor.Components;

/// <summary>
/// A lantern thrown to the ground by the WitchHunter's <c>LanternFlare</c> skill (T7.6). Pure data: the
/// stealth system ticks its duration, damages nearby hostile monsters and keeps the owner in the dark
/// until it expires or is retrieved.
/// </summary>
public struct ThrownLanternComponent
{
    /// <summary>Entity that threw the lantern and whose personal light stays disabled while it is on the ground.</summary>
    public int OwnerId;

    /// <summary>Seconds the thrown lantern still burns.</summary>
    public float Remaining;

    /// <summary>Radius of the stationary light and burn zone, in pixels.</summary>
    public float Radius;

    /// <summary>Damage per second applied to nearby <see cref=\"Faction.HostileMonster\"/> entities.</summary>
    public float DamagePerSecond;

    public ThrownLanternComponent(int ownerId, float duration, float radius, float damagePerSecond)
    {
        OwnerId = ownerId;
        Remaining = MathF.Max(duration, 0f);
        Radius = MathF.Max(radius, 0f);
        DamagePerSecond = MathF.Max(damagePerSecond, 0f);
    }
}
