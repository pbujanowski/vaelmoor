namespace Vaelmoor.Components;

/// <summary>
/// Perception data of an enemy (T3.4). Pure data: <see cref="Systems.StealthSystem"/> fills the awareness meter
/// from the vision cone and the hearing radius, and <see cref="Systems.AISystem"/> only lets an agent chase the
/// player once the meter is full.
/// </summary>
public struct DetectionComponent
{
    /// <summary>Default frontal cone threshold: 60 degrees to either side of the facing direction.</summary>
    public const float DefaultVisionAngleDot = 0.5f;

    /// <summary>Awareness is clamped to the <c>0..MaxAwareness</c> range.</summary>
    public const float MaxAwareness = 100f;

    /// <summary>Distance in pixels at which the entity may see the player inside its frontal cone.</summary>
    public float VisionRange;

    /// <summary>Dot product threshold of the vision cone; <c>0.5</c> matches the AGENTS.md frontal cone rule.</summary>
    public float VisionAngleDot;

    /// <summary>Distance in pixels at which the entity may hear the player, before the player's noise scales it.</summary>
    public float HearingRange;

    /// <summary>Current suspicion of the player in the <c>0..MaxAwareness</c> range.</summary>
    public float AwarenessMeter;

    /// <summary>Entity id of the player this entity suspects, or <c>null</c> when nothing is suspected.</summary>
    public int? SuspectedTargetId;

    /// <summary>Creates a fresh, unaware sensor with the given ranges and the default frontal cone.</summary>
    public DetectionComponent(float visionRange, float hearingRange)
    {
        VisionRange = MathF.Max(visionRange, 0f);
        VisionAngleDot = DefaultVisionAngleDot;
        HearingRange = MathF.Max(hearingRange, 0f);
        AwarenessMeter = 0f;
        SuspectedTargetId = null;
    }

    /// <summary>True when the awareness meter is full and the entity may chase the player.</summary>
    public bool IsFullyAware => AwarenessMeter >= MaxAwareness;
}
