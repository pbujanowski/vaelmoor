using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;

namespace Vaelmoor.Systems;

/// <summary>
/// Drives every enemy that has an <see cref="AIComponent"/> through its behavior state machine (T3.2):
/// <see cref="AIState.Patrol"/> -> <see cref="AIState.Chase"/> -> <see cref="AIState.Attack"/> -> <see cref="AIState.Return"/>.
/// <para>
/// Patrol wanders around <see cref="AIComponent.SpawnOrigin"/> and scans for ANY living entity that the own
/// <see cref="FactionComponent"/> is hostile to, so beasts, bandits and monsters fight each other as well as the
/// player (AGENTS.md inter-faction warfare). An agent with a <see cref="DetectionComponent"/> only acquires the
/// player once the stealth system filled its awareness meter (T3.4); other factions stay perceivable at all times.
/// Chase closes the distance and faces the target; a dead target or a
/// target beyond <see cref="LeashMultiplier"/> times the aggro range drops the target and sends the entity home.
/// Attack stops the entity and starts a telegraphed swing through <see cref="ActionStateSystem.TryStartAction"/>,
/// so the hit always runs Windup -> Active -> Recovery and the player can read, parry or dodge it. Facing is locked
/// once the swing starts.
/// </para>
/// <para>
/// Runs before <see cref="ActionStateSystem"/> in the deterministic order. Writes only component pools and uses
/// spans, so it allocates nothing per frame.
/// </para>
/// </summary>
public sealed class AISystem : ISystem
{
    /// <summary>Seconds between two perception scans while no target is held.</summary>
    public const float PerceptionInterval = 0.25f;

    /// <summary>Multiplier of <see cref="AIComponent.AggroRange"/> beyond which a chasing entity gives up.</summary>
    public const float LeashMultiplier = 1.8f;

    /// <summary>Distance to <see cref="AIComponent.SpawnOrigin"/> at which a returning entity resumes patrol, in pixels.</summary>
    public const float ReturnTolerance = 12f;

    /// <summary>Distance from <see cref="AIComponent.SpawnOrigin"/> at which a patrolling entity turns back, in pixels.</summary>
    public const float WanderRadius = 96f;

    /// <summary>Patrol speed as a fraction of the base speed.</summary>
    public const float WanderSpeedScale = 0.4f;

    /// <summary>Return speed as a fraction of the base speed.</summary>
    public const float ReturnSpeedScale = 0.7f;

    /// <summary>Frames a wander heading is kept before the entity picks a new one.</summary>
    public const int WanderDirectionFrames = 90;

    /// <summary>Distance in pixels at which a guard-capable enemy raises its guard (T7.1b).</summary>
    public const float GuardTriggerRange = 110f;

    /// <summary>Facing dot product an enemy needs before it raises its guard against a target.</summary>
    public const float GuardFacingDotThreshold = 0.5f;

    /// <summary>Minimum distance pack members keep from each other while closing in (T11.3).</summary>
    public const float PackSpacing = 48f;

    /// <summary>Distance in pixels at which a charger starts its committed line attack (T11.3).</summary>
    public const float ChargeFallbackRange = 160f;

    /// <summary>Speed multiplier of a committed charge (T11.3).</summary>
    public const float ChargeSpeedScale = 1.6f;

    /// <summary>Speed multiplier while a ranged role backs away from a crowded target (T11.3).</summary>
    public const float RetreatSpeedScale = 0.9f;

    /// <summary>Speed multiplier while a ranged role shifts spacing toward its preferred range (T11.3).</summary>
    public const float RepositionSpeedScale = 0.7f;

    /// <summary>Distance beyond <see cref="AIComponent.RetreatRange"/> at which a retreat ends (T11.3).</summary>
    public const float RetreatHysteresis = 20f;

    /// <summary>Seconds a cornered ranged role must fight before it may retreat again (T11.3).</summary>
    public const float RetreatLockoutDuration = 1f;

    /// <summary>Longest time a ranged role keeps retreating before it stands and fights (T11.3).</summary>
    public const float RetreatMaxDuration = 2f;

    /// <summary>Seconds an intended retreat or reposition may make no progress before the role fights back (T11.3).</summary>
    public const float StuckDuration = 0.35f;

    /// <summary>Leash multiplier of a territorial role; shorter than <see cref="LeashMultiplier"/> (T11.3).</summary>
    public const float TerritorialLeashMultiplier = 1.2f;

    /// <summary>Lowest fraction of <see cref="AIComponent.PreferredRange"/> at which a ranged role still shoots.</summary>
    public const float RangedAttackBandMin = 0.85f;

    /// <summary>Frames between deterministic guard-probability rolls (T11.3).</summary>
    public const int GuardRollFrames = 30;

    /// <summary>Duration in seconds of the CultistAcolyte Dread Totem incantation (T17.1).</summary>
    public const float IncantationDuration = 1.3f;

    /// <summary>Stagger duration in seconds applied when an incantation is interrupted (T17.1).</summary>
    public const float IncantationStaggerDuration = 1.0f;

    /// <summary>Closest distance in pixels at which a caster starts its incantation (T17.1).</summary>
    public const float IncantationMinRange = 80f;

    /// <summary>Farthest distance in pixels at which a caster starts its incantation (T17.1).</summary>
    public const float IncantationMaxRange = 150f;

    /// <summary>Radius in pixels of a Dread Totem aura (T17.1).</summary>
    public const float TotemAuraRadius = 120f;

    /// <summary>Dread per second the totem aura adds to the player (T17.1).</summary>
    public const float TotemDreadPerSecond = 4.5f;

    /// <summary>Health of a destructible Dread Totem (T17.1).</summary>
    public const float TotemMaxHealth = 25f;

    /// <summary>Radius in pixels in which an active totem blocks a new incantation (T17.1).</summary>
    public const float TotemNearbyRadius = 300f;

    /// <summary>Movement speed multiplier of a lantern-enraged enemy (T19.1).</summary>
    public const float LanternEnrageSpeedMultiplier = 1.35f;

    /// <summary>Lunge trigger range multiplier of a lantern-enraged enemy (T19.1).</summary>
    public const float LanternEnrageLungeRangeMultiplier = 1.35f;

