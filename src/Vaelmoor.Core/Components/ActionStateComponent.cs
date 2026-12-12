namespace Vaelmoor.Components;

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
/// Current combat phase of an entity. The timing fields are added by the action state machine task (T2.2). Pure data.
/// </summary>
public struct ActionStateComponent
{
    public ActionPhase Phase;

    public ActionStateComponent(ActionPhase phase)
    {
        Phase = phase;
    }
}
