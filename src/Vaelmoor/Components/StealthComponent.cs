namespace Vaelmoor.Components;

/// <summary>
/// Stealth posture and light state of the player (T3.4). Pure data: <see cref="Systems.StealthSystem"/> toggles
/// the flags and derives <see cref="NoiseLevel"/> and <see cref="VisibilityMultiplier"/> every frame, while
/// <see cref="Systems.MovementSystem"/> reads <see cref="IsCrouching"/> to slow the player down.
/// </summary>
public struct StealthComponent
{
    /// <summary>Movement speed multiplier while crouching: -40% of the base speed.</summary>
    public const float CrouchSpeedMultiplier = 0.6f;

    /// <summary>Visibility multiplier while crouching, which stacks with the lantern state.</summary>
    public const float CrouchVisibilityMultiplier = 0.5f;

    /// <summary>Visibility multiplier of a lit lantern: the light makes the player twice as easy to see.</summary>
    public const float LanternLitVisibilityMultiplier = 2.0f;

    /// <summary>Visibility multiplier of an unlit lantern: darkness hides most of the player.</summary>
    public const float LanternUnlitVisibilityMultiplier = 0.6f;

    /// <summary>Fraction of the normal noise that a crouching player makes.</summary>
    public const float CrouchNoiseMultiplier = 0.5f;

    /// <summary>Normalized noise of a standing, stationary player.</summary>
    public const float IdleNoiseLevel = 0.15f;

    /// <summary>Normalized noise of a walking or running player; hearing radii are scaled by this value.</summary>
    public const float MovingNoiseLevel = 1.0f;

    /// <summary>True while the player moves crouched: slower, quieter and harder to see.</summary>
    public bool IsCrouching;

    /// <summary>True while the off-hand lantern is lit.</summary>
    public bool IsLanternLit;

    /// <summary>Noise in the <c>0..1</c> range multiplied into the hearing radius of nearby enemies.</summary>
    public float NoiseLevel;

    /// <summary>Visibility multiplier applied to the vision cone of nearby enemies.</summary>
    public float VisibilityMultiplier;

    /// <summary>Seconds left of ShadowVeil invisibility; while positive the player is effectively invisible.</summary>
    public float InvisibilityRemaining;

    /// <summary>Starts standing with the lantern unlit; an explicit parameterless constructor keeps <c>new StealthComponent()</c> out of the zeroed struct default.</summary>
    public StealthComponent()
        : this(isLanternLit: false)
    {
    }

    /// <summary>Starts standing with the lantern in the given state.</summary>
    public StealthComponent(bool isLanternLit)
    {
        IsCrouching = false;
        IsLanternLit = isLanternLit;
        NoiseLevel = IdleNoiseLevel;
        VisibilityMultiplier = isLanternLit
            ? LanternLitVisibilityMultiplier
            : LanternUnlitVisibilityMultiplier;
    }
}