    /// <summary>Windup and recovery multiplier of a lantern-enraged enemy so lunges come more often (T19.1).</summary>
    public const float LanternEnrageAttackIntervalMultiplier = 0.65f;

    /// <summary>Enemy id of the campaign final boss that summons mirror clones (T19.2).</summary>
    public const string VoidShepherdId = "VoidShepherd";

    /// <summary>Health fraction at which The Void Shepherd summons its first clone wave (T19.2).</summary>
    public const float VoidCloneFirstThreshold = 0.6f;

    /// <summary>Health fraction at which The Void Shepherd summons its second clone wave (T19.2).</summary>
    public const float VoidCloneSecondThreshold = 0.3f;

    /// <summary>Number of shadow clones spawned per Void Shepherd threshold (T19.2).</summary>
    public const int VoidCloneCountPerWave = 2;

    /// <summary>Horizontal spawn offset in pixels of a Void Shepherd shadow clone (T19.2).</summary>
    public const float VoidCloneSpawnSpacing = 48f;

    /// <summary>Health of every Void Shepherd shadow clone (T19.2).</summary>
    public const float VoidCloneHealth = 1f;

    private const float InvSqrt2 = 0.70710678f;
    private const float PackApproachDistanceScale = 0.6f;
    private const float PackFlankCos = 0.5f;
    private const float PackFlankSin = 0.8660254f;

    // The 8 directions plus two idle picks, so a patrolling enemy sometimes stands still.
    private static readonly Vector2[] _wanderDirections =
    {
        new(1f, 0f),
        new(-1f, 0f),
        new(0f, 1f),
        new(0f, -1f),
        new(InvSqrt2, InvSqrt2),
        new(-InvSqrt2, InvSqrt2),
        new(InvSqrt2, -InvSqrt2),
        new(-InvSqrt2, -InvSqrt2),
        Vector2.Zero,
        Vector2.Zero,
    };

    private readonly EntityManager _entities;
    private readonly ComponentPool<AIComponent> _ais;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<FactionComponent> _factions;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<DetectionComponent> _detections;
    private readonly ComponentPool<DefenseComponent> _defenses;
    private readonly ComponentPool<DreadTotemComponent> _totems;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<PlayerTagComponent> _players;

    // Advances once per update; it feeds the deterministic wander headings without per-entity state.
    private int _tick;

    // Cached once per update from the player stealth pools, so the enrage check allocates nothing (T19.1).
    private bool _playerLanternLit;

    public AISystem(EntityManager entities)
    {
        ArgumentNullException.ThrowIfNull(entities);

        _entities = entities;
        _ais = entities.GetPool<AIComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _factions = entities.GetPool<FactionComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _actions = entities.GetPool<ActionStateComponent>();
        _detections = entities.GetPool<DetectionComponent>();
        _defenses = entities.GetPool<DefenseComponent>();
        _totems = entities.GetPool<DreadTotemComponent>();
        _stealths = entities.GetPool<StealthComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
    }

    /// <summary>
    /// Compatibility overload for callers that still pass the action state system. The AI system only writes the
    /// <see cref="ActionStateComponent.AttackRequested"/> flag, so it holds no reference to the other system.
    /// </summary>
    public AISystem(EntityManager entities, ActionStateSystem actionStates)
        : this(entities)
    {
        ArgumentNullException.ThrowIfNull(actionStates);
    }

