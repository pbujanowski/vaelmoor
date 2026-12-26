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

    /// <summary>Cultist windup cast that summons a Dread Totem when it finishes (T17.1).</summary>
    Incantation,

    /// <summary>Target lost; the entity walks back to <see cref="AIComponent.SpawnOrigin"/>.</summary>
    Return,

    /// <summary>Ranged role shifts its spacing toward <see cref="AIComponent.PreferredRange"/> (T11.3).</summary>
    Reposition,

    /// <summary>Ranged role backs away from a target inside <see cref="AIComponent.RetreatRange"/> (T11.3).</summary>
    Retreat,
}

/// <summary>Combat identity of an enemy role (T11.3), loaded from <c>Data/Enemies/enemies.json</c>.</summary>
public enum EnemyRole
{
    /// <summary>Guarded melee duelist that chains telegraphed swings.</summary>
    Duelist,

    /// <summary>Ranged skirmisher that holds its preferred range and retreats when crowded.</summary>
    Skirmisher,

    /// <summary>Fast pack flanker that spreads its approach around the target.</summary>
    PackFlanker,

    /// <summary>Slow heavy hitter with a long telegraph and recovery window.</summary>
    Bruiser,

    /// <summary>Beast that commits to a long line charge and is punishable in recovery.</summary>
    Charger,

    /// <summary>Fragile ranged caster that keeps distance and fires dread volleys.</summary>
    Caster,

    /// <summary>Territorial ambusher that waits near its spawn and guards heavy strikes.</summary>
    Ambusher,

    /// <summary>Boss role; consumes only the data-driven timings (T8.3 flow unchanged).</summary>
    Boss,
}

/// <summary>Attack rhythm of an enemy role (T11.3).</summary>
public enum EnemyAttackPattern
{
    /// <summary>One swing per attack.</summary>
    SingleStrike,

    /// <summary>Several chained swings with shortened follow-up timings.</summary>
    Combo,

    /// <summary>Several chained ranged shots with shortened follow-up timings.</summary>
    Volley,

    /// <summary>Heavy single blow with a slow telegraph and recovery.</summary>
    Slam,

    /// <summary>Committed line charge that keeps moving through windup and active.</summary>
    Charge,
}

/// <summary>How an enemy behaves relative to other enemies of its pack (T11.3).</summary>
public enum EnemyGroupBehavior
{
    /// <summary>Fights alone.</summary>
    Solo,

    /// <summary>Coordinates flanking headings and spacing with same-faction pack members.</summary>
    Pack,

    /// <summary>Defends a short leash around its spawn anchor.</summary>
    Territorial,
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

    /// <summary>Role identifier string from the data file, for example <c>PackFlanker</c>.</summary>
    public string RoleId;

    /// <summary>Combat role that drives spacing, guard and charge behavior (T11.3).</summary>
    public EnemyRole Role;

    /// <summary>Attack rhythm of the role (single, combo, volley, slam or charge).</summary>
    public EnemyAttackPattern AttackPattern;

    /// <summary>Pack, territorial or solo behavior (T11.3).</summary>
    public EnemyGroupBehavior GroupBehavior;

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

    /// <summary>Distance the role tries to hold from its target, in pixels (T11.3).</summary>
    public float PreferredRange;

    /// <summary>Distance in pixels below which a ranged role backs away from its target (T11.3).</summary>
    public float RetreatRange;

    /// <summary>Chance in the <c>0..1</c> range that the role raises its guard when eligible (T11.3).</summary>
    public float GuardProbability;

    /// <summary>Number of swings in one attack pattern; <c>1</c> is a single swing.</summary>
    public int ComboHits;

    /// <summary>Windup multiplier of follow-up swings in a combo or volley (T11.3).</summary>
    public float ComboWindupScale;

    /// <summary>Recovery multiplier of follow-up swings in a combo or volley (T11.3).</summary>
    public float ComboRecoveryScale;

    /// <summary>Base windup from the data file, restored when a combo chain resets.</summary>
    public float BaseWindupDuration;

    /// <summary>Base active window from the data file.</summary>
    public float BaseActiveDuration;

    /// <summary>Base recovery from the data file, restored when a combo chain resets.</summary>
    public float BaseRecoveryDuration;

    /// <summary>Index of the next swing inside the current attack pattern.</summary>
    public int ComboStep;

    /// <summary>Locked travel direction of a committed charger swing (T11.3).</summary>
    public Vector2 ChargeDirection;

    /// <summary>True while a charger is committed to its line attack.</summary>
    public bool IsCharging;

    /// <summary>Seconds until a cornered ranged role may retreat again (T11.3).</summary>
    public float RetreatCooldown;

    /// <summary>Seconds spent in the current retreat; capped so a retreat never lasts forever (T11.3).</summary>
    public float RetreatDuration;

    /// <summary>Seconds an intended retreat or reposition made no progress against a wall (T11.3).</summary>
    public float StuckTime;

    /// <summary>Position of the entity at its previous AI update, used for stuck detection (T11.3).</summary>
    public Vector2 LastPosition;

    /// <summary>Seconds until the next perception decision; reset by the AI system.</summary>
    public float DecisionTimer;

    /// <summary>Seconds left of a running Dread Totem incantation (T17.1).</summary>
    public float IncantationRemaining;

    /// <summary>Health when the incantation started; a health drop interrupts the cast (T17.1).</summary>
    public float IncantationStartHealth;

    /// <summary>True when a lit player lantern enrages this agent (T19.1).</summary>
    public bool EnragesInLanternLight;

    /// <summary>True for a 1-HP mirror illusion summoned by The Void Shepherd (T19.2).</summary>
    public bool IsShadowClone;

    /// <summary>True once The Void Shepherd summoned its 60% health clone wave (T19.2).</summary>
    public bool CloneWave60Spawned;

    /// <summary>True once The Void Shepherd summoned its 30% health clone wave (T19.2).</summary>
    public bool CloneWave30Spawned;

    /// <summary>Creates a patrolling component for the given archetype with the given ranges.</summary>
    public AIComponent(string archetypeId, Vector2 spawnOrigin, float aggroRange, float attackRange)
    {
        ArchetypeId = archetypeId ?? string.Empty;
        RoleId = string.Empty;
        Role = EnemyRole.Duelist;
        AttackPattern = EnemyAttackPattern.SingleStrike;
        GroupBehavior = EnemyGroupBehavior.Solo;
        State = AIState.Patrol;
        TargetEntityId = null;
        SpawnOrigin = spawnOrigin;
        AggroRange = aggroRange;
        AttackRange = attackRange;
        PreferredRange = attackRange;
        RetreatRange = 0f;
        GuardProbability = 1f;
        ComboHits = 1;
        ComboWindupScale = 1f;
        ComboRecoveryScale = 1f;
        BaseWindupDuration = 0f;
        BaseActiveDuration = 0f;
        BaseRecoveryDuration = 0f;
        ComboStep = 0;
        ChargeDirection = Vector2.Zero;
        IsCharging = false;
        RetreatCooldown = 0f;
        RetreatDuration = 0f;
        StuckTime = 0f;
        LastPosition = spawnOrigin;
        DecisionTimer = 0f;
        IncantationRemaining = 0f;
        IncantationStartHealth = 0f;
        EnragesInLanternLight = false;
        IsShadowClone = false;
        CloneWave60Spawned = false;
        CloneWave30Spawned = false;
    }
}
