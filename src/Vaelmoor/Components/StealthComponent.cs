namespace Vaelmoor.Components;

/// <summary>
/// Stealth light state of the player (T3.4, T15.6). Pure data: <see cref="Systems.StealthSystem"/> updates the
/// lantern flag and derives <see cref="NoiseLevel"/> and <see cref="VisibilityMultiplier"/> every frame from the
/// lantern state.
/// </summary>
public struct StealthComponent
{
    /// <summary>Visibility multiplier of a lit lantern: the light makes the player twice as easy to see.</summary>
    public const float LanternLitVisibilityMultiplier = 2.0f;

    /// <summary>Visibility multiplier of an unlit lantern: darkness hides most of the player.</summary>
    public const float LanternUnlitVisibilityMultiplier = 0.6f;

    /// <summary>Normalized noise of a standing, stationary player.</summary>
    public const float IdleNoiseLevel = 0.15f;

    /// <summary>Normalized noise of a walking or running player; hearing radii are scaled by this value.</summary>
    public const float MovingNoiseLevel = 1.0f;

    /// <summary>True while the off-hand lantern is lit.</summary>
    public bool IsLanternLit;

    /// <summary>Noise in the <c>0..1</c> range multiplied into the hearing radius of nearby enemies.</summary>
    public float NoiseLevel;

    /// <summary>Visibility multiplier applied to the vision cone of nearby enemies.</summary>
    public float VisibilityMultiplier;

    /// <summary>Seconds left of ShadowVeil invisibility; while positive the player is effectively invisible.</summary>
    public float InvisibilityRemaining;

    /// <summary>Starts with the lantern unlit; an explicit parameterless constructor keeps <c>new StealthComponent()</c> out of the zeroed struct default.</summary>
    public StealthComponent()
        : this(isLanternLit: false)
    {
    }

    /// <summary>Starts with the lantern in the given state.</summary>
    public StealthComponent(bool isLanternLit)
    {
        IsLanternLit = isLanternLit;
        NoiseLevel = IdleNoiseLevel;
        VisibilityMultiplier = isLanternLit
            ? LanternLitVisibilityMultiplier
            : LanternUnlitVisibilityMultiplier;
    }
}
