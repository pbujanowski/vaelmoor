namespace Vaelmoor.Components;

/// <summary>
/// Pure data describing a multi-phase boss encounter. Carried by boss entities such as
/// <c>TheMireSovereign</c>; the <see cref="Systems.BossSystem"/> advances its phase and lantern
/// exposure timers. Contains no gameplay logic (AGENTS.md rule).
/// </summary>
public struct BossComponent
{
    /// <summary>Localization key of the boss name, for example <c>boss.mire_sovereign.name</c>.</summary>
    public string BossNameKey;

    /// <summary>Current encounter phase: 1 or 2.</summary>
    public int CurrentPhase;

    /// <summary>Health fraction at which the boss transitions to phase 2.</summary>
    public float Phase2Threshold;

    /// <summary>Seconds until the next boss ability fires.</summary>
    public float AbilityCooldown;

    /// <summary>Continuous seconds the boss has been illuminated by a lit lantern.</summary>
    public float LightExposureTimer;

    /// <summary>True while the boss weak point is exposed, stripping Abyssal Carapace and enabling the lantern bonus.</summary>
    public bool IsWeakPointExposed;

    /// <summary>Seconds remaining of the weak-point window.</summary>
    public float WeakPointTimer;

    /// <summary>Seconds remaining of the snuffing roar windup, or zero when idle.</summary>
    public float RoarTimer;

    /// <summary>True when the next ability in the phase 1 rotation is the Snuffing Roar instead of a claw sweep.</summary>
    public bool NextAbilityIsRoar;

    /// <summary>True once the boss encounter start event has been published for this boss (T26.7).</summary>
    public bool IntroAnnounced;

    public BossComponent(
        string bossNameKey = "boss.mire_sovereign.name",
        int currentPhase = 1,
        float phase2Threshold = 0.5f,
        float abilityCooldown = 0f,
        float lightExposureTimer = 0f,
        bool isWeakPointExposed = false,
        float weakPointTimer = 0f,
        float roarTimer = 0f,
        bool nextAbilityIsRoar = false,
        bool introAnnounced = false)
    {
        BossNameKey = bossNameKey ?? string.Empty;
        CurrentPhase = currentPhase <= 0 ? 1 : currentPhase;
        Phase2Threshold = phase2Threshold <= 0f ? 0.5f : phase2Threshold;
        AbilityCooldown = MathF.Max(abilityCooldown, 0f);
        LightExposureTimer = MathF.Max(lightExposureTimer, 0f);
        IsWeakPointExposed = isWeakPointExposed;
        WeakPointTimer = MathF.Max(weakPointTimer, 0f);
        RoarTimer = MathF.Max(roarTimer, 0f);
        NextAbilityIsRoar = nextAbilityIsRoar;
        IntroAnnounced = introAnnounced;
    }
}
