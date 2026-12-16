namespace Vaelmoor.Components;

/// <summary>
/// Fire Oil burn applied to an enemy hit by a coated weapon (T7.5). Pure data: <see cref="Systems.MeleeCombatSystem"/>
/// refreshes it on a hit and ticks the damage while it lasts, and the combat systems treat a burning target as exposed.
/// </summary>
public struct BurnComponent
{
    /// <summary>Entity that applied the burn, used as the source of the damage events.</summary>
    public int SourceId;

    /// <summary>Seconds the burn still lasts; a new hit refreshes it to the longer of the two values.</summary>
    public float Remaining;

    /// <summary>Damage per second while the burn lasts.</summary>
    public float DamagePerSecond;

    /// <summary>Damage not yet reported, so the floating text gets one event per whole point of burn damage.</summary>
    public float PendingDamage;

    public BurnComponent(int sourceId, float remaining, float damagePerSecond)
    {
        SourceId = sourceId;
        Remaining = MathF.Max(remaining, 0f);
        DamagePerSecond = MathF.Max(damagePerSecond, 0f);
        PendingDamage = 0f;
    }
}
