using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

/// <summary>
/// T11.3 enemy role AI: data-driven roles, ranged kiting, pack flanking, charger commitment, bruiser telegraph
/// and recovery windows, guard probability rules, territorial ambushers, leash and wall safety, and zone mixes.
/// </summary>
public sealed class EnemyRoleAITests : IDisposable
{
    private const float FrameTime = 1f / 60f;

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly ActionStateSystem _actionStates;
    private readonly AISystem _ai;
    private readonly DefenseSystem _defense;
    private readonly AnimationSystem _animation;
    private readonly ProjectileSystem _projectiles;
    private readonly List<EnemyAttackWindupEvent> _windupEvents = new();
    private readonly List<TelegraphGlintEvent> _glints = new();

    public EnemyRoleAITests()
    {
        _input = new InputService(_source);
        _actionStates = new ActionStateSystem(_entities, _input, _events);
        _ai = new AISystem(_entities);
        _defense = new DefenseSystem(_entities, _events, _input);
        _animation = new AnimationSystem(_entities, _events);
        _projectiles = new ProjectileSystem(_entities, _events);
        _events.Subscribe<EnemyAttackWindupEvent>(_windupEvents.Add);
        _events.Subscribe<TelegraphGlintEvent>(_glints.Add);
    }

    public void Dispose()
    {
        _animation.Dispose();
        _projectiles.Dispose();
        _defense.Dispose();
    }

    [Fact]
    public void ShippedEnemiesCarryDistinctRoleProfiles()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        Assert.Equal(EnemyRole.PackFlanker, enemies["DireWolf"].Role);
        Assert.Equal(EnemyGroupBehavior.Pack, enemies["DireWolf"].GroupBehavior);

        Assert.Equal(EnemyRole.Duelist, enemies["DeserterBandit"].Role);
        Assert.Equal(EnemyAttackPattern.Combo, enemies["DeserterBandit"].AttackPattern);
        Assert.True(enemies["DeserterBandit"].ComboHits >= 2);
        Assert.Equal(1f, enemies["DeserterBandit"].GuardProbability);

        Assert.Equal(EnemyRole.Skirmisher, enemies["BanditArcher"].Role);
        Assert.True(enemies["BanditArcher"].RetreatRange > 0f);
        Assert.True(enemies["BanditArcher"].RetreatRange < enemies["BanditArcher"].PreferredRange);
        Assert.True(enemies["BanditArcher"].PreferredRange < enemies["BanditArcher"].AttackRange);

        Assert.Equal(EnemyRole.Bruiser, enemies["MireGhoul"].Role);
        Assert.Equal(EnemyAttackPattern.Slam, enemies["MireGhoul"].AttackPattern);

        Assert.Equal(EnemyRole.Charger, enemies["CursedStag"].Role);
        Assert.Equal(EnemyAttackPattern.Charge, enemies["CursedStag"].AttackPattern);
        Assert.True(enemies["CursedStag"].PreferredRange > enemies["CursedStag"].AttackRange);

        Assert.Equal(EnemyRole.Caster, enemies["CultistAcolyte"].Role);
        Assert.Equal(EnemyAttackPattern.Volley, enemies["CultistAcolyte"].AttackPattern);
        Assert.True(enemies["CultistAcolyte"].ComboHits >= 2);
        Assert.Equal(15f, enemies["CultistAcolyte"].ProjectileDread);
        Assert.True(enemies["CultistAcolyte"].PreferredRange > enemies["CultistAcolyte"].RetreatRange);

        Assert.Equal(EnemyRole.Ambusher, enemies["SwampLurker"].Role);
        Assert.Equal(EnemyGroupBehavior.Territorial, enemies["SwampLurker"].GroupBehavior);
        Assert.True(enemies["SwampLurker"].GuardProbability > 0f);

