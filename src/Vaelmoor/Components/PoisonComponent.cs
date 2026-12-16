namespace Vaelmoor.Components;

/// <summary>
/// Poison damage over time inflicted by the Stalker's <c>VenomEdge</c> skill on a backstab (T7.6). Pure data:
/// <see cref="Systems.MeleeCombatSystem"/> refreshes it on a hit and ticks the damage while it lasts.
/// </summary>
public struct PoisonComponent
{
    /// <summary>Entity that applied the poison, used as the source of the damage events.</summary>
    public int SourceId;

    /// <summary>Seconds the poison still lasts.</summary>
    public float Remaining;

    /// <summary>Damage per second while the poison lasts.</summary>
    public float DamagePerSecond;

    /// <summary>Damage not yet reported, so floating text gets one event per whole point.</summary>
    public float PendingDamage;

    public PoisonComponent(int sourceId, float remaining, float damagePerSecond)
    {
        SourceId = sourceId;
        Remaining = MathF.Max(remaining, 0f);
        DamagePerSecond = MathF.Max(damagePerSecond, 0f);
        PendingDamage = 0f;
    }
}
