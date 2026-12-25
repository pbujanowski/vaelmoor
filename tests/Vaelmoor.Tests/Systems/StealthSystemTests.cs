using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class StealthSystemTests
{
    private const float FrameTime = 1f / 60f;

    private readonly EntityManager _entities = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly ActionStateSystem _actionStates;
    private readonly MovementSystem _movement;
    private readonly StealthSystem _system;

    public StealthSystemTests()
    {
        _input = new InputService(_source);
        _actionStates = new ActionStateSystem(_entities, _input);
        _movement = new MovementSystem(_entities, _input);
        _system = new StealthSystem(_entities, _input);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new StealthSystem(null!, _input));
        Assert.Throws<ArgumentNullException>(() => new StealthSystem(_entities, null!));
    }

    [Fact]
    public void CrouchPressTogglesCrouchAndHalvesVisibility()
    {
        int player = CreatePlayer(Vector2.Zero);

        StepWithKeys(FrameTime, Keys.C);
        Assert.True(StealthOf(player).IsCrouching);
        Assert.Equal(
            StealthComponent.LanternUnlitVisibilityMultiplier * StealthComponent.CrouchVisibilityMultiplier,
            StealthOf(player).VisibilityMultiplier,
            3);

        Step(FrameTime);
        StepWithKeys(FrameTime, Keys.C);

        Assert.False(StealthOf(player).IsCrouching);
        Assert.Equal(StealthComponent.LanternUnlitVisibilityMultiplier, StealthOf(player).VisibilityMultiplier, 3);
    }

    [Fact]
    public void LanternPressTogglesTheLanternAndDoublesVisibility()
    {
        int player = CreatePlayer(Vector2.Zero);

        StepWithKeys(FrameTime, Keys.F);

        Assert.True(StealthOf(player).IsLanternLit);
        Assert.Equal(StealthComponent.LanternLitVisibilityMultiplier, StealthOf(player).VisibilityMultiplier, 3);

        Step(FrameTime);
        StepWithKeys(FrameTime, Keys.F);

        Assert.False(StealthOf(player).IsLanternLit);
        Assert.Equal(StealthComponent.LanternUnlitVisibilityMultiplier, StealthOf(player).VisibilityMultiplier, 3);
    }

    [Fact]
    public void CrouchAndLanternVisibilityStack()
    {
        int player = CreatePlayer(Vector2.Zero);

        StepWithKeys(FrameTime, Keys.C);
        StepWithKeys(FrameTime, Keys.F);

        StealthComponent stealth = StealthOf(player);
        Assert.True(stealth.IsCrouching);
        Assert.True(stealth.IsLanternLit);
        Assert.Equal(1f, stealth.VisibilityMultiplier, 3);
    }

    [Fact]
    public void MovingMakesMoreNoiseAndCrouchingDampensIt()
    {
        int player = CreatePlayer(Vector2.Zero);

        Step(FrameTime);
        Assert.Equal(StealthComponent.IdleNoiseLevel, StealthOf(player).NoiseLevel, 3);

        StepWithKeys(FrameTime, Keys.C);
        Assert.Equal(
            StealthComponent.IdleNoiseLevel * StealthComponent.CrouchNoiseMultiplier,
            StealthOf(player).NoiseLevel,
            3);

        StepWithKeys(FrameTime, Keys.D);
        Assert.Equal(
            StealthComponent.MovingNoiseLevel * StealthComponent.CrouchNoiseMultiplier,
            StealthOf(player).NoiseLevel,
            3);
    }

    [Fact]
    public void StandingPlayerMovesAtBaseSpeed()
    {
        int player = CreatePlayer(Vector2.Zero);

        StepWithKeys(FrameTime, Keys.D);
        _movement.Update(FrameTime);

        Assert.Equal(180f, _entities.GetPool<VelocityComponent>().Get(player).Velocity.Length(), 3);
    }

    [Fact]
    public void CrouchingSlowsMovementByFortyPercent()
    {
        int player = CreatePlayer(Vector2.Zero);
        StepWithKeys(FrameTime, Keys.C);

        StepWithKeys(FrameTime, Keys.D);
        _movement.Update(FrameTime);

        Assert.Equal(
            180f * StealthComponent.CrouchSpeedMultiplier,
            _entities.GetPool<VelocityComponent>().Get(player).Velocity.Length(),
            3);
    }

    [Fact]
    public void LitLanternDecaysDread()
    {
        int player = CreatePlayer(Vector2.Zero, ZoneKind.Dark, dread: 50f);

        StepWithKeys(1f, Keys.F);

        Assert.Equal(50f - StealthSystem.DreadDecayPerSecond, StatsOf(player).CurrentDread, 3);
    }

    [Fact]
    public void UnlitLanternRaisesDreadInADarkZone()
    {
        int player = CreatePlayer(Vector2.Zero, ZoneKind.Dark);

        Step(1f);

        Assert.Equal(StealthSystem.DreadRisePerSecond, StatsOf(player).CurrentDread, 3);
    }

    [Theory]
    [InlineData(ZoneKind.Safe)]
    public void UnlitLanternDoesNotRaiseDreadOutsideDarkZones(ZoneKind kind)
    {
        int player = CreatePlayer(Vector2.Zero, kind, dread: 40f);

        Step(1f);

        Assert.Equal(40f, StatsOf(player).CurrentDread, 3);
    }

    [Fact]
    public void UnlitLanternRaisesDreadFasterInASubterraneanZone()
    {
        int player = CreatePlayer(Vector2.Zero, ZoneKind.Dark, isSubterranean: true);

        Step(1f);

        Assert.Equal(
            StealthSystem.DreadRisePerSecond * StealthSystem.SubterraneanDreadMultiplier,
            StatsOf(player).CurrentDread,
            3);
        Assert.Equal(1.75f, StealthSystem.SubterraneanDreadMultiplier, 3);
    }

    [Fact]
    public void PlayerWithoutAZoneDoesNotGainDread()
    {
        int player = CreatePlayer(Vector2.Zero, zoneKind: null, dread: 40f);

        Step(1f);

        Assert.Equal(40f, StatsOf(player).CurrentDread, 3);
    }

    [Fact]
    public void DreadIsClampedToOneHundred()
    {
        int player = CreatePlayer(Vector2.Zero, ZoneKind.Dark, dread: 99f);

        Step(1f);

        Assert.Equal(StatsComponent.MaxDread, StatsOf(player).CurrentDread, 3);
    }

    [Fact]
    public void LitLanternClampsDreadAtZero()
    {
        int player = CreatePlayer(Vector2.Zero, ZoneKind.Dark, dread: 2f, isLanternLit: true);

        Step(1f);

        Assert.Equal(0f, StatsOf(player).CurrentDread, 3);
    }

    [Fact]
    public void MaxDreadReducesStaminaRegenerationByHalf()
    {
        int player = CreatePlayer(Vector2.Zero, ZoneKind.Dark, dread: StatsComponent.MaxDread);

        Step(1f);

        Assert.Equal(StealthSystem.TerrifiedStaminaRegenMultiplier, StatsOf(player).StaminaRegenMultiplier, 3);

        _actionStates.Update(1f);

        float expected = 10f * StealthSystem.TerrifiedStaminaRegenMultiplier;
        Assert.Equal(expected, StatsOf(player).CurrentStamina, 3);
    }

    [Fact]
    public void RattledDreadReducesStaminaRegenerationByTwentyFivePercent()
    {
        int player = CreatePlayer(Vector2.Zero, ZoneKind.Safe, dread: 50f);

        Step(1f);

        Assert.Equal(DreadThreshold.Rattled, StealthSystem.GetDreadThreshold(StatsOf(player).CurrentDread));
        Assert.Equal(StealthSystem.RattledStaminaRegenMultiplier, StatsOf(player).StaminaRegenMultiplier, 3);
    }

    [Fact]
    public void LightingTheLanternRestoresTheStaminaRegeneration()
    {
        int player = CreatePlayer(Vector2.Zero, ZoneKind.Dark, dread: StatsComponent.MaxDread);
        Step(1f);
        Assert.Equal(StealthSystem.TerrifiedStaminaRegenMultiplier, StatsOf(player).StaminaRegenMultiplier, 3);

        // 13 seconds of burning light decay 52 Dread, which drops the player from Terrified into Composed.
        StepWithKeys(13f, Keys.F);
        Assert.Equal(DreadThreshold.Composed, StealthSystem.GetDreadThreshold(StatsOf(player).CurrentDread));
        Assert.Equal(1f, StatsOf(player).StaminaRegenMultiplier, 3);
    }

    [Fact]
    public void MaxDreadAttractsNearbyMonstersOnly()
    {
        int player = CreatePlayer(Vector2.Zero, ZoneKind.Dark, dread: StatsComponent.MaxDread);
        int nearMonster = CreateEnemy(new Vector2(100f, 0f), Vector2.UnitX, Faction.HostileMonster);
        int farMonster = CreateEnemy(new Vector2(500f, 0f), Vector2.UnitX, Faction.HostileMonster);
        int nearBeast = CreateEnemy(new Vector2(100f, 0f), Vector2.UnitX, Faction.HostileBeast);

        Step(FrameTime);

        Assert.Equal(AIState.Chase, AIOf(nearMonster).State);
        Assert.Equal(player, AIOf(nearMonster).TargetEntityId);
        Assert.Equal(AIState.Patrol, AIOf(farMonster).State);
        Assert.Equal(AIState.Patrol, AIOf(nearBeast).State);
    }

    [Fact]
    public void LitLanternExposesNearbyMonsterWeaknesses()
    {
        int player = CreatePlayer(Vector2.Zero);
        int nearMonster = CreateEnemy(new Vector2(100f, 0f), Vector2.UnitX, Faction.HostileMonster);
        int farMonster = CreateEnemy(new Vector2(500f, 0f), Vector2.UnitX, Faction.HostileMonster);
        int nearBeast = CreateEnemy(new Vector2(100f, 0f), Vector2.UnitX, Faction.HostileBeast);

        StepWithKeys(FrameTime, Keys.F);

        Assert.True(StatsOf(nearMonster).IsLanternExposed);
        Assert.False(StatsOf(farMonster).IsLanternExposed);
        Assert.False(StatsOf(nearBeast).IsLanternExposed);

        Step(FrameTime);
        StepWithKeys(FrameTime, Keys.F);

        Assert.False(StatsOf(nearMonster).IsLanternExposed);
    }

    [Fact]
    public void VisionConeFillsAwarenessAndStartsAChase()
    {
        int player = CreatePlayer(new Vector2(100f, 0f));
        int enemy = CreateEnemy(Vector2.Zero, Vector2.UnitX, visionRange: 400f, hearingRange: 0f);

        for (int i = 0; i < 20; i++)
        {
            Step(0.1f);
        }

        DetectionComponent detection = DetectionOf(enemy);
        Assert.Equal(DetectionComponent.MaxAwareness, detection.AwarenessMeter, 3);
        Assert.Equal(player, detection.SuspectedTargetId);
        Assert.False(FactionOf(enemy).IsUnaware);
        Assert.Equal(AIState.Chase, AIOf(enemy).State);
        Assert.Equal(player, AIOf(enemy).TargetEntityId);
    }

    [Fact]
    public void PlayerBehindTheEnemyIsNotSeen()
    {
        CreatePlayer(new Vector2(-100f, 0f));
        int enemy = CreateEnemy(Vector2.Zero, Vector2.UnitX, visionRange: 400f, hearingRange: 0f);

        Step(1f);

        Assert.Equal(0f, DetectionOf(enemy).AwarenessMeter, 3);
        Assert.Equal(AIState.Patrol, AIOf(enemy).State);
        Assert.True(FactionOf(enemy).IsUnaware);
    }

    [Fact]
    public void CrouchingShrinksTheVisionRange()
    {
        int player = CreatePlayer(new Vector2(100f, 0f));
        int enemy = CreateEnemy(Vector2.Zero, Vector2.UnitX, visionRange: 200f, hearingRange: 0f);

        StepWithKeys(0.1f, Keys.C);

        Assert.True(StealthOf(player).IsCrouching);
        Assert.Equal(0f, DetectionOf(enemy).AwarenessMeter, 3);
    }

    [Fact]
    public void StandingInsideTheConeRaisesAwareness()
    {
        CreatePlayer(new Vector2(100f, 0f));
        int enemy = CreateEnemy(Vector2.Zero, Vector2.UnitX, visionRange: 200f, hearingRange: 0f);

        Step(0.1f);

        Assert.True(DetectionOf(enemy).AwarenessMeter > 0f);
    }

    [Fact]
    public void MovingIntoTheHearingRadiusRaisesAwareness()
    {
        int player = CreatePlayer(Vector2.Zero);
        int enemy = CreateEnemy(new Vector2(100f, 0f), Vector2.UnitX, visionRange: 0f, hearingRange: 120f);

        Step(1f);
        Assert.Equal(0f, DetectionOf(enemy).AwarenessMeter, 3);

        StepWithKeys(1f, Keys.D);

        Assert.True(DetectionOf(enemy).AwarenessMeter > 0f);
        Assert.Equal(player, DetectionOf(enemy).SuspectedTargetId);
    }

    [Fact]
    public void AwarenessDecaysWithoutStimulus()
    {
        CreatePlayer(Vector2.Zero);
        int enemy = CreateEnemy(new Vector2(1000f, 0f), Vector2.UnitX, visionRange: 0f, hearingRange: 0f);
        ref DetectionComponent detection = ref _entities.GetPool<DetectionComponent>().Get(enemy);
        detection.AwarenessMeter = 80f;

        Step(1f);

        Assert.Equal(80f - StealthSystem.AwarenessDecayPerSecond, DetectionOf(enemy).AwarenessMeter, 3);
    }

    [Fact]
    public void DeadPlayerIsNotDetected()
    {
        CreatePlayer(new Vector2(100f, 0f), health: 0f);
        int enemy = CreateEnemy(Vector2.Zero, Vector2.UnitX, visionRange: 400f, hearingRange: 400f);

        Step(1f);

        Assert.Equal(0f, DetectionOf(enemy).AwarenessMeter, 3);
        Assert.Equal(AIState.Patrol, AIOf(enemy).State);
    }

    [Fact]
    public void SensorWithoutTransformAiOrFactionIsSkipped()
    {
        int sensor = _entities.CreateEntity();
        _entities.AddComponent(sensor, new DetectionComponent(100f, 100f));
        CreatePlayer(Vector2.Zero);

        Step(1f);

        Assert.Equal(0f, DetectionOf(sensor).AwarenessMeter, 3);
    }

    private int CreatePlayer(
        Vector2 position,
        ZoneKind? zoneKind = ZoneKind.Dark,
        float dread = 0f,
        float health = 100f,
        bool isLanternLit = false,
        bool isSubterranean = false)
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new TransformComponent(position));
        _entities.AddComponent(player, new VelocityComponent(180f));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new FactionComponent(Faction.Player));
        _entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(player, new StatsComponent("Stalker", DefensiveStyle.Shadowstep)
        {
            CurrentHealth = health,
            MaxHealth = 100f,
            CurrentStamina = 0f,
            MaxStamina = 100f,
            StaminaRegenRate = 10f,
            CurrentDread = dread,
        });
        _entities.AddComponent(player, new StealthComponent(isLanternLit));

        if (zoneKind is ZoneKind kind)
        {
            _entities.AddComponent(player, new ZoneComponent(
                "CursedWoods",
                kind,
                "zone/woods/ground",
                "world/wall",
                "ambient/woods",
                isSubterranean: isSubterranean));
        }

        return player;
    }

    private int CreateEnemy(
        Vector2 position,
        Vector2 facing,
        Faction faction = Faction.HostileBeast,
        float visionRange = 0f,
        float hearingRange = 0f)
    {
        int enemy = _entities.CreateEntity();

        _entities.AddComponent(enemy, new TransformComponent(position, facing));
        _entities.AddComponent(enemy, new VelocityComponent(100f));
        _entities.AddComponent(enemy, new FactionComponent(faction, isUnaware: true));
        _entities.AddComponent(enemy, new AIComponent(faction.ToString(), position, 300f, 40f));
        _entities.AddComponent(enemy, new StatsComponent("Beast", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        _entities.AddComponent(enemy, new DetectionComponent(visionRange, hearingRange));

        return enemy;
    }

    private void Step(float dt)
    {
        _source.Keyboard = new KeyboardState();
        _input.Update();
        _system.Update(dt);
    }

    private void StepWithKeys(float dt, params Keys[] keys)
    {
        _source.Keyboard = new KeyboardState(keys);
        _input.Update();
        _system.Update(dt);
    }

    private StealthComponent StealthOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out StealthComponent stealth));
        return stealth;
    }

    private StatsComponent StatsOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out StatsComponent stats));
        return stats;
    }

    private DetectionComponent DetectionOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out DetectionComponent detection));
        return detection;
    }

    private AIComponent AIOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out AIComponent ai));
        return ai;
    }

    private FactionComponent FactionOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out FactionComponent faction));
        return faction;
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
