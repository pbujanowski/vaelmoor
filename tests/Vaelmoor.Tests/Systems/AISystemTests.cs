using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class AISystemTests
{
    private const float FrameTime = 1f / 60f;

    private readonly EntityManager _entities = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly ActionStateSystem _actionStates;
    private readonly AISystem _system;

    public AISystemTests()
    {
        _input = new InputService(_source);
        _actionStates = new ActionStateSystem(_entities, _input);
        _system = new AISystem(_entities, _actionStates);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new AISystem(null!, _actionStates));
        Assert.Throws<ArgumentNullException>(() => new AISystem(_entities, null!));
    }

    [Fact]
    public void PatrollerWithoutHostilesStaysPatrolAndStaysNearSpawn()
    {
        int agent = CreateAgent(new Vector2(500f, 500f), Faction.HostileBeast);

        for (int i = 0; i < 400; i++)
        {
            StepWithMovement(FrameTime);
        }

        Assert.Equal(AIState.Patrol, AIOf(agent).State);
        Assert.Null(AIOf(agent).TargetEntityId);

        float distance = Vector2.Distance(new Vector2(500f, 500f), TransformOf(agent).Position);
        Assert.True(distance <= AISystem.WanderRadius + 2f, $"Patroller drifted {distance} pixels from its spawn.");
    }

    [Fact]
    public void PatrolAcquiresNearestHostile()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBandit, aggroRange: 300f);
        int far = CreateTarget(new Vector2(200f, 0f), Faction.HostileMonster);
        int near = CreateTarget(new Vector2(100f, 0f), Faction.HostileBeast);

        Step(FrameTime);

        Assert.Equal(AIState.Chase, AIOf(agent).State);
        Assert.Equal(near, AIOf(agent).TargetEntityId);
        Assert.NotEqual(far, AIOf(agent).TargetEntityId);
    }

    [Theory]
    [InlineData(Faction.HostileBeast, Faction.HostileBandit)]
    [InlineData(Faction.HostileBandit, Faction.HostileMonster)]
    [InlineData(Faction.HostileMonster, Faction.HostileBeast)]
    [InlineData(Faction.HostileBandit, Faction.Player)]
    [InlineData(Faction.Player, Faction.HostileBeast)]
    public void AnyHostileFactionIsTargeted(Faction agentFaction, Faction targetFaction)
    {
        int agent = CreateAgent(Vector2.Zero, agentFaction);
        CreateTarget(new Vector2(60f, 0f), targetFaction);

        Step(FrameTime);

        Assert.Equal(AIState.Chase, AIOf(agent).State);
    }

    [Theory]
    [InlineData(Faction.HostileBandit, Faction.HostileBandit)]
    [InlineData(Faction.HostileBeast, Faction.NeutralNPC)]
    [InlineData(Faction.NeutralNPC, Faction.Player)]
    public void FriendsAndNeutralsAreNotTargeted(Faction agentFaction, Faction targetFaction)
    {
        int agent = CreateAgent(Vector2.Zero, agentFaction);
        CreateTarget(new Vector2(40f, 0f), targetFaction);

        Step(FrameTime);

        Assert.Equal(AIState.Patrol, AIOf(agent).State);
        Assert.Null(AIOf(agent).TargetEntityId);
    }

    [Fact]
    public void DeadTargetIsNotAcquired()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast);
        int target = CreateTarget(new Vector2(50f, 0f), Faction.HostileBandit, health: 0f);

        Step(FrameTime);

        Assert.Equal(AIState.Patrol, AIOf(agent).State);
        Assert.Null(AIOf(agent).TargetEntityId);
        Assert.True(VelocityOf(agent).Length() <= 100f);
        Assert.Equal(0f, StatsOf(target).CurrentHealth);
    }

    [Fact]
    public void ChaseMovesAndFacesTheTarget()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, aggroRange: 220f, attackRange: 40f, speed: 100f);
        CreateTarget(new Vector2(200f, 0f), Faction.Player);

        Step(FrameTime);

        Assert.Equal(AIState.Chase, AIOf(agent).State);

        Vector2 velocity = VelocityOf(agent);
        Assert.Equal(100f, velocity.X, 3);
        Assert.Equal(0f, velocity.Y, 3);
        Assert.Equal(1f, TransformOf(agent).FacingDirection.X, 3);
    }

    [Fact]
    public void ChaseDropsATargetBeyondTheLeashAndReturns()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, aggroRange: 100f, attackRange: 30f);
        int target = CreateTarget(new Vector2(80f, 0f), Faction.Player);

        Step(FrameTime);
        Assert.Equal(AIState.Chase, AIOf(agent).State);

        SetPosition(target, new Vector2(100f * AISystem.LeashMultiplier + 5f, 0f));
        Step(FrameTime);

        Assert.Equal(AIState.Return, AIOf(agent).State);
        Assert.Null(AIOf(agent).TargetEntityId);
    }

    [Fact]
    public void ChaseDropsATargetThatDies()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast);
        int target = CreateTarget(new Vector2(100f, 0f), Faction.Player);

        Step(FrameTime);
        Assert.Equal(AIState.Chase, AIOf(agent).State);

        Kill(target);
        Step(FrameTime);

        Assert.Equal(AIState.Return, AIOf(agent).State);
        Assert.Null(AIOf(agent).TargetEntityId);
    }

    [Fact]
    public void AttackStartsTelegraphedSwingAndStopsMovement()
    {
        int swingOrigin = CreateTarget(new Vector2(30f, 0f), Faction.Player);
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, aggroRange: 220f, attackRange: 40f, speed: 100f);

        Step(FrameTime);

        Assert.Equal(AIState.Attack, AIOf(agent).State);
        Assert.Equal(0f, VelocityOf(agent).LengthSquared());

        ActionStateComponent action = ActionOf(agent);
        Assert.Equal(ActionState.Attacking, action.CurrentState);
        Assert.Equal(ActionPhase.Windup, action.CurrentPhase);
        Assert.Equal(1f, TransformOf(agent).FacingDirection.X, 3);
        Assert.Equal(swingOrigin, AIOf(agent).TargetEntityId);
    }

    [Fact]
    public void FacingIsLockedOnceTheSwingStarts()
    {
        int target = CreateTarget(new Vector2(30f, 0f), Faction.Player);
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, attackRange: 40f);

        Step(FrameTime);
        Assert.Equal(ActionPhase.Windup, ActionOf(agent).CurrentPhase);

        SetPosition(target, new Vector2(0f, 25f));
        Step(FrameTime);

        Assert.Equal(1f, TransformOf(agent).FacingDirection.X, 3);
        Assert.Equal(0f, TransformOf(agent).FacingDirection.Y, 3);
    }

    [Fact]
    public void AttackerKeepsSwingingWhileTheTargetStaysInRange()
    {
        CreateTarget(new Vector2(30f, 0f), Faction.Player);
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, attackRange: 40f);

        int swings = 0;
        ActionState previous = ActionOf(agent).CurrentState;

        for (int i = 0; i < 90; i++)
        {
            Step(FrameTime);

            ActionState current = ActionOf(agent).CurrentState;

            if (current == ActionState.Attacking && previous != ActionState.Attacking)
            {
                swings++;
            }

            previous = current;
        }

        Assert.True(swings >= 2, $"Expected at least two swings in 1.5 seconds, saw {swings}.");
    }

    [Fact]
    public void StaggeredAttackerDoesNotStartASwing()
    {
        CreateTarget(new Vector2(30f, 0f), Faction.Player);
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, attackRange: 40f);
        _entities.GetPool<ActionStateComponent>().Get(agent).CurrentState = ActionState.Staggered;
        _entities.GetPool<ActionStateComponent>().Get(agent).PhaseTimer = 1f;

        Step(FrameTime);

        Assert.Equal(ActionState.Staggered, ActionOf(agent).CurrentState);
        Assert.Equal(ActionPhase.None, ActionOf(agent).CurrentPhase);
    }

    [Fact]
    public void HittingChantingCultistInterruptsCastAndStaggersIt()
    {
        EnemyDefinition definition = DataLoader.LoadEnemies()["CultistAcolyte"];
        int cultist = DataLoader.SpawnEnemy(_entities, definition, new Vector2(200f, 200f));
        _entities.GetPool<DetectionComponent>().Get(cultist).AwarenessMeter = DetectionComponent.MaxAwareness;
        _entities.GetPool<FactionComponent>().Get(cultist).IsUnaware = false;
        _entities.GetPool<AIComponent>().Get(cultist).DecisionTimer = 0f;
        CreateTarget(new Vector2(345f, 200f), Faction.Player, health: 1000f);

        Step(FrameTime);

        Assert.Equal(AIState.Incantation, AIOf(cultist).State);
        Assert.Equal(ActionState.Attacking, ActionOf(cultist).CurrentState);
        Assert.Equal(ActionPhase.Windup, ActionOf(cultist).CurrentPhase);

        // A hit during the incantation drops health and must cancel the cast immediately.
        _entities.GetPool<StatsComponent>().Get(cultist).CurrentHealth -= 10f;
        Step(FrameTime);

        Assert.Equal(AIState.Chase, AIOf(cultist).State);
        ActionStateComponent action = ActionOf(cultist);
        Assert.Equal(ActionState.Staggered, action.CurrentState);
        Assert.InRange(action.PhaseTimer, AISystem.IncantationStaggerDuration - FrameTime - 0.001f, AISystem.IncantationStaggerDuration);
        Assert.Equal(0f, AIOf(cultist).IncantationRemaining);
        Assert.Equal(0, _entities.GetPool<DreadTotemComponent>().Entities.Length);
    }

    [Fact]
    public void DreadTotemRaisesPlayerDreadInsideAuraAndStopsWhenDestroyed()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new TransformComponent(new Vector2(300f, 300f)));
        _entities.AddComponent(player, new FactionComponent(Faction.Player));
        _entities.AddComponent(player, new StealthComponent());
        _entities.AddComponent(player, new StatsComponent("Dummy", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentDread = 10f,
        });
        StealthSystem stealth = new(_entities, _input);

        int totem = _entities.CreateEntity();
        _entities.AddComponent(totem, new TransformComponent(new Vector2(400f, 300f)));
        _entities.AddComponent(totem, new FactionComponent(Faction.HostileBandit));
        _entities.AddComponent(totem, new StatsComponent("DreadTotem", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = AISystem.TotemMaxHealth,
            MaxHealth = AISystem.TotemMaxHealth,
        });
        _entities.AddComponent(totem, new DreadTotemComponent(AISystem.TotemAuraRadius, AISystem.TotemDreadPerSecond));

        for (int i = 0; i < 60; i++)
        {
            _source.Keyboard = new KeyboardState();
            _input.Update();
            stealth.Update(FrameTime);
        }

        float insideAura = StatsOf(player).CurrentDread;
        Assert.InRange(insideAura, 14.4f, 14.6f);

        // Outside the 120u aura the totem adds nothing.
        SetPosition(player, new Vector2(600f, 300f));

        for (int i = 0; i < 60; i++)
        {
            _source.Keyboard = new KeyboardState();
            _input.Update();
            stealth.Update(FrameTime);
        }

        Assert.Equal(insideAura, StatsOf(player).CurrentDread, 3);

        // Back inside, but the smashed totem stops radiating.
        SetPosition(player, new Vector2(300f, 300f));
        _entities.GetPool<StatsComponent>().Get(totem).CurrentHealth = 0f;
        float beforeDestroy = StatsOf(player).CurrentDread;

        for (int i = 0; i < 60; i++)
        {
            _source.Keyboard = new KeyboardState();
            _input.Update();
            stealth.Update(FrameTime);
        }

        Assert.Equal(beforeDestroy, StatsOf(player).CurrentDread, 3);
    }

    [Fact]
    public void DeadAgentDoesNotAct()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast);
        CreateTarget(new Vector2(30f, 0f), Faction.Player);
        _entities.AddComponent(agent, new StatsComponent("Dummy", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 100f,
        });

        Step(FrameTime);

        Assert.Equal(AIState.Patrol, AIOf(agent).State);
        Assert.Equal(Vector2.Zero, VelocityOf(agent));
    }

    [Fact]
    public void ReturnWalksHomeAndResumesPatrol()
    {
        int agent = CreateAgent(new Vector2(150f, 0f), Faction.HostileBeast, speed: 100f);
        _entities.GetPool<AIComponent>().Get(agent).SpawnOrigin = Vector2.Zero;
        _entities.GetPool<AIComponent>().Get(agent).State = AIState.Return;

        for (int i = 0; i < 300 && AIOf(agent).State == AIState.Return; i++)
        {
            StepWithMovement(FrameTime);
        }

        Assert.Equal(AIState.Patrol, AIOf(agent).State);

        float distance = TransformOf(agent).Position.Length();
        Assert.True(distance <= AISystem.ReturnTolerance + 2f, $"Agent stopped {distance} pixels from its spawn.");
    }

    [Fact]
    public void ReturningAgentCanReacquireAHostileTarget()
    {
        int agent = CreateAgent(new Vector2(150f, 0f), Faction.HostileBeast);
        _entities.GetPool<AIComponent>().Get(agent).SpawnOrigin = Vector2.Zero;
        _entities.GetPool<AIComponent>().Get(agent).State = AIState.Return;
        CreateTarget(new Vector2(160f, 0f), Faction.Player);

        Step(FrameTime);

        Assert.Equal(AIState.Chase, AIOf(agent).State);
    }

    [Fact]
    public void ChaseDropsATargetThatWasDestroyed()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast);
        int target = CreateTarget(new Vector2(100f, 0f), Faction.Player);

        Step(FrameTime);
        Assert.Equal(AIState.Chase, AIOf(agent).State);

        Assert.True(_entities.DestroyEntity(target));
        Step(FrameTime);

        Assert.Equal(AIState.Return, AIOf(agent).State);
        Assert.Null(AIOf(agent).TargetEntityId);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-50f)]
    public void NonPositiveAggroRangeNeverAcquires(float aggroRange)
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, aggroRange: aggroRange);
        CreateTarget(new Vector2(10f, 0f), Faction.Player);

        Step(FrameTime);

        Assert.Equal(AIState.Patrol, AIOf(agent).State);
        Assert.Null(AIOf(agent).TargetEntityId);
    }

    [Fact]
    public void TargetWithoutTransformIsNeitherAcquiredNorChased()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast);
        int target = CreateTarget(new Vector2(50f, 0f), Faction.Player);
        _entities.RemoveComponent<TransformComponent>(target);

        Step(FrameTime);

        Assert.Equal(AIState.Patrol, AIOf(agent).State);
        Assert.Null(AIOf(agent).TargetEntityId);
    }

    [Fact]
    public void AgentWithoutTransformOrVelocityDoesNotThrow()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast);
        CreateTarget(new Vector2(30f, 0f), Faction.Player);
        _entities.RemoveComponent<VelocityComponent>(agent);
        _entities.RemoveComponent<TransformComponent>(agent);

        Step(FrameTime);

        Assert.Equal(AIState.Patrol, AIOf(agent).State);
    }

    [Fact]
    public void AttackerWithoutActionStateStaysPutAndDoesNotThrow()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, attackRange: 40f);
        CreateTarget(new Vector2(30f, 0f), Faction.Player);
        _entities.RemoveComponent<ActionStateComponent>(agent);

        Step(FrameTime);

        Assert.Equal(AIState.Attack, AIOf(agent).State);
        Assert.Equal(Vector2.Zero, VelocityOf(agent));
    }

    [Fact]
    public void DetectionComponentGatesPlayerAggroUntilAwarenessIsFull()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, aggroRange: 300f);
        _entities.AddComponent(agent, new DetectionComponent(300f, 0f));
        CreateTarget(new Vector2(50f, 0f), Faction.Player);

        Step(FrameTime);

        Assert.Equal(AIState.Patrol, AIOf(agent).State);
        Assert.Null(AIOf(agent).TargetEntityId);

        _entities.GetPool<DetectionComponent>().Get(agent).AwarenessMeter = DetectionComponent.MaxAwareness;
        _entities.GetPool<AIComponent>().Get(agent).DecisionTimer = 0f;
        Step(FrameTime);

        Assert.Equal(AIState.Chase, AIOf(agent).State);
    }

    [Fact]
    public void DetectionComponentDoesNotGateOtherHostileFactions()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, aggroRange: 300f);
        _entities.AddComponent(agent, new DetectionComponent(300f, 0f));
        CreateTarget(new Vector2(50f, 0f), Faction.HostileMonster);

        Step(FrameTime);

        Assert.Equal(AIState.Chase, AIOf(agent).State);
    }

    [Fact]
    public void PerceptionIsThrottledUntilTheDecisionTimerExpires()
    {
        int agent = CreateAgent(Vector2.Zero, Faction.HostileBeast, aggroRange: 300f);

        Step(FrameTime);
        Assert.Equal(AIState.Patrol, AIOf(agent).State);

        CreateTarget(new Vector2(50f, 0f), Faction.Player);

        for (int i = 0; i < 5; i++)
        {
            Step(FrameTime);
        }

        Assert.Equal(AIState.Patrol, AIOf(agent).State);

        for (int i = 0; i < 60 && AIOf(agent).State == AIState.Patrol; i++)
        {
            Step(FrameTime);
        }

        Assert.Equal(AIState.Chase, AIOf(agent).State);
    }

    [Fact]
    public void NpcRoutineCyclesBetweenWorkAndWalkWaypoints()
    {
        EntityManager entities = new();
        NpcRoutineSystem routines = new(entities);
        int npc = CreateRoutineNpc(entities, Vector2.Zero, new Vector2(120f, 0f), pauseDuration: 0.5f, walkSpeed: 60f);

        Assert.True(RoutineOf(entities, npc).IsWorking);

        StepRoutineWithCollision(entities, routines, 20);
        Assert.True(RoutineOf(entities, npc).IsWorking);

        StepRoutineWithCollision(entities, routines, 20);
        Assert.False(RoutineOf(entities, npc).IsWorking);
        Assert.True(RoutineOf(entities, npc).IsWalkingToSecondary);

        StepRoutineWithCollision(entities, routines, 150);
        Assert.False(RoutineOf(entities, npc).IsWalkingToSecondary);
        Assert.True(TransformOf(entities, npc).Position.X > 60f);

        StepRoutineWithCollision(entities, routines, 100);
        Assert.True(RoutineOf(entities, npc).IsWorking);
        Assert.True(Vector2.Distance(TransformOf(entities, npc).Position, Vector2.Zero) <= NpcRoutineSystem.ArrivalTolerance + 6f);
    }

    [Fact]
    public void NpcRoutinePausesAndFacesPlayerWithinRange()
    {
        EntityManager entities = new();
        NpcRoutineSystem routines = new(entities);
        int npc = CreateRoutineNpc(entities, Vector2.Zero, new Vector2(120f, 0f), pauseDuration: 5f, walkSpeed: 60f);
        CreateRoutinePlayer(entities, new Vector2(60f, 0f));

        for (int i = 0; i < 10; i++)
        {
            routines.Update(FrameTime);
        }

        TransformComponent transform = TransformOf(entities, npc);
        Assert.Equal(1f, transform.FacingDirection.X, 3);
        Assert.Equal(0f, transform.FacingDirection.Y, 3);
        Assert.Equal(0f, entities.GetPool<VelocityComponent>().Get(npc).Velocity.LengthSquared());
        Assert.True(RoutineOf(entities, npc).IsWorking);
    }

    [Fact]
    public void NpcRoutineUpdateAllocatesNoHeapBytes()
    {
        EntityManager entities = new();
        NpcRoutineSystem routines = new(entities);
        CreateRoutineNpc(entities, Vector2.Zero, new Vector2(120f, 0f), pauseDuration: 0.25f, walkSpeed: 60f);
        CreateRoutinePlayer(entities, new Vector2(400f, 0f));

        for (int i = 0; i < 10; i++)
        {
            routines.Update(FrameTime);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 100; i++)
        {
            routines.Update(FrameTime);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    private static void StepRoutineWithCollision(EntityManager entities, NpcRoutineSystem routines, int frames)
    {
        CollisionSystem collision = new(entities);

        for (int i = 0; i < frames; i++)
        {
            routines.Update(FrameTime);
            collision.Update(FrameTime);
        }
    }

    private static int CreateRoutineNpc(
        EntityManager entities,
        Vector2 home,
        Vector2 secondary,
        float pauseDuration,
        float walkSpeed)
    {
        int npc = entities.CreateEntity();
        entities.AddComponent(npc, new TransformComponent(home, Vector2.UnitY));
        entities.AddComponent(npc, new VelocityComponent(walkSpeed));
        entities.AddComponent(npc, new FactionComponent(Faction.NeutralNPC));
        entities.AddComponent(npc, new ColliderComponent(28, 24, isSolid: true));
        entities.AddComponent(npc, new NPCComponent("Tester", "npc.tester.name", string.Empty));
        entities.AddComponent(npc, new NpcRoutineComponent(home, secondary, Vector2.UnitY, pauseDuration, walkSpeed));
        return npc;
    }

    private static void CreateRoutinePlayer(EntityManager entities, Vector2 position)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(position));
        entities.AddComponent(player, new VelocityComponent(100f));
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StatsComponent("Tester", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
    }

    private static TransformComponent TransformOf(EntityManager entities, int entity)
    {
        Assert.True(entities.TryGetComponent(entity, out TransformComponent transform));
        return transform;
    }

    private static NpcRoutineComponent RoutineOf(EntityManager entities, int entity)
    {
        Assert.True(entities.TryGetComponent(entity, out NpcRoutineComponent routine));
        return routine;
    }

    private void Step(float dt)
    {
        _source.Keyboard = new KeyboardState();
        _input.Update();
        _system.Update(dt);
        _actionStates.Update(dt);
    }

    /// <summary>Runs one AI frame and integrates the velocities like the movement and collision systems do.</summary>
    private void StepWithMovement(float dt)
    {
        Step(dt);

        ComponentPool<TransformComponent> transforms = _entities.GetPool<TransformComponent>();
        ComponentPool<VelocityComponent> velocities = _entities.GetPool<VelocityComponent>();
        ReadOnlySpan<int> movers = velocities.Entities;

        for (int i = 0; i < movers.Length; i++)
        {
            int entity = movers[i];

            if (transforms.Contains(entity))
            {
                transforms.Get(entity).Position += velocities.Get(entity).Velocity * dt;
            }
        }
    }

    private int CreateAgent(
        Vector2 position,
        Faction faction,
        float aggroRange = 220f,
        float attackRange = 40f,
        float speed = 100f)
    {
        int agent = _entities.CreateEntity();

        _entities.AddComponent(agent, new TransformComponent(position));
        _entities.AddComponent(agent, new VelocityComponent(speed));
        _entities.AddComponent(agent, new FactionComponent(faction));
        _entities.AddComponent(agent, new AIComponent("Beast", position, aggroRange, attackRange));
        _entities.AddComponent(agent, new ActionStateComponent(ActionPhase.None));

        return agent;
    }

    private int CreateTarget(Vector2 position, Faction faction, float health = 100f)
    {
        int target = _entities.CreateEntity();

        _entities.AddComponent(target, new TransformComponent(position));
        _entities.AddComponent(target, new VelocityComponent(100f));
        _entities.AddComponent(target, new FactionComponent(faction));
        _entities.AddComponent(target, new StatsComponent("Dummy", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = health,
            MaxHealth = 100f,
        });

        return target;
    }

    private void SetPosition(int entity, Vector2 position)
    {
        _entities.GetPool<TransformComponent>().Get(entity).Position = position;
    }

    private void Kill(int entity)
    {
        _entities.GetPool<StatsComponent>().Get(entity).CurrentHealth = 0f;
    }

    private AIComponent AIOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out AIComponent ai));
        return ai;
    }

    private TransformComponent TransformOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out TransformComponent transform));
        return transform;
    }

    private Vector2 VelocityOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out VelocityComponent velocity));
        return velocity.Velocity;
    }

    private ActionStateComponent ActionOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out ActionStateComponent action));
        return action;
    }

    private StatsComponent StatsOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out StatsComponent stats));
        return stats;
    }

    private sealed class FakeInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }

        public MouseState Mouse { get; set; }

        public GamePadState GamePad { get; set; }

        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = Keyboard,
                Mouse = Mouse,
                GamePad = GamePad,
            };
        }
    }
}
