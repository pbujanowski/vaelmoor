namespace Vaelmoor.Components;

/// <summary>
/// High-level combat action of an entity. <see cref="Systems.ActionStateSystem"/> owns the transitions.
/// </summary>
public enum ActionState
{
    /// <summary>Standing still and free to act.</summary>
    Idle,

    /// <summary>Moving and free to act.</summary>
    Moving,

    /// <summary>A melee or ranged attack is running through its phases.</summary>
    Attacking,

    /// <summary>
    /// Grounded class defensive footwork is running through its phases (Shadowstep, SnapShotDodge). The body never
    /// tumbles or rolls (T7.1b/T7.2); the action is a short, readable step that grants the class defense mechanic.
    /// </summary>
    Dodging,

    /// <summary>
    /// Universal grounded quick backstep (T7.2): a short 36u hop away from the facing direction that costs 12
    /// stamina and grants no invulnerability frames. Pure spacing footwork with no tumbling.
    /// </summary>
    Backstep,

    /// <summary>Block is held; facing stays locked and stamina does not regenerate.</summary>
    Blocking,

    /// <summary>Hit reaction. No new action can start until <see cref="ActionStateComponent.PhaseTimer"/> runs out.</summary>
    Staggered,
}

/// <summary>
/// Combat phase of an action. Attacks always run Windup -> Active -> Recovery (see AGENTS.md).
/// </summary>
public enum ActionPhase
{
    /// <summary>No action is running.</summary>
    None,

    /// <summary>Telegraph before the hit. The renderer flashes the sprite here.</summary>
    Windup,

    /// <summary>Damage window of the attack.</summary>
    Active,

    /// <summary>Cooldown after the hit.</summary>
    Recovery,
}

/// <summary>
/// Runtime combat state and phase timing of an entity. Pure data: <see cref="Systems.ActionStateSystem"/>
/// advances the phases, buffers input and spends stamina, the combat system marks <see cref="HasHitThisSwing"/>.
/// The duration fields live here so per-entity timings stay configurable instead of hardcoding them in the system.
/// </summary>
public struct ActionStateComponent
{
    /// <summary>Current high-level action.</summary>
    public ActionState CurrentState;

    /// <summary>Current phase inside <see cref="CurrentState"/>; <see cref="ActionPhase.None"/> when idle.</summary>
    public ActionPhase CurrentPhase;

    /// <summary>Seconds left in <see cref="CurrentPhase"/>. For <see cref="ActionState.Staggered"/> it is the time left stunned.</summary>
    public float PhaseTimer;

    /// <summary>Length of the windup phase of the running action, in seconds.</summary>
    public float WindupDuration;

    /// <summary>Length of the active phase of the running action, in seconds.</summary>
    public float ActiveDuration;

    /// <summary>Length of the recovery phase of the running action, in seconds.</summary>
    public float RecoveryDuration;

    /// <summary>Set by the combat system once the swing has dealt damage; reset when the next swing starts.</summary>
    public bool HasHitThisSwing;

    /// <summary>Set by the animation system when the one-frame windup glint was emitted for the running swing (T7.2).</summary>
    public bool TelegraphGlintPlayed;

    /// <summary>
    /// Set by the AI system when an enemy wants to start an attack. The action state system consumes the request
    /// on its next update, so systems never call another system directly (AGENTS.md decoupling rule).
    /// </summary>
    public bool AttackRequested;

    /// <summary>Action queued from a player input press; consumed when the current action is over.</summary>
    public ActionState? BufferedAction;

    /// <summary>Seconds left before <see cref="BufferedAction"/> expires.</summary>
    public float BufferTimer;

    /// <summary>Creates an idle component with the given phase. All timers start at zero.</summary>
    public ActionStateComponent(ActionPhase phase)
    {
        this = default;
        CurrentPhase = phase;
    }

    /// <summary>Creates a component that is already in the given state and phase.</summary>
    public ActionStateComponent(ActionState state, ActionPhase phase)
    {
        this = default;
        CurrentState = state;
        CurrentPhase = phase;
    }
}