        Assert.Equal(EnemyRole.Boss, enemies["TheMireSovereign"].Role);
    }

    [Fact]
    public void CreateAIComponentCopiesRoleDataAndBaseTimings()
    {
        EnemyDefinition bandit = DataLoader.LoadEnemies()["DeserterBandit"];
        Vector2 origin = new(30f, 40f);

        AIComponent ai = DataLoader.CreateAIComponent(bandit, origin);

        Assert.Equal("Duelist", ai.RoleId);
        Assert.Equal(EnemyRole.Duelist, ai.Role);
        Assert.Equal(EnemyAttackPattern.Combo, ai.AttackPattern);
        Assert.Equal(bandit.ComboHits, ai.ComboHits);
        Assert.Equal(bandit.ComboWindupScale, ai.ComboWindupScale);
        Assert.Equal(bandit.GuardProbability, ai.GuardProbability);
        Assert.Equal(bandit.WindupDuration, ai.BaseWindupDuration);
        Assert.Equal(bandit.ActiveDuration, ai.BaseActiveDuration);
        Assert.Equal(bandit.RecoveryDuration, ai.BaseRecoveryDuration);
    }

    [Fact]
    public void LegacyEnemyEntryWithoutRoleFieldsGetsSafeDefaults()
    {
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-roles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            File.WriteAllText(Path.Combine(directory, DataLoader.EnemiesFileName),
                """
                {
                  "enemies": [
                    { "id": "OldWolf", "archetype": "Beast", "maxHealth": 60, "moveSpeed": 110, "aggroRange": 220, "attackRange": 42, "windupDuration": 0.45, "activeDuration": 0.15, "recoveryDuration": 0.55, "xpReward": 25, "dropTableId": "Loot" },
                    { "id": "OldArcher", "archetype": "Human", "maxHealth": 60, "moveSpeed": 110, "aggroRange": 320, "attackRange": 200, "windupDuration": 0.45, "activeDuration": 0.15, "recoveryDuration": 0.55, "xpReward": 25, "dropTableId": "Loot" }
                  ]
                }
                """);
            List<string> warnings = new();
            IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(directory, warnings.Add);

            Assert.Empty(warnings);
            EnemyDefinition wolf = enemies["OldWolf"];
            Assert.Equal(EnemyRole.Duelist, wolf.Role);
            Assert.Equal(EnemyAttackPattern.SingleStrike, wolf.AttackPattern);
            Assert.Equal(EnemyGroupBehavior.Solo, wolf.GroupBehavior);
            Assert.Equal(wolf.AttackRange, wolf.PreferredRange);
            Assert.Equal(0f, wolf.RetreatRange);
            Assert.Equal(0f, wolf.GuardProbability);
            Assert.Equal(1, wolf.ComboHits);
            Assert.Equal(1f, wolf.ComboWindupScale);
            Assert.Equal(1f, wolf.ComboRecoveryScale);

            EnemyDefinition archer = enemies["OldArcher"];
            Assert.Equal(EnemyRole.Skirmisher, archer.Role);
            Assert.Equal(1f, archer.GuardProbability);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void UnknownRoleSkipsEnemyWithWarning()
    {
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-roles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            File.WriteAllText(Path.Combine(directory, DataLoader.EnemiesFileName),
                """
                {
                  "enemies": [
                    { "id": "Broken", "archetype": "Beast", "role": "Moonwalker", "maxHealth": 60, "moveSpeed": 110, "aggroRange": 220, "attackRange": 42, "windupDuration": 0.45, "activeDuration": 0.15, "recoveryDuration": 0.55, "xpReward": 25, "dropTableId": "Loot" }
                  ]
                }
                """);
            List<string> warnings = new();
            IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(directory, warnings.Add);

            Assert.Empty(enemies);
            Assert.Contains("unknown role", warnings[0], StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ArcherRetreatsWhenCrowdedAndShootsFromPreferredRange()
    {
        int archer = SpawnEnemy("BanditArcher", new Vector2(400f, 300f));
        CreatePlayer(new Vector2(320f, 300f));

        StepWithMovement();

        Assert.Equal(AIState.Retreat, AIOf(archer).State);
        Assert.True(VelocityOf(archer).X > 0f, "The archer must back away from a crowded target.");

        SetPosition(archer, new Vector2(400f, 300f));
        SetPosition(PlayerId(), new Vector2(230f, 300f));
        _entities.GetPool<AIComponent>().Get(archer).DecisionTimer = 0f;

        for (int i = 0; i < 120 && !HasProjectile(); i++)
        {
            StepWithMovement();
        }

        Assert.True(HasProjectile(), "The archer never fired a projectile from its preferred range.");
        Assert.Equal(0f, AProjectile().DreadOnHit);
    }

    [Fact]
    public void CasterKeepsDistanceAppliesDreadAndFiresVolleyFollowUp()
    {
        EnemyDefinition definition = DataLoader.LoadEnemies()["CultistAcolyte"];
        int caster = SpawnEnemy(definition, new Vector2(400f, 300f));
        CreatePlayer(new Vector2(300f, 300f));

        StepWithMovement();

        Assert.True(AIOf(caster).State == AIState.Retreat, "The fragile caster must back away when the target closes in.");

        SetPosition(caster, new Vector2(400f, 300f));
        SetPosition(PlayerId(), new Vector2(220f, 300f));
        _entities.GetPool<AIComponent>().Get(caster).DecisionTimer = 0f;

        for (int i = 0; i < 120 && !HasProjectile(); i++)
        {
            StepWithMovement();
        }

        Assert.True(HasProjectile(), "The caster never fired its dread volley.");
        Assert.Equal(15f, AProjectile().DreadOnHit);

        bool sawShortFollowUp = false;
        int target = PlayerId();

        for (int i = 0; i < 300 && !sawShortFollowUp; i++)
        {
            SetPosition(target, new Vector2(220f, 300f));
            _entities.GetPool<VelocityComponent>().Get(target).Velocity = Vector2.Zero;
            StepWithMovement();
            ActionStateComponent action = ActionOf(caster);

            if (action.CurrentState == ActionState.Attacking
                && action.CurrentPhase == ActionPhase.Windup
                && action.WindupDuration < definition.WindupDuration - 0.001f)
            {
                sawShortFollowUp = true;
            }
        }

        Assert.True(sawShortFollowUp, "The volley follow-up must use a shorter windup than the first shot.");
    }

    [Fact]
    public void PackWolvesTakeDifferentFlankingHeadingsAndKeepSpacing()
    {
        int first = SpawnEnemy("DireWolf", new Vector2(200f, 290f));
        int second = SpawnEnemy("DireWolf", new Vector2(200f, 310f));
        CreatePlayer(new Vector2(400f, 300f));

        StepWithMovement();

        Assert.Equal(AIState.Chase, AIOf(first).State);
        Assert.Equal(AIState.Chase, AIOf(second).State);

        Vector2 firstHeading = Vector2.Normalize(VelocityOf(first));
        Vector2 secondHeading = Vector2.Normalize(VelocityOf(second));

        Assert.True(Vector2.Dot(firstHeading, secondHeading) < 0.99f,
            "Pack members must approach from different flank angles instead of stacking on one line.");

        // Two pack members on top of each other separate instead of staying stacked.
        SetPosition(first, new Vector2(200f, 300f));
        SetPosition(second, new Vector2(201f, 300f));
        StepWithMovement();

        Vector2 separation = VelocityOf(first) - VelocityOf(second);
        Assert.True(separation != Vector2.Zero, "Overlapping pack members must push apart.");
    }

    [Fact]
    public void ChargerCommitsToItsLineAndStopsInRecovery()
    {
        int stag = SpawnEnemy("CursedStag", new Vector2(400f, 300f));
        CreatePlayer(new Vector2(250f, 300f));

        Step(FrameTime);

        Assert.Equal(AIState.Attack, AIOf(stag).State);
        Assert.True(AIOf(stag).IsCharging);
        Assert.Equal(-1f, AIOf(stag).ChargeDirection.X, 3);
        Assert.Equal(ActionPhase.Windup, ActionOf(stag).CurrentPhase);

        Step(FrameTime);

        Vector2 velocity = VelocityOf(stag);
        Assert.True(velocity.X < -200f, $"The charger must move along its locked line, got {velocity.X}.");
        Assert.Equal(0f, velocity.Y, 3);

        // The target steps sideways, but the committed charge keeps its original line.
        SetPosition(PlayerId(), new Vector2(250f, 180f));
        Step(FrameTime);

        Assert.Equal(-1f, VelocityOf(stag).X / MathF.Sqrt(VelocityOf(stag).LengthSquared()), 3);
        Assert.Equal(0f, VelocityOf(stag).Y, 3);
        Assert.True(AIOFacingOf(stag).X < -0.99f);

        for (int i = 0; i < 120 && ActionOf(stag).CurrentPhase != ActionPhase.Recovery; i++)
        {
            Step(FrameTime);
        }

        Assert.Equal(ActionPhase.Recovery, ActionOf(stag).CurrentPhase);

        Step(FrameTime);

        Assert.Equal(ActionPhase.Recovery, ActionOf(stag).CurrentPhase);
        Assert.Equal(Vector2.Zero, VelocityOf(stag));
        Assert.Equal(AIState.Attack, AIOf(stag).State);
    }

    [Fact]
    public void BruiserTelegraphsAndIsPunishableInRecovery()
    {
        EnemyDefinition definition = DataLoader.LoadEnemies()["MireGhoul"];
        int ghoul = SpawnEnemy(definition, new Vector2(400f, 300f));
        CreatePlayer(new Vector2(375f, 300f));

        Step(FrameTime);

        Assert.Equal(AIState.Attack, AIOf(ghoul).State);
        Assert.Equal(ActionState.Attacking, ActionOf(ghoul).CurrentState);
        Assert.Equal(ActionPhase.Windup, ActionOf(ghoul).CurrentPhase);
        Assert.Equal(definition.WindupDuration, ActionOf(ghoul).WindupDuration, 3);
        Assert.Contains(_windupEvents, evt => evt.EntityId == ghoul);

        for (int i = 0; i < 180 && ActionOf(ghoul).CurrentPhase != ActionPhase.Recovery; i++)
        {
            Step(FrameTime);
        }

        Assert.Equal(ActionPhase.Recovery, ActionOf(ghoul).CurrentPhase);
        Assert.Equal(definition.RecoveryDuration, ActionOf(ghoul).RecoveryDuration, 3);
        Assert.Equal(Vector2.Zero, VelocityOf(ghoul));

        int windupsAtRecovery = _windupEvents.Count;

        for (int i = 0; i < 10; i++)
        {
            Step(FrameTime);
        }

        Assert.Equal(windupsAtRecovery, _windupEvents.Count);
        Assert.Equal(ActionState.Attacking, ActionOf(ghoul).CurrentState);
    }

    [Fact]
    public void AmbusherWaitsAtAnchorAndDefendsShortLeashWithGuard()
    {
        EnemyDefinition definition = DataLoader.LoadEnemies()["SwampLurker"];
        int lurker = SpawnEnemy(definition, new Vector2(400f, 300f));

        for (int i = 0; i < 120; i++)
        {
            Step(FrameTime);
        }

        Assert.Equal(AIState.Patrol, AIOf(lurker).State);
        Assert.Equal(new Vector2(400f, 300f), TransformOf(lurker).Position);
        Assert.True(_entities.HasComponent<DefenseComponent>(lurker));

        CreatePlayer(new Vector2(350f, 300f));
        _entities.GetPool<VelocityComponent>().Get(PlayerId()).Velocity = new Vector2(180f, 0f);
        Step(FrameTime);
        _defense.Update(FrameTime);

        // Guard probability is below one, so the deterministic roll may skip frames; run several roll windows.
        bool guarded = false;
        int target = PlayerId();

        for (int i = 0; i < 600 && !guarded; i++)
        {
            SetPosition(lurker, new Vector2(400f, 300f));
            SetPosition(target, new Vector2(320f, 300f));
            _entities.GetPool<VelocityComponent>().Get(target).Velocity = Vector2.Zero;
            ref ActionStateComponent targetAction = ref _entities.GetPool<ActionStateComponent>().Get(target);
            targetAction.CurrentState = ActionState.Attacking;
            targetAction.CurrentPhase = ActionPhase.Windup;
            targetAction.PhaseTimer = 100f;
            _entities.GetPool<DefenseComponent>().Get(lurker).GuardDropRemaining = 0f;
            Step(FrameTime);
            guarded = _entities.GetPool<DefenseComponent>().Get(lurker).IsGuarding;
        }

        Assert.True(guarded, "The ambusher role must be able to raise its guard.");
    }

    [Fact]
    public void DuelistGuardRespectsProbabilityAndRules()
    {
        int bandit = SpawnEnemy("DeserterBandit", new Vector2(400f, 300f));
        int player = CreatePlayer(new Vector2(350f, 300f));
        _entities.GetPool<VelocityComponent>().Get(player).Velocity = new Vector2(180f, 0f);

        Step(FrameTime);
        _defense.Update(FrameTime);

        Assert.True(_entities.GetPool<DefenseComponent>().Get(bandit).WantsGuard);
        Assert.True(_entities.GetPool<DefenseComponent>().Get(bandit).IsGuarding);

        // A role with zero guard probability never wants its guard, even when facing a mover.
        int noGuard = _entities.CreateEntity();
        _entities.AddComponent(noGuard, new TransformComponent(new Vector2(600f, 400f), -Vector2.UnitX));
        _entities.AddComponent(noGuard, new VelocityComponent(100f));
        _entities.AddComponent(noGuard, new FactionComponent(Faction.HostileBandit));
        AIComponent ai = new("Human", new Vector2(600f, 400f), 300f, 40f)
        {
            Role = EnemyRole.Duelist,
            GuardProbability = 0f,
        };
        _entities.AddComponent(noGuard, ai);
        _entities.AddComponent(noGuard, new StatsComponent("NoGuard", DefensiveStyle.ParryBlock) { CurrentHealth = 100f, MaxHealth = 100f });
        _entities.AddComponent(noGuard, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(noGuard, new DefenseComponent(DefensiveStyle.ParryBlock) { GuardCapable = true });
        CreateHostile(new Vector2(550f, 400f), Faction.Player, new Vector2(180f, 0f));

        Step(FrameTime);
        _defense.Update(FrameTime);

        Assert.Equal(AIState.Chase, AIOf(noGuard).State);
        Assert.False(_entities.GetPool<DefenseComponent>().Get(noGuard).WantsGuard);
        Assert.False(_entities.GetPool<DefenseComponent>().Get(noGuard).IsGuarding);
    }

    [Fact]
    public void FactionHostilityOverridesPlayerAwarenessGating()
    {
        int bandit = SpawnEnemy("DeserterBandit", new Vector2(400f, 300f), aware: false);
        int player = CreatePlayer(new Vector2(380f, 300f));
        int monster = CreateHostile(new Vector2(410f, 300f), Faction.HostileMonster, Vector2.Zero);

        Step(FrameTime);

        Assert.True(AIOf(bandit).State is AIState.Chase or AIState.Attack);
        Assert.Equal(monster, AIOf(bandit).TargetEntityId);
        Assert.NotEqual(player, AIOf(bandit).TargetEntityId);
    }

    [Fact]
    public void RetreatNeverLeavesLeashOrClipsThroughWallsAndStillFightsBack()
    {
        int archer = SpawnEnemy("BanditArcher", new Vector2(400f, 300f));
        CreatePlayer(new Vector2(350f, 300f));

        int wall = _entities.CreateEntity();
        _entities.AddComponent(wall, new TransformComponent(new Vector2(480f, 300f)));
        _entities.AddComponent(wall, new ColliderComponent(60, 240, isSolid: true));

        CollisionSystem collision = new(_entities);
        float maxX = float.MinValue;
        bool sawAttack = false;
        bool sawRetreat = false;
        float leash = DataLoader.LoadEnemies()["BanditArcher"].AggroRange * AISystem.LeashMultiplier;

        for (int i = 0; i < 360; i++)
        {
            _source.Keyboard = new KeyboardState();
            _input.Update();
            _ai.Update(FrameTime);
            _actionStates.Update(FrameTime);
            _defense.Update(FrameTime);
            collision.Update(FrameTime);

            Vector2 position = TransformOf(archer).Position;
            maxX = MathF.Max(maxX, position.X);
            sawRetreat |= AIOf(archer).State == AIState.Retreat;
            sawAttack |= AIOf(archer).State == AIState.Attack;
            Assert.True(Vector2.Distance(position, new Vector2(400f, 300f)) <= leash + 1f,
                "The archer left its spawn leash.");
            Assert.True(position.X <= 434.5f,
                $"The archer clipped through the wall at x={position.X}.");
        }

        Assert.True(sawRetreat);
        Assert.True(sawAttack, "A wall-pinned ranged enemy must fight back instead of looping in retreat.");
        Assert.True(maxX < 450f);
    }

    [Fact]
    public void EveryRolePublishesWindupAndGlintTelegraph()
    {
        IReadOnlyDictionary<string, EnemyDefinition> definitions = DataLoader.LoadEnemies();

        foreach (EnemyDefinition definition in definitions.Values)
        {
            using EnemyRoleAITests arena = new();
            Vector2 origin = new(400f, 300f);
            Vector2 targetOffset = definition.Role switch
            {
                EnemyRole.Skirmisher => new Vector2(-170f, 0f),
                EnemyRole.Caster => new Vector2(-180f, 0f),
                EnemyRole.Charger => new Vector2(-(definition.PreferredRange - 10f), 0f),
                _ => new Vector2(-(definition.AttackRange * 0.5f), 0f),
            };

            int enemy = arena.SpawnEnemy(definition, origin);
            arena.CreatePlayer(origin + targetOffset);

            bool expectsGlint = arena._entities.HasComponent<VisualTransformComponent>(enemy);

            for (int i = 0; i < 180 && (arena._windupEvents.Count == 0 || (expectsGlint && arena._glints.Count == 0)); i++)
            {
                arena.Step(FrameTime);
                arena.PositionTargets(origin + targetOffset, enemy);
            }

            Assert.True(arena._windupEvents.Count > 0,
                $"Enemy '{definition.Id}' never published an attack windup telegraph.");

            if (expectsGlint)
            {
                Assert.True(arena._glints.Count > 0,
                    $"Enemy '{definition.Id}' never published a glint telegraph.");
            }
        }
    }

    [Fact]
    public void ZoneSpawnCandidatesCoverRoleVariety()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();

        List<EnemyDefinition> woods = ZoneLoaderService.BuildSpawnCandidates(zones["CursedWoods"], enemies);
        List<EnemyDefinition> swamp = ZoneLoaderService.BuildSpawnCandidates(zones["AshSwamp"], enemies);

        Assert.True(woods.Count >= 5, "CursedWoods must offer the full forest role roster.");
        Assert.Contains(woods, enemy => enemy.Role == EnemyRole.PackFlanker);
        Assert.Contains(woods, enemy => enemy.Role == EnemyRole.Skirmisher);
        Assert.Contains(woods, enemy => enemy.Role == EnemyRole.Duelist);
        Assert.Contains(woods, enemy => enemy.Role == EnemyRole.Charger);
        Assert.Contains(woods, enemy => enemy.Role == EnemyRole.Caster);

        Assert.True(swamp.Count >= 4, "AshSwamp must offer casters, brutes, ambushers and pack beasts.");
        Assert.Contains(swamp, enemy => enemy.Role == EnemyRole.Caster);
        Assert.Contains(swamp, enemy => enemy.Role == EnemyRole.Bruiser);
        Assert.Contains(swamp, enemy => enemy.Role == EnemyRole.Ambusher);
        Assert.Contains(swamp, enemy => enemy.Role == EnemyRole.PackFlanker);

        // The authored maps carry at least six enemy markers per hostile zone, so every role package has room
        // to appear in a run; DataIntegrityTests locks the authored spawn counts.
        Assert.True(zones["CursedWoods"].EnemyWeights[EnemyArchetype.Beast] > 0);
        Assert.True(zones["CursedWoods"].EnemyWeights[EnemyArchetype.Human] > 0);
        Assert.True(zones["AshSwamp"].EnemyWeights[EnemyArchetype.Monster] > 0);
        Assert.True(zones["AshSwamp"].EnemyWeights[EnemyArchetype.Beast] > 0);
        Assert.True(zones["AshSwamp"].EnemyWeights[EnemyArchetype.Human] > 0);
    }

    private void Step(float dt)
    {
        _source.Keyboard = new KeyboardState();
        _input.Update();
        _ai.Update(dt);
        _actionStates.Update(dt);
        _defense.Update(dt);
        _animation.Update(dt);
        _projectiles.Update(dt);
    }

    private void StepWithMovement(float dt = FrameTime)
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

    private void PositionTargets(Vector2 position, int keepEnemy)
    {
        ReadOnlySpan<int> factions = _entities.GetPool<FactionComponent>().Entities;

        for (int i = 0; i < factions.Length; i++)
        {
            int entity = factions[i];

            if (entity != keepEnemy && _entities.GetPool<FactionComponent>().Get(entity).Faction == Faction.Player)
            {
                _entities.GetPool<TransformComponent>().Get(entity).Position = position;
            }
        }
    }

    private int SpawnEnemy(string enemyId, Vector2 position, bool aware = true)
    {
        return SpawnEnemy(DataLoader.LoadEnemies()[enemyId], position, aware);
    }

    private int SpawnEnemy(EnemyDefinition definition, Vector2 position, bool aware = true)
    {
        int enemy = DataLoader.SpawnEnemy(_entities, definition, position);

        if (aware)
        {
            SetAware(enemy);
        }

        return enemy;
    }

    private int CreatePlayer(Vector2 position)
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(position));
        _entities.AddComponent(player, new VelocityComponent(180f));
        _entities.AddComponent(player, new FactionComponent(Faction.Player));
        _entities.AddComponent(player, new StatsComponent("Dummy", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 1000f,
            MaxHealth = 1000f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
        });
        _entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        return player;
    }

    private int CreateHostile(Vector2 position, Faction faction, Vector2 velocity)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(position));
        _entities.AddComponent(entity, new VelocityComponent(100f) { Velocity = velocity });
        _entities.AddComponent(entity, new FactionComponent(faction));
        _entities.AddComponent(entity, new StatsComponent("Dummy", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        _entities.AddComponent(entity, new ActionStateComponent(ActionPhase.None));
        return entity;
    }

    private void SetAware(int entity)
    {
        ComponentPool<DetectionComponent> detections = _entities.GetPool<DetectionComponent>();

        if (detections.Contains(entity))
        {
            detections.Get(entity).AwarenessMeter = DetectionComponent.MaxAwareness;
        }

        ComponentPool<FactionComponent> factions = _entities.GetPool<FactionComponent>();

        if (factions.Contains(entity))
        {
            factions.Get(entity).IsUnaware = false;
        }

        ComponentPool<AIComponent> ais = _entities.GetPool<AIComponent>();

        if (ais.Contains(entity))
        {
            ais.Get(entity).DecisionTimer = 0f;
        }
    }

    private int PlayerId()
    {
        ReadOnlySpan<int> factions = _entities.GetPool<FactionComponent>().Entities;

        for (int i = 0; i < factions.Length; i++)
        {
            if (_entities.GetPool<FactionComponent>().Get(factions[i]).Faction == Faction.Player)
            {
                return factions[i];
            }
        }

        throw new InvalidOperationException("No player entity exists.");
    }

    private bool HasProjectile()
    {
        return _entities.GetPool<ProjectileComponent>().Entities.Length > 0;
    }

    private ProjectileComponent AProjectile()
    {
        ComponentPool<ProjectileComponent> projectiles = _entities.GetPool<ProjectileComponent>();
        return projectiles.Get(projectiles.Entities[0]);
    }

    private void SetPosition(int entity, Vector2 position)
    {
        _entities.GetPool<TransformComponent>().Get(entity).Position = position;

        if (_entities.GetPool<AIComponent>().Contains(entity))
        {
            _entities.GetPool<AIComponent>().Get(entity).LastPosition = position;
        }
    }

    private AIComponent AIOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out AIComponent ai));
        return ai;
    }

    private Vector2 AIOFacingOf(int entity)
    {
        return _entities.GetPool<TransformComponent>().Get(entity).FacingDirection;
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
