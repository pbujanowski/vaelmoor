using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class CombatSystemTests
{
    private const float FrameTime = 1f / 60f;

    private static readonly Vector2 _right = new(1f, 0f);
    private static readonly Vector2 _left = new(-1f, 0f);

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items;
    private readonly PlayerAbilitySystem _system;
    private readonly List<DamageDealtEvent> _damageEvents = new();
    private readonly List<GuardBreakEvent> _guardBreakEvents = new();

    public CombatSystemTests()
    {
        _input = new InputService(_source);
        _items = ItemLoader.LoadItems();
        _system = new PlayerAbilitySystem(_entities, _input, _items, _events);
        _events.Subscribe<DamageDealtEvent>(_damageEvents.Add);
        _events.Subscribe<GuardBreakEvent>(_guardBreakEvents.Add);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new PlayerAbilitySystem(null!, _input, _items, _events));
        Assert.Throws<ArgumentNullException>(() => new PlayerAbilitySystem(_entities, null!, _items, _events));
        Assert.Throws<ArgumentNullException>(() => new PlayerAbilitySystem(_entities, _input, _items, null!));
    }

    [Fact]
    public void CinderCenserSpendsLanternOilAndIgnitesConeTarget()
    {
        int player = CreatePlayer(Vector2.Zero, _right, "CinderCenser");
        int front = CreateEnemy(new Vector2(30f, 0f), _left);
        int behind = CreateEnemy(new Vector2(-30f, 0f), _right);

        PressAbility();

        Assert.Equal(85f, StatsOf(player).LanternFuel, 3);
        Assert.Equal(92f, HealthOf(front), 3);
        Assert.True(StatsOf(front).IsIgnited);
        BurnComponent burn = _entities.GetPool<BurnComponent>().Get(front);
        Assert.Equal(4f, burn.Remaining, 3);
        Assert.Equal(6f, burn.DamagePerSecond, 3);
        Assert.Equal(100f, HealthOf(behind), 3);
        Assert.False(_entities.GetPool<BurnComponent>().Contains(behind));
    }

    [Fact]
    public void CinderCenserDetonatesOilBarrelInCone()
    {
        WorldPropSystem worldProps = new(_entities, _events, _input);
        PlayerAbilitySystem system = new(_entities, _input, _items, _events, worldProps);
        int player = CreatePlayer(Vector2.Zero, _right, "CinderCenser");
        int barrel = _entities.CreateEntity();
        _entities.AddComponent(barrel, new TransformComponent(new Vector2(30f, 0f)));
        _entities.AddComponent(barrel, new WorldPropComponent { Kind = WorldPropKind.OilBarrel, EffectRadius = WorldPropSystem.OilExplosionRadius });

        PressAbility(system);

        Assert.False(_entities.IsAlive(barrel));
        Assert.Equal(1, _entities.GetPool<BurningOilComponent>().Entities.Length);
        Assert.Equal(85f, StatsOf(player).LanternFuel, 3);
    }

    [Fact]
    public void VoidIdolAddsDreadStaggersAndSlowsNearbyFoes()
    {
        int player = CreatePlayer(Vector2.Zero, _right, "VoidIdol");
        int near = CreateEnemy(new Vector2(40f, 0f), _left);
        int far = CreateEnemy(new Vector2(120f, 0f), _left);

        PressAbility();

        Assert.Equal(28f, StatsOf(player).CurrentDread, 3);
        Assert.Equal(ActionState.Staggered, _entities.GetPool<ActionStateComponent>().Get(near).CurrentState);
        Assert.Equal(2f, _entities.GetPool<ActionStateComponent>().Get(near).PhaseTimer, 3);
        SlowComponent slow = _entities.GetPool<SlowComponent>().Get(near);
        Assert.Equal(0.5f, slow.SpeedMultiplier, 3);
        Assert.Equal(2f, slow.RemainingSeconds, 3);
        Assert.Equal(50f, _entities.GetPool<VelocityComponent>().Get(near).BaseSpeed, 3);
        Assert.NotEqual(ActionState.Staggered, _entities.GetPool<ActionStateComponent>().Get(far).CurrentState);
        Assert.False(_entities.GetPool<SlowComponent>().Contains(far));
        Assert.Equal(100f, HealthOf(near), 3);
        Assert.Equal(100f, HealthOf(far), 3);
    }

    [Fact]
    public void BloodChaliceCostsHealthDealsSpineDamageAndBreaksGuard()
    {
        int player = CreatePlayer(Vector2.Zero, _right, "BloodChalice");
        int target = CreateEnemy(new Vector2(80f, 0f), _left);
        _entities.AddComponent(target, new DefenseComponent(DefensiveStyle.ParryBlock)
        {
            GuardCapable = true,
            IsGuarding = true,
            GuardBreakMeter = 50f,
        });

        PressAbility();

        Assert.Equal(86f, HealthOf(player), 3);
        Assert.Equal(76f, HealthOf(target), 3);
        Assert.Equal(ActionState.Staggered, _entities.GetPool<ActionStateComponent>().Get(target).CurrentState);
        Assert.Equal(DefenseSystem.GuardBreakStaggerDuration, _entities.GetPool<ActionStateComponent>().Get(target).PhaseTimer, 3);
        Assert.Equal(0f, _entities.GetPool<DefenseComponent>().Get(target).GuardBreakMeter, 3);
        Assert.False(_entities.GetPool<DefenseComponent>().Get(target).IsGuarding);
        Assert.Single(_guardBreakEvents);
        Assert.Equal(24f, Assert.Single(_damageEvents).Amount, 3);
    }

    [Fact]
    public void CinderCenserRejectsCastWithoutEnoughLanternOil()
    {
        int player = CreatePlayer(Vector2.Zero, _right, "CinderCenser");
        _entities.GetPool<StatsComponent>().Get(player).LanternFuel = 10f;
        int enemy = CreateEnemy(new Vector2(30f, 0f), _left);

        PressAbility();

        Assert.Equal(10f, StatsOf(player).LanternFuel, 3);
        Assert.Equal(100f, HealthOf(enemy), 3);
        Assert.False(_entities.GetPool<BurnComponent>().Contains(enemy));
    }

    [Theory]
    [InlineData(14f)]
    [InlineData(10f)]
    public void BloodChaliceRejectsCastWhenCostWouldKillTheCaster(float health)
    {
        int player = CreatePlayer(Vector2.Zero, _right, "BloodChalice");
        _entities.GetPool<StatsComponent>().Get(player).CurrentHealth = health;
        int enemy = CreateEnemy(new Vector2(80f, 0f), _left);

        PressAbility();

        Assert.Equal(health, HealthOf(player), 3);
        Assert.Equal(100f, HealthOf(enemy), 3);
        Assert.Empty(_damageEvents);
    }

    [Fact]
    public void NonCatalystOffHandDoesNothingOnAbilityPress()
    {
        int player = CreatePlayer(Vector2.Zero, _right, "Lantern");
        int enemy = CreateEnemy(new Vector2(30f, 0f), _left);

        PressAbility();

        Assert.Equal(100f, StatsOf(player).LanternFuel, 3);
        Assert.Equal(100f, HealthOf(enemy), 3);
        Assert.Empty(_damageEvents);
    }

    private void PressAbility(PlayerAbilitySystem? system = null)
    {
        _source.Keyboard = new KeyboardState(InputService.AbilityKey);
        _input.Update();
        (system ?? _system).Update(FrameTime);
    }

    private int CreatePlayer(Vector2 position, Vector2 facing, string offHandItemId)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(position, facing));
        _entities.AddComponent(entity, new VelocityComponent(100f));
        _entities.AddComponent(entity, new PlayerTagComponent());
        _entities.AddComponent(entity, new FactionComponent(Faction.Player));
        _entities.AddComponent(entity, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
            CurrentDread = 10f,
            LanternFuel = StatsComponent.MaxLanternFuel,
        });
        _entities.AddComponent(entity, new EquipmentComponent { OffHandItemId = offHandItemId });
        return entity;
    }

    private int CreateEnemy(Vector2 position, Vector2 facing)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(position, facing));
        _entities.AddComponent(entity, new VelocityComponent(100f));
        _entities.AddComponent(entity, new FactionComponent(Faction.HostileBeast));
        _entities.AddComponent(entity, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(entity, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        return entity;
    }

    private StatsComponent StatsOf(int entity) => _entities.GetPool<StatsComponent>().Get(entity);

    private float HealthOf(int entity) => StatsOf(entity).CurrentHealth;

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
