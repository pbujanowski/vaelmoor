namespace Vaelmoor.Components;

/// <summary>
/// Psychological horror state of the player (T7.4). <see cref="Systems.DreadHallucinationSystem"/> derives
/// <see cref="Intensity"/> from <see cref="StatsComponent.CurrentDread"/>, runs the two countdown timers and
/// publishes phantom cues; <see cref="RandomState"/> is a deterministic xorshift32 seed, so the same seed and
/// frame sequence always produce the same hallucinations. Pure data: no gameplay rules live here.
/// </summary>
public struct HallucinationComponent
{
    /// <summary>Seed used when a caller supplies <c>0</c>, because the xorshift32 state must never stay zero.</summary>
    public const uint DefaultSeed = 0x5EED7A11u;

    /// <summary>Deterministic xorshift32 state of the player, advanced only by the hallucination system.</summary>
    public uint RandomState;

    /// <summary>
    /// Hallucination strength in the <c>0..1</c> range: <c>0</c> at <see cref="Systems.DreadHallucinationSystem.HallucinationDreadThreshold"/>
    /// and <c>1</c> at <see cref="StatsComponent.MaxDread"/>.
    /// </summary>
    public float Intensity;

    /// <summary>Seconds until the next phantom sound; the system reloads it after every cue.</summary>
    public float PhantomSoundTimer;

    /// <summary>Seconds until the next shadow stalker may spawn; the system reloads it after every attempt.</summary>
    public float StalkerSpawnTimer;

    /// <summary>Seconds until the next authored variant may spawn (T26.3).</summary>
    public float VariantSpawnTimer;

    /// <summary>True while the player is in the Terrified Dread band of a dark zone and may hallucinate.</summary>
    public bool IsHallucinating;

    /// <summary>Starts an episode-ready component with a deterministic random state.</summary>
    public HallucinationComponent(uint seed)
    {
        RandomState = seed == 0u ? DefaultSeed : seed;
        Intensity = 0f;
        PhantomSoundTimer = 0f;
        StalkerSpawnTimer = 0f;
        VariantSpawnTimer = 0f;
        IsHallucinating = false;
    }
}
