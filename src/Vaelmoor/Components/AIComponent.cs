using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>
/// High-level behavior state of a hostile entity. The enemy AI system (T3.2) owns the transitions;
/// <see cref="Systems.ActionStateSystem"/> still runs every telegraphed attack through its phases.
/// </summary>
public enum AIState
{
    /// <summary>Wandering or standing near <see cref="AIComponent.SpawnOrigin"/> with no target.</summary>
    Patrol,

    /// <summary>A target was perceived and the entity closes the distance.</summary>
    Chase,

    /// <summary>Target is inside <see cref="AIComponent.AttackRange"/>; a telegraphed attack runs.</summary>
    Attack,

    /// <summary>Target lost; the entity walks back to <see cref="AIComponent.SpawnOrigin"/>.</summary>
    Return,
}

/// <summary>
/// Behavior data of an enemy. Pure data: the AI system reads the ranges and the state, while the combat
/// systems read <see cref="FactionComponent"/> and <see cref="ActionStateComponent"/>. Values are populated
/// from <c>Data/Enemies/enemies.json</c> through <see cref="Services.DataLoader.CreateAIComponent"/>.
/// </summary>
public struct AIComponent
{
    /// <summary>Archetype identifier from the data file: <c>Beast</c>, <c>Human</c> or <c>Monster</c>.</summary>
    public string ArchetypeId;

    /// <summary>Current behavior state.</summary>
    public AIState State;

    /// <summary>Entity id of the current target, or <c>null</c> when there is none.</summary>
    public int? TargetEntityId;

    /// <summary>Leash anchor the entity patrols around and returns to when it loses its target.</summary>
    public Vector2 SpawnOrigin;

    /// <summary>Distance in pixels at which the entity notices a hostile target.</summary>
    public float AggroRange;

    /// <summary>Distance in pixels at which the entity may start an attack.</summary>
    public float AttackRange;

    /// <summary>Seconds until the next perception decision; reset by the AI system.</summary>
    public float DecisionTimer;

    /// <summary>Creates a patrolling component for the given archetype with the given ranges.</summary>
    public AIComponent(string archetypeId, Vector2 spawnOrigin, float aggroRange, float attackRange)
    {
        ArchetypeId = archetypeId ?? string.Empty;
        State = AIState.Patrol;
        TargetEntityId = null;
        SpawnOrigin = spawnOrigin;
        AggroRange = aggroRange;
        AttackRange = attackRange;
        DecisionTimer = 0f;
    }
}
