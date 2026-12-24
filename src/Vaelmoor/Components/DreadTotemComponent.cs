namespace Vaelmoor.Components;

/// <summary>
/// Marks a destructible Dread Totem summoned by a CultistAcolyte incantation (T17.1). Pure data: the stealth
/// system reads the aura to add Dread while the player stands inside it, and combat destroys the totem through
/// its <see cref="StatsComponent"/> health.
/// </summary>
public struct DreadTotemComponent
{
    /// <summary>Radius in pixels of the Dread aura.</summary>
    public float AuraRadius;

    /// <summary>Dread added per second while the player stands inside <see cref="AuraRadius"/>.</summary>
    public float DreadPerSecond;

    public DreadTotemComponent(float auraRadius, float dreadPerSecond)
    {
        AuraRadius = auraRadius;
        DreadPerSecond = dreadPerSecond;
    }
}