    /// <summary>Steps every enemy through its state machine. Dead entities stop moving and do nothing else.</summary>
    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);
        _tick++;
        _playerLanternLit = IsPlayerLanternLit();

        ReadOnlySpan<int> agents = _ais.Entities;

        for (int i = 0; i < agents.Length; i++)
        {
            int entity = agents[i];

            if (!_transforms.Contains(entity) || IsDead(entity))
            {
                StopMoving(entity);
                continue;
            }

            ref AIComponent ai = ref _ais.Get(entity);
            ai.DecisionTimer = MathF.Max(ai.DecisionTimer - step, 0f);
            ai.RetreatCooldown = MathF.Max(ai.RetreatCooldown - step, 0f);

            if (ai.State != AIState.Retreat)
            {
                ai.RetreatDuration = 0f;
            }

            UpdateAgent(entity, ref ai, _transforms.Get(entity).Position, step);
            RefreshGuard(entity, in ai);
            TrackRetreatProgress(entity, ref ai, step);
        }

        UpdateVoidShepherdClones();
    }

    /// <summary>
    /// Spawns 2 one-health shadow clones when The Void Shepherd drops to 60% and again at 30% health (T19.2).
    /// The clone pool mutation runs after the agent loop, so the iteration span never invalidates.
    /// </summary>
    private void UpdateVoidShepherdClones()
    {
        for (int i = 0; i < _ais.Entities.Length; i++)
        {
            int entity = _ais.Entities[i];

            if (!_stats.TryGet(entity, out StatsComponent bossStats)
                || !string.Equals(bossStats.ClassId, VoidShepherdId, StringComparison.OrdinalIgnoreCase)
                || bossStats.CurrentHealth <= 0f
                || bossStats.MaxHealth <= 0f)
            {
                continue;
            }

            ref AIComponent ai = ref _ais.Get(entity);

            if (ai.IsShadowClone)
            {
                continue;
            }

            float fraction = bossStats.CurrentHealth / bossStats.MaxHealth;
            int waves = 0;

            if (!ai.CloneWave60Spawned && fraction <= VoidCloneFirstThreshold)
            {
                ai.CloneWave60Spawned = true;
                waves++;
            }

            if (!ai.CloneWave30Spawned && fraction <= VoidCloneSecondThreshold)
            {
                ai.CloneWave30Spawned = true;
                waves++;
            }

            if (waves == 0)
            {
                continue;
            }

            SpawnVoidClones(entity, waves * VoidCloneCountPerWave);
            return;
        }
    }

    /// <summary>Creates <paramref name="count"/> one-health dark-grey mirror clones around <paramref name="boss"/> (T19.2).</summary>
    private void SpawnVoidClones(int boss, int count)
    {
        if (count <= 0 || !_transforms.Contains(boss) || !_stats.Contains(boss) || !_ais.Contains(boss))
        {
            return;
        }

        Vector2 origin = _transforms.Get(boss).Position;
        Vector2 facing = _transforms.Get(boss).FacingDirection;
        VelocityComponent velocity = _velocities.TryGet(boss, out VelocityComponent bossVelocity)
            ? bossVelocity
            : new VelocityComponent(0f);
        FactionComponent faction = _factions.TryGet(boss, out FactionComponent bossFaction)
            ? bossFaction
            : new FactionComponent(Faction.HostileMonster, isUnaware: false);
        StatsComponent stats = _stats.Get(boss);
        AIComponent bossAi = _ais.Get(boss);
        ActionStateComponent bossAction = _actions.TryGet(boss, out ActionStateComponent storedAction)
            ? storedAction
            : new ActionStateComponent(ActionPhase.None);
        string textureKey = "boss_void_shepherd";
        Point frameSize = SpriteComponent.DefaultFrameSize;
        Color tint = Color.White;

        if (_entities.GetPool<SpriteComponent>().TryGet(boss, out SpriteComponent bossSprite))
        {
            textureKey = bossSprite.TextureKey;
            frameSize = bossSprite.FrameSize;
            tint = bossSprite.Tint;
        }

        if (facing == Vector2.Zero)
        {
            facing = Vector2.UnitY;
        }

        for (int i = 0; i < count; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            float depth = (i / 2) * 24f;
            Vector2 position = origin + new Vector2(side * (VoidCloneSpawnSpacing + depth), i < 2 ? -12f : 12f);
            int clone = _entities.CreateEntity();
            _entities.AddComponent(clone, new TransformComponent(position, facing));
            _entities.AddComponent(clone, new VelocityComponent(velocity.BaseSpeed));
            _entities.AddComponent(clone, new FactionComponent(faction.Faction, isUnaware: false));
            AIComponent cloneAi = bossAi;
            cloneAi.IsShadowClone = true;
            cloneAi.State = AIState.Chase;
            cloneAi.SpawnOrigin = position;
            cloneAi.LastPosition = position;
            cloneAi.IsCharging = false;
            cloneAi.IncantationRemaining = 0f;
            cloneAi.EnragesInLanternLight = false;
            cloneAi.CloneWave60Spawned = true;
            cloneAi.CloneWave30Spawned = true;
            _entities.AddComponent(clone, cloneAi);
            StatsComponent cloneStats = stats;
            cloneStats.CurrentHealth = VoidCloneHealth;
            cloneStats.MaxHealth = VoidCloneHealth;
            cloneStats.IsElite = false;
            _entities.AddComponent(clone, cloneStats);
            _entities.AddComponent(clone, new ActionStateComponent(ActionPhase.None)
            {
                WindupDuration = bossAction.WindupDuration,
                ActiveDuration = bossAction.ActiveDuration,
                RecoveryDuration = bossAction.RecoveryDuration,
            });
            _entities.AddComponent(clone, new ColliderComponent(48, 40, isSolid: false));
            _entities.AddComponent(clone, new SpriteComponent(textureKey, frameSize, tint));
            _entities.AddComponent(clone, new SpriteAnimationComponent(AnimationClip.Idle));
        }
    }

    /// <summary>
    /// Ends a retreat or reposition that makes no progress against a wall. The role turns to fight when the
    /// target is inside its attack range, so a cornered ranged enemy never loops into a wall forever (T11.3).
    /// </summary>
    private void TrackRetreatProgress(int entity, ref AIComponent ai, float step)
    {
        Vector2 current = _transforms.Get(entity).Position;
        bool shifting = ai.State is AIState.Retreat or AIState.Reposition
            && _velocities.TryGet(entity, out VelocityComponent velocity)
            && velocity.Velocity.LengthSquared() > 0f;

        if (shifting && (current - ai.LastPosition).LengthSquared() < 0.0001f)
        {
            ai.StuckTime += step;

            if (ai.StuckTime >= StuckDuration)
            {
                ai.StuckTime = 0f;
                ai.RetreatCooldown = RetreatLockoutDuration;
                ai.State = IsTargetWithinAttackRange(entity, in ai, current) ? AIState.Attack : AIState.Chase;
                StopMoving(entity);
            }
        }
        else
        {
            ai.StuckTime = 0f;
        }

        ai.LastPosition = current;
    }

    private void UpdateAgent(int entity, ref AIComponent ai, Vector2 position, float step)
    {
        switch (ai.State)
        {
            case AIState.Patrol:
                if (TryPerceive(entity, ref ai) || HasLivingTarget(entity, in ai))
                {
                    ai.State = AIState.Chase;
                    Chase(entity, ref ai, position, step);
                    break;
                }

                if (ai.Role == EnemyRole.Ambusher)
                {
                    // The ambusher waits motionless at its anchor until a hostile target enters its range.
                    StopMoving(entity);
                    break;
                }

                Wander(entity, in ai, position);
                break;

            case AIState.Chase:
                Chase(entity, ref ai, position, step);
                break;

            case AIState.Attack:
                AttackTarget(entity, ref ai, position, step);
                break;

            case AIState.Incantation:
                UpdateIncantation(entity, ref ai, position, step);
                break;

            case AIState.Reposition:
                Reposition(entity, ref ai, position, step);
                break;

            case AIState.Retreat:
                Retreat(entity, ref ai, position, step);
                break;

            default:
                ReturnToSpawn(entity, ref ai, position);
                break;
        }
    }

    /// <summary>
    /// Scans for the closest living entity that the own faction is hostile to and is inside the aggro range,
    /// then starts the chase. Scans only when <see cref="AIComponent.DecisionTimer"/> expired, so perception is
    /// throttled instead of running every frame. Allocates nothing.
    /// </summary>
    private bool TryPerceive(int entity, ref AIComponent ai)
    {
        if (ai.DecisionTimer > 0f)
        {
            return false;
        }

        ai.DecisionTimer = PerceptionInterval;

        if (!_factions.Contains(entity))
        {
            return false;
        }

        float aggroRange = MathF.Max(ai.AggroRange, 0f);
        float rangeSquared = aggroRange * aggroRange;
        FactionComponent selfFaction = _factions.Get(entity);
        Vector2 position = _transforms.Get(entity).Position;

        // A sensor (T3.4) owns player aggro: the stealth system has to fill its awareness meter first.
        bool gatesPlayerOnAwareness = _detections.TryGet(entity, out DetectionComponent detection);

        int closest = EntityManager.InvalidEntity;
        float closestSquared = float.MaxValue;

        ReadOnlySpan<int> candidates = _factions.Entities;
        ReadOnlySpan<FactionComponent> factions = _factions.Components;

        for (int i = 0; i < candidates.Length; i++)
        {
            int candidate = candidates[i];

            if (candidate == entity
                || !_transforms.Contains(candidate)
                || !selfFaction.IsHostileTo(factions[i].Faction)
                || IsDead(candidate))
            {
                continue;
            }

            if (gatesPlayerOnAwareness && factions[i].Faction == Faction.Player && !detection.IsFullyAware)
            {
                continue;
            }

            float distanceSquared = Vector2.DistanceSquared(position, _transforms.Get(candidate).Position);

            if (distanceSquared > rangeSquared || distanceSquared >= closestSquared)
            {
                continue;
            }

            closest = candidate;
            closestSquared = distanceSquared;
        }

        if (closest == EntityManager.InvalidEntity)
        {
            return false;
        }

        ai.TargetEntityId = closest;
        ai.State = AIState.Chase;
        return true;
    }

    /// <summary>
    /// Writes the guard intent of a guard-capable enemy (T7.1b): it wants its guard up while a target closes in or
    /// is winding up an attack in front of it. <see cref="DefenseSystem"/> turns the intent into the real guard and
    /// owns the timing rules.
    /// </summary>
    private void RefreshGuard(int entity, in AIComponent ai)
    {
        if (!_defenses.Contains(entity))
        {
            return;
        }

        ref DefenseComponent defense = ref _defenses.Get(entity);
        defense.WantsGuard = defense.GuardCapable && ShouldGuard(entity, in ai);
    }

    private bool ShouldGuard(int entity, in AIComponent ai)
    {
        if (ai.GuardProbability <= 0f)
        {
            return false;
        }

        if (ai.GuardProbability < 1f)
        {
            uint roll = Mix((uint)entity, (uint)(_tick / GuardRollFrames));
            float chance = (roll % 1000u) / 1000f;

            if (chance >= ai.GuardProbability)
            {
                return false;
            }
        }

        if (ai.State is not (AIState.Chase or AIState.Attack or AIState.Retreat or AIState.Reposition))
        {
            return false;
        }

        if (!TryGetTargetPosition(entity, in ai, out Vector2 targetPosition) || !_transforms.Contains(entity))
        {
            return false;
        }

        Vector2 toTarget = targetPosition - _transforms.Get(entity).Position;
        float distanceSquared = toTarget.LengthSquared();

        if (distanceSquared > GuardTriggerRange * GuardTriggerRange)
        {
            return false;
        }

        Vector2 direction = NormalizeOrZero(toTarget);

        if (direction == Vector2.Zero)
        {
            return true;
        }

        if (Vector2.Dot(NormalizeOrZero(_transforms.Get(entity).FacingDirection), direction) < GuardFacingDotThreshold)
        {
            return false;
        }

        if (_actions.TryGet(ai.TargetEntityId ?? EntityManager.InvalidEntity, out ActionStateComponent targetState)
            && targetState.CurrentPhase == ActionPhase.Windup)
        {
            return true;
        }

        // The target walks toward the enemy, so the enemy plants its feet and guards.
        return _velocities.TryGet(ai.TargetEntityId ?? EntityManager.InvalidEntity, out VelocityComponent targetVelocity)
            && Vector2.Dot(targetVelocity.Velocity, -direction) > 0f;
    }

    /// <summary>True when the stored target is still alive, hostile and has a position.</summary>
    private bool HasLivingTarget(int entity, in AIComponent ai)
    {
        return TryGetTargetPosition(entity, in ai, out _);
    }

    private bool TryGetTargetPosition(int entity, in AIComponent ai, out Vector2 targetPosition)
    {
        targetPosition = default;

        if (ai.TargetEntityId is not int target || target == entity)
        {
            return false;
        }

        if (!_entities.IsAlive(target) || !_transforms.Contains(target) || !_factions.Contains(target))
        {
            return false;
        }

        if (!_factions.Contains(entity) || !_factions.Get(entity).IsHostileTo(_factions.Get(target).Faction))
        {
            return false;
        }

        if (IsDead(target))
        {
            return false;
        }

        targetPosition = _transforms.Get(target).Position;
        return true;
    }

    private void Chase(int entity, ref AIComponent ai, Vector2 position, float step)
    {
        if (!TryGetTargetPosition(entity, in ai, out Vector2 targetPosition))
        {
            LoseTarget(entity, ref ai);
            return;
        }

        Vector2 toTarget = targetPosition - position;
        float distanceSquared = toTarget.LengthSquared();
        float leash = MathF.Max(ai.AggroRange, 0f) * LeashMultiplierFor(in ai);

        if (distanceSquared > leash * leash)
        {
            LoseTarget(entity, ref ai);
            return;
        }

        Vector2 direction = NormalizeOrZero(toTarget);
        Face(entity, direction);

        if (IsKitingRole(in ai))
        {
            UpdateRangedChase(entity, ref ai, position, direction, distanceSquared, step);
            return;
        }

        if (IsChargeRole(in ai))
        {
            float trigger = ChargeTriggerDistance(in ai, IsEnraged(in ai));

            if (distanceSquared <= trigger * trigger)
            {
                ai.State = AIState.Attack;
                AttackTarget(entity, ref ai, position, step);
                return;
            }
        }

        if (distanceSquared <= SquaredAttackRange(in ai))
        {
            ai.State = AIState.Attack;
            AttackTarget(entity, ref ai, position, step);
            return;
        }

        Vector2 moveDirection = ai.GroupBehavior == EnemyGroupBehavior.Pack
            ? PackMoveDirection(entity, in ai, position, targetPosition, direction)
            : direction;

        Move(entity, moveDirection * EnemySpeedOf(entity, in ai));
    }

    /// <summary>
    /// Spacing logic of ranged roles (skirmisher and caster): backs away when the target is closer than
    /// <see cref="AIComponent.RetreatRange"/>, shifts back to <see cref="AIComponent.PreferredRange"/>, and shoots
    /// inside the attack range while staying near its preferred distance.
    /// </summary>
    private void UpdateRangedChase(int entity, ref AIComponent ai, Vector2 position, Vector2 direction, float distanceSquared, float step)
    {
        float distance = MathF.Sqrt(distanceSquared);
        float attackRange = MathF.Max(ai.AttackRange, 0f);
        float retreatRange = MathF.Max(ai.RetreatRange, 0f);
        float preferred = MathF.Min(PreferredRangeOf(in ai), attackRange);

        if (retreatRange > 0f && ai.RetreatCooldown <= 0f && distance < retreatRange)
        {
            ai.State = AIState.Retreat;
            Retreat(entity, ref ai, position, step);
            return;
        }

        if (ai.Role == EnemyRole.Caster
            && distance >= IncantationMinRange
            && distance <= IncantationMaxRange
            && !IsBusy(entity)
            && !HasActiveTotemNearby(position))
        {
            StartIncantation(entity, ref ai);
            return;
        }

        if (distanceSquared <= attackRange * attackRange && distance >= preferred * RangedAttackBandMin)
        {
            ai.State = AIState.Attack;
            AttackTarget(entity, ref ai, position, step);
            return;
        }

        if (distance < preferred)
        {
            Vector2 away = NormalizeOrZero(-direction);

            if (CanStepInsideLeash(in ai, position, away, BaseSpeedOf(entity) * RepositionSpeedScale, step))
            {
                ai.State = AIState.Reposition;
                Reposition(entity, ref ai, position, step);
                return;
            }

            // Pinned at the leash anchor: hold ground and shoot if the target is inside the attack range.
            if (distanceSquared <= attackRange * attackRange)
            {
                ai.State = AIState.Attack;
                AttackTarget(entity, ref ai, position, step);
                return;
            }

            StopMoving(entity);
            return;
        }

        Move(entity, direction * BaseSpeedOf(entity));
    }

    /// <summary>
    /// Shifts a ranged role back toward its preferred distance without ever walking past its spawn leash.
    /// </summary>
    private void Reposition(int entity, ref AIComponent ai, Vector2 position, float step)
    {
        if (!TryGetTargetPosition(entity, in ai, out Vector2 targetPosition))
        {
            LoseTarget(entity, ref ai);
            return;
        }

        Vector2 toTarget = targetPosition - position;
        float distanceSquared = toTarget.LengthSquared();
        float leash = LeashRadiusFor(in ai);

        if (distanceSquared > leash * leash)
        {
            LoseTarget(entity, ref ai);
            return;
        }

        float distance = MathF.Sqrt(distanceSquared);
        float attackRange = MathF.Max(ai.AttackRange, 0f);
        float preferred = MathF.Min(PreferredRangeOf(in ai), attackRange);
        float retreatRange = MathF.Max(ai.RetreatRange, 0f);

        if (retreatRange > 0f && ai.RetreatCooldown <= 0f && distance < retreatRange)
        {
            ai.State = AIState.Retreat;
            Retreat(entity, ref ai, position, step);
            return;
        }

        if (distance >= preferred)
        {
            ai.State = distanceSquared <= attackRange * attackRange ? AIState.Attack : AIState.Chase;
            StopMoving(entity);
            return;
        }

        Face(entity, NormalizeOrZero(toTarget));
        Vector2 away = NormalizeOrZero(-toTarget);
        float speed = BaseSpeedOf(entity) * RepositionSpeedScale;

        if (!TryMoveLeashed(entity, in ai, position, away, speed, step, out _))
        {
            // The leash anchor blocks the shift: hold ground and let the attack logic decide instead of looping.
            StopMoving(entity);
            ai.RetreatCooldown = RetreatLockoutDuration;
            ai.State = distanceSquared <= attackRange * attackRange ? AIState.Attack : AIState.Chase;
        }
    }

    /// <summary>
    /// Moves a retreating ranged role away from its target. The retreat ends after <see cref="RetreatHysteresis"/>
    /// past the retreat range, never leaves the spawn leash, and grants a short lockout when cornered so the
    /// enemy fights back instead of oscillating between chase and retreat forever.
    /// </summary>
    private void Retreat(int entity, ref AIComponent ai, Vector2 position, float step)
    {
        if (!TryGetTargetPosition(entity, in ai, out Vector2 targetPosition))
        {
            LoseTarget(entity, ref ai);
            return;
        }

        Vector2 toTarget = targetPosition - position;
        float distanceSquared = toTarget.LengthSquared();
        float leash = LeashRadiusFor(in ai);

        if (distanceSquared > leash * leash)
        {
            LoseTarget(entity, ref ai);
            return;
        }

        ai.RetreatDuration += step;

        if (ai.RetreatDuration >= RetreatMaxDuration)
        {
            StopMoving(entity);
            ai.RetreatCooldown = RetreatLockoutDuration;
            ai.State = AIState.Chase;
            return;
        }

        float distance = MathF.Sqrt(distanceSquared);
        float retreatRange = MathF.Max(ai.RetreatRange, 0f);

        if (retreatRange <= 0f || distance >= retreatRange + RetreatHysteresis)
        {
            StopMoving(entity);
            ai.State = AIState.Chase;
            return;
        }

        Face(entity, NormalizeOrZero(toTarget));
        Vector2 away = NormalizeOrZero(-toTarget);
        float speed = BaseSpeedOf(entity) * RetreatSpeedScale;

        if (!TryMoveLeashed(entity, in ai, position, away, speed, step, out _))
        {
            StopMoving(entity);
            ai.RetreatCooldown = RetreatLockoutDuration;
            ai.State = AIState.Chase;
        }
    }

    /// <summary>
    /// Stops the entity inside <see cref="AIComponent.AttackRange"/> and starts a telegraphed attack whenever the
    /// entity is free. Facing stays where it was once the swing runs, so the player can step out of the cone.
    /// Combo patterns shorten the windup and recovery of follow-up swings; a charger commits to a line and only
    /// stops moving in recovery, which is its punish window.
    /// </summary>
    private void AttackTarget(int entity, ref AIComponent ai, Vector2 position, float step)
    {
        if (!TryGetTargetPosition(entity, in ai, out Vector2 targetPosition))
        {
            LoseTarget(entity, ref ai);
            return;
        }

        Vector2 toTarget = targetPosition - position;
        float distanceSquared = toTarget.LengthSquared();
        float attackRangeSquared = SquaredAttackRange(in ai);

        if (IsChargeRole(in ai) && ai.IsCharging)
        {
            if (_actions.TryGet(entity, out ActionStateComponent chargeState) && chargeState.CurrentState == ActionState.Attacking)
            {
                if (chargeState.CurrentPhase is ActionPhase.Windup or ActionPhase.Active)
                {
                    Face(entity, ai.ChargeDirection);
                    Move(entity, ai.ChargeDirection * EnemySpeedOf(entity, in ai) * ChargeSpeedScale);
                }
                else
                {
                    StopMoving(entity);
                }

                return;
            }

            ai.IsCharging = false;
            ai.ComboStep = 0;
            ai.State = AIState.Chase;
            StopMoving(entity);
            return;
        }

        float trigger = ChargeTriggerDistance(in ai, IsEnraged(in ai));
        bool chargerReady = IsChargeRole(in ai) && distanceSquared <= trigger * trigger;

        if (distanceSquared > attackRangeSquared && !chargerReady)
        {
            ai.State = AIState.Chase;
            StopMoving(entity);
            return;
        }

        if (IsKitingRole(in ai) && ai.RetreatRange > 0f && ai.RetreatCooldown <= 0f
            && distanceSquared < ai.RetreatRange * ai.RetreatRange)
        {
            ai.State = AIState.Retreat;
            StopMoving(entity);
            Retreat(entity, ref ai, position, step);
            return;
        }

        StopMoving(entity);

        if (IsBusy(entity))
        {
            return;
        }

        Vector2 direction = NormalizeOrZero(toTarget);
        Face(entity, direction);

        if (!_actions.Contains(entity))
        {
            return;
        }

        ref ActionStateComponent action = ref _actions.Get(entity);
        bool followUp = ai.ComboHits > 1 && ai.ComboStep > 0;
        float enrageScale = IsEnraged(in ai) ? LanternEnrageAttackIntervalMultiplier : 1f;

        if (ai.BaseWindupDuration > 0f)
        {
            action.WindupDuration = ai.BaseWindupDuration * (followUp ? ai.ComboWindupScale : 1f) * enrageScale;
        }

        if (ai.BaseActiveDuration > 0f)
        {
            action.ActiveDuration = ai.BaseActiveDuration;
        }

        if (ai.BaseRecoveryDuration > 0f)
        {
            action.RecoveryDuration = ai.BaseRecoveryDuration * (followUp ? ai.ComboRecoveryScale : 1f) * enrageScale;
        }

        if (IsChargeRole(in ai))
        {
            ai.ChargeDirection = direction;
            ai.IsCharging = true;
        }

        action.AttackRequested = true;
        ai.ComboStep = ai.ComboHits > 1 ? (ai.ComboStep + 1) % ai.ComboHits : 0;
    }

    /// <summary>
    /// Starts the readable Dread Totem incantation (T17.1): the caster stands still, faces its target and holds
    /// an attacking windup phase for <see cref="IncantationDuration"/>. The cast only completes from
    /// <see cref="UpdateIncantation"/>, so an interrupted cast never spawns a totem.
    /// </summary>
    private void StartIncantation(int entity, ref AIComponent ai)
    {
        ai.State = AIState.Incantation;
        ai.IncantationRemaining = IncantationDuration;
        ai.IncantationStartHealth = _stats.TryGet(entity, out StatsComponent stats) ? stats.CurrentHealth : 0f;
        StopMoving(entity);

        if (!_actions.Contains(entity))
        {
            return;
        }

        ref ActionStateComponent action = ref _actions.Get(entity);
        action.CurrentState = ActionState.Attacking;
        action.CurrentPhase = ActionPhase.Windup;
        action.PhaseTimer = IncantationDuration;
        action.WindupDuration = IncantationDuration;
        action.ActiveDuration = 0f;
        action.RecoveryDuration = 0f;
        action.HasHitThisSwing = false;
        action.AttackRequested = false;
    }

    private void UpdateIncantation(int entity, ref AIComponent ai, Vector2 position, float step)
    {
        if (!TryGetTargetPosition(entity, in ai, out Vector2 targetPosition))
        {
            ai.IncantationRemaining = 0f;
            LoseTarget(entity, ref ai);
            return;
        }

        if (_stats.TryGet(entity, out StatsComponent stats)
            && stats.CurrentHealth < ai.IncantationStartHealth - 0.0001f)
        {
            InterruptIncantation(entity, ref ai);
            return;
        }

        StopMoving(entity);
        Face(entity, NormalizeOrZero(targetPosition - position));
        ai.IncantationRemaining = MathF.Max(ai.IncantationRemaining - step, 0f);

        if (ai.IncantationRemaining <= 0f)
        {
            SpawnDreadTotem(entity, position);
            ai.State = AIState.Chase;
        }
    }

    /// <summary>Cancels a cast that took damage and applies the instant 1.0s stagger (T17.1).</summary>
    private void InterruptIncantation(int entity, ref AIComponent ai)
    {
        ai.IncantationRemaining = 0f;
        ai.State = AIState.Chase;
        StopMoving(entity);

        if (!_actions.Contains(entity))
        {
            return;
        }

        ref ActionStateComponent action = ref _actions.Get(entity);
        action.CurrentState = ActionState.Staggered;
        action.CurrentPhase = ActionPhase.None;
        action.PhaseTimer = IncantationStaggerDuration;
        action.HasHitThisSwing = false;
        action.AttackRequested = false;
    }

    /// <summary>True while a living Dread Totem stands within <see cref="TotemNearbyRadius"/> (T17.1).</summary>
    private bool HasActiveTotemNearby(Vector2 position)
    {
        ReadOnlySpan<int> totems = _totems.Entities;

        for (int i = 0; i < totems.Length; i++)
        {
            int totem = totems[i];

            if (!_transforms.Contains(totem) || !_stats.Contains(totem))
            {
                continue;
            }

            if (_stats.Get(totem).CurrentHealth <= 0f)
            {
                continue;
            }

            if (Vector2.DistanceSquared(position, _transforms.Get(totem).Position) <= TotemNearbyRadius * TotemNearbyRadius)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Creates the destructible Dread Totem at the caster position (T17.1).</summary>
    private void SpawnDreadTotem(int caster, Vector2 position)
    {
        int totem = _entities.CreateEntity();
        Faction totemFaction = _factions.TryGet(caster, out FactionComponent ownerFaction)
            ? ownerFaction.Faction
            : Faction.HostileMonster;

        _entities.AddComponent(totem, new TransformComponent(position));
        _entities.AddComponent(totem, new FactionComponent(totemFaction));
        _entities.AddComponent(totem, new StatsComponent("DreadTotem", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = TotemMaxHealth,
            MaxHealth = TotemMaxHealth,
        });
        _entities.AddComponent(totem, new ColliderComponent(32, 32, isSolid: false));
        _entities.AddComponent(totem, new DreadTotemComponent(TotemAuraRadius, TotemDreadPerSecond));
    }

    private void LoseTarget(int entity, ref AIComponent ai)
    {
        ai.TargetEntityId = null;
        ai.IncantationRemaining = 0f;
        ai.State = AIState.Return;
        ai.ComboStep = 0;
        ai.IsCharging = false;
        ai.RetreatCooldown = 0f;
        ai.RetreatDuration = 0f;
        ai.StuckTime = 0f;
        ai.DecisionTimer = 0f;
        StopMoving(entity);
    }

    /// <summary>
    /// Walks back to the leash anchor and returns to patrol on arrival. Perception keeps running on the way home,
    /// so an enemy that walks past a new hostile target can re-engage.
    /// </summary>
    private void ReturnToSpawn(int entity, ref AIComponent ai, Vector2 position)
    {
        if (TryPerceive(entity, ref ai))
        {
            return;
        }

        Vector2 toOrigin = ai.SpawnOrigin - position;

        if (toOrigin.LengthSquared() <= ReturnTolerance * ReturnTolerance)
        {
            ai.State = AIState.Patrol;
            ai.TargetEntityId = null;
            StopMoving(entity);
            return;
        }

        Vector2 direction = NormalizeOrZero(toOrigin);
        Face(entity, direction);
        Move(entity, direction * BaseSpeedOf(entity) * ReturnSpeedScale);
    }

    /// <summary>
    /// Wanders near the spawn: inside <see cref="WanderRadius"/> the entity follows a deterministic heading that
    /// changes every <see cref="WanderDirectionFrames"/> frames, outside it walks straight home.
    /// </summary>
    private void Wander(int entity, in AIComponent ai, Vector2 position)
    {
        Vector2 toOrigin = ai.SpawnOrigin - position;
        Vector2 heading = toOrigin.LengthSquared() > WanderRadius * WanderRadius
            ? NormalizeOrZero(toOrigin)
            : PickWanderHeading(entity);

        if (heading == Vector2.Zero)
        {
            StopMoving(entity);
            return;
        }

        Face(entity, heading);
        Move(entity, heading * BaseSpeedOf(entity) * WanderSpeedScale);
    }

    private Vector2 PickWanderHeading(int entity)
    {
        uint hash = Mix((uint)entity, (uint)(_tick / WanderDirectionFrames));
        return _wanderDirections[(int)(hash % (uint)_wanderDirections.Length)];
    }

    /// <summary>Deterministic 32-bit mixer, so the same save and frame always produce the same wander path.</summary>
    private static uint Mix(uint entity, uint phase)
    {
        uint value = (entity * 0x9E3779B1u) ^ (phase * 0x85EBCA77u);
        value ^= value >> 15;
        value *= 0x2545F491u;
        value ^= value >> 13;
        return value;
    }

    private static float SquaredAttackRange(in AIComponent ai)
    {
        float attackRange = MathF.Max(ai.AttackRange, 0f);
        return attackRange * attackRange;
    }

    private static bool IsKitingRole(in AIComponent ai)
    {
        return ai.Role is EnemyRole.Skirmisher or EnemyRole.Caster;
    }

    private static float PreferredRangeOf(in AIComponent ai)
    {
        return ai.PreferredRange > 0f ? ai.PreferredRange : MathF.Max(ai.AttackRange, 0f);
    }

    private static float ChargeTriggerDistance(in AIComponent ai, bool enraged)
    {
        float preferred = ai.PreferredRange;
        float attackRange = MathF.Max(ai.AttackRange, 0f);
        float trigger = preferred > attackRange ? preferred : MathF.Max(ChargeFallbackRange, attackRange);
        return enraged ? trigger * LanternEnrageLungeRangeMultiplier : trigger;
    }

    /// <summary>True when the agent charges in a line: the Charger role or a boss with a Charge pattern (T19.1).</summary>
    private static bool IsChargeRole(in AIComponent ai)
    {
        return ai.Role == EnemyRole.Charger
            || (ai.Role == EnemyRole.Boss && ai.AttackPattern == EnemyAttackPattern.Charge);
    }

    /// <summary>True while the agent is enraged by a lit player lantern (T19.1).</summary>
    private bool IsEnraged(in AIComponent ai)
    {
        return ai.EnragesInLanternLight && _playerLanternLit;
    }

    /// <summary>Movement speed including the lantern-enrage bonus of an Ashen Inquisitor (T19.1).</summary>
    private float EnemySpeedOf(int entity, in AIComponent ai)
    {
        float speed = BaseSpeedOf(entity);
        return IsEnraged(in ai) ? speed * LanternEnrageSpeedMultiplier : speed;
    }

    /// <summary>True when any living player entity currently has a lit lantern (T19.1).</summary>
    private bool IsPlayerLanternLit()
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            if (_stealths.TryGet(players[i], out StealthComponent stealth) && stealth.IsLanternLit)
            {
                return true;
            }
        }

        return false;
    }

    private static float LeashMultiplierFor(in AIComponent ai)
    {
        return ai.GroupBehavior == EnemyGroupBehavior.Territorial ? TerritorialLeashMultiplier : LeashMultiplier;
    }

    private static float LeashRadiusFor(in AIComponent ai)
    {
        return MathF.Max(ai.AggroRange, 0f) * LeashMultiplierFor(in ai);
    }

    /// <summary>
    /// Deterministic flank approach of a pack member: each entity gets one of three slots around the target and is
    /// pushed away from nearby same-faction pack members, so a pack attacks from multiple angles and keeps spacing.
    /// </summary>
    private Vector2 PackMoveDirection(int entity, in AIComponent ai, Vector2 position, Vector2 targetPosition, Vector2 direct)
    {
        Vector2 bearing = NormalizeOrZero(position - targetPosition);

        if (bearing == Vector2.Zero)
        {
            bearing = -direct;
        }

        uint slot = (uint)entity % 3u;
        Vector2 flankBearing = slot switch
        {
            0u => RotatePackBearing(bearing, -PackFlankSin),
            1u => bearing,
            _ => RotatePackBearing(bearing, PackFlankSin),
        };
        float approachDistance = MathF.Max(ai.AttackRange, 0f) * PackApproachDistanceScale;
        Vector2 toApproach = NormalizeOrZero(targetPosition + (flankBearing * approachDistance) - position);

        if (toApproach == Vector2.Zero)
        {
            toApproach = direct;
        }

        Vector2 separation = Vector2.Zero;

        if (_factions.Contains(entity))
        {
            Faction ownFaction = _factions.Get(entity).Faction;
            ReadOnlySpan<int> agents = _ais.Entities;

            for (int i = 0; i < agents.Length; i++)
            {
                int other = agents[i];

                if (other == entity || !_transforms.Contains(other) || !_factions.Contains(other))
                {
                    continue;
                }

                if (_factions.Get(other).Faction != ownFaction)
                {
                    continue;
                }

                AIComponent otherAi = _ais.Get(other);

                if (otherAi.GroupBehavior != EnemyGroupBehavior.Pack)
                {
                    continue;
                }

                Vector2 delta = position - _transforms.Get(other).Position;
                float distanceSquared = delta.LengthSquared();

                if (distanceSquared <= 0f || distanceSquared >= PackSpacing * PackSpacing)
                {
                    continue;
                }

                float distance = MathF.Sqrt(distanceSquared);
                separation += delta / distance * (1f - (distance / PackSpacing));
            }
        }

        return NormalizeOrZero(toApproach + separation);
    }

    private static Vector2 RotatePackBearing(Vector2 value, float sin)
    {
        return new Vector2((value.X * PackFlankCos) - (value.Y * sin), (value.X * sin) + (value.Y * PackFlankCos));
    }

    private static bool CanStepInsideLeash(in AIComponent ai, Vector2 position, Vector2 direction, float speed, float step)
    {
        if (direction == Vector2.Zero || speed <= 0f || step <= 0f)
        {
            return false;
        }

        float leash = LeashRadiusFor(in ai);
        Vector2 candidate = position + (direction * speed * step);
        return (candidate - ai.SpawnOrigin).LengthSquared() <= leash * leash;
    }

    /// <summary>
    /// Writes a velocity that moves the entity along <paramref name="direction"/> but never past the spawn leash
    /// radius. Returns false when the entity is pinned at the leash boundary or cannot move.
    /// </summary>
    private bool TryMoveLeashed(int entity, in AIComponent ai, Vector2 position, Vector2 direction, float speed, float step, out Vector2 appliedVelocity)
    {
        appliedVelocity = Vector2.Zero;

        if (direction == Vector2.Zero || speed <= 0f || step <= 0f)
        {
            return false;
        }

        float leash = LeashRadiusFor(in ai);
        Vector2 candidate = position + (direction * speed * step);
        Vector2 offset = candidate - ai.SpawnOrigin;
        float offsetSquared = offset.LengthSquared();

        if (offsetSquared > leash * leash)
        {
            float length = MathF.Sqrt(offsetSquared);
            candidate = ai.SpawnOrigin + (offset / length * leash);
        }

        Vector2 delta = candidate - position;
        float deltaSquared = delta.LengthSquared();

        if (deltaSquared <= 0.0001f)
        {
            return false;
        }

        appliedVelocity = delta / MathF.Sqrt(deltaSquared) * speed;
        Move(entity, appliedVelocity);
        return true;
    }

    private bool IsTargetWithinAttackRange(int entity, in AIComponent ai, Vector2 position)
    {
        return TryGetTargetPosition(entity, in ai, out Vector2 targetPosition)
            && (targetPosition - position).LengthSquared() <= SquaredAttackRange(in ai);
    }

    private bool IsBusy(int entity)
    {
        if (!_actions.TryGet(entity, out ActionStateComponent state))
        {
            return false;
        }

        return state.CurrentPhase != ActionPhase.None || state.CurrentState == ActionState.Staggered;
    }

    private bool IsDead(int entity)
    {
        return _stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f;
    }

    private float BaseSpeedOf(int entity)
    {
        return _velocities.TryGet(entity, out VelocityComponent velocity) ? velocity.BaseSpeed : 0f;
    }

    private void Face(int entity, Vector2 direction)
    {
        if (direction == Vector2.Zero)
        {
            return;
        }

        _transforms.Get(entity).FacingDirection = direction;
    }

    private void Move(int entity, Vector2 velocity)
    {
        if (_velocities.Contains(entity))
        {
            _velocities.Get(entity).Velocity = velocity;
        }
    }

    private void StopMoving(int entity)
    {
        Move(entity, Vector2.Zero);
    }

    private static Vector2 NormalizeOrZero(Vector2 value)
    {
        return value.LengthSquared() > 0f ? Vector2.Normalize(value) : Vector2.Zero;
    }
}
