using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class WorldPropTests : IDisposable
{
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly WorldPropSystem _system;

    public WorldPropTests()
    {
        _input = new InputService(_source);
        _system = new WorldPropSystem(_entities, _events, _input);
    }

    public void Dispose()
    {
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new WorldPropSystem(null!, _events));
        Assert.Throws<ArgumentNullException>(() => new WorldPropSystem(_entities, null!));
    }

    [Fact]
    public void BearTrapIsHiddenInDarknessAndVisibleInsideTheLitLanternRadius()
    {
        int trap = CreateProp(WorldPropKind.BearTrap, Vector2.Zero, effectRadius: 24f, requiresLight: true);
        int player = CreatePlayer(new Vector2(100f, 0f), Vector2.UnitX, lanternLit: false);

        _system.Update(0f);
        Assert.Equal(31, GetSprite(trap).Tint.A);

        _entities.GetPool<StealthComponent>().Get(player).IsLanternLit = true;
        _system.Update(0f);
        Assert.Equal(255, GetSprite(trap).Tint.A);

        _entities.GetPool<TransformComponent>().Get(player).Position = new Vector2(1000f, 0f);
        _system.Update(0f);
        Assert.Equal(31, GetSprite(trap).Tint.A);
    }

    [Fact]
    public void BearTrapTriggersOnPlayerDealsDamageStaggersAndBleeds()
    {
        int trap = CreateProp(WorldPropKind.BearTrap, Vector2.Zero, effectRadius: 24f, requiresLight: true);
        int player = CreatePlayer(new Vector2(4f, 0f), Vector2.UnitX, lanternLit: true);
        List<DamageDealtEvent> damage = new();
        _events.Subscribe<DamageDealtEvent>(damage.Add);

        _system.Update(0.016f);

        Assert.True(GetProp(trap).IsTriggered);
        Assert.Equal(100f - WorldPropSystem.BearTrapDamage, GetStats(player).CurrentHealth);
        ActionStateComponent action = _entities.GetPool<ActionStateComponent>().Get(player);
        Assert.Equal(ActionState.Staggered, action.CurrentState);
        Assert.Equal(WorldPropSystem.BearTrapStaggerDuration, action.PhaseTimer);
        Assert.True(_entities.GetPool<PoisonComponent>().TryGet(player, out PoisonComponent bleed));
        Assert.Equal(WorldPropSystem.BearTrapBleedDamagePerSecond, bleed.DamagePerSecond);
        Assert.Single(damage);
        Assert.Equal(trap, damage[0].SourceId);
    }

    [Fact]
    public void BearTrapTriggersOnEnemyAndStaggersIt()
    {
        int trap = CreateProp(WorldPropKind.BearTrap, Vector2.Zero, effectRadius: 24f, requiresLight: true);
        int enemy = CreateEnemy(new Vector2(-4f, 0f), Faction.HostileBeast);

        _system.Update(0.016f);

        Assert.True(GetProp(trap).IsTriggered);
        Assert.Equal(100f - WorldPropSystem.BearTrapDamage, GetStats(enemy).CurrentHealth);
        Assert.Equal(ActionState.Staggered, _entities.GetPool<ActionStateComponent>().Get(enemy).CurrentState);
    }

    [Fact]
    public void TriggeredBearTrapDoesNotHitASecondVictim()
    {
        int trap = CreateProp(WorldPropKind.BearTrap, Vector2.Zero, effectRadius: 24f, requiresLight: true);
        int first = CreateEnemy(new Vector2(4f, 0f), Faction.HostileBeast);
        _system.Update(0.016f);

        int second = CreateEnemy(new Vector2(-4f, 0f), Faction.HostileBeast);
        _system.Update(0.016f);

        Assert.True(GetProp(trap).IsTriggered);
        Assert.Equal(100f - WorldPropSystem.BearTrapDamage, GetStats(first).CurrentHealth);
        Assert.Equal(100f, GetStats(second).CurrentHealth);
        Assert.Equal(ActionState.Idle, _entities.GetPool<ActionStateComponent>().Get(second).CurrentState);
    }

    [Fact]
    public void OilBarrelDoesNotDetonateWhenTheLanternIsUnlit()
    {
        int barrel = CreateBarrel(Vector2.Zero);
        int player = CreatePlayer(new Vector2(-30f, 0f), Vector2.UnitX, lanternLit: false);
        SetAttackingActive(player);

        _system.Update(0.016f);

        Assert.True(_entities.IsAlive(barrel));
        Assert.False(GetProp(barrel).IsTriggered);
        Assert.Equal(0, _system.BurningOilCount);
    }

    [Fact]
    public void OilBarrelDetonatesWhenStruckByALanternLitPlayerAndCreatesABurningHazard()
    {
        int barrel = CreateBarrel(Vector2.Zero);
        int player = CreatePlayer(new Vector2(-30f, 0f), Vector2.UnitX, lanternLit: true);
        int enemy = CreateEnemy(new Vector2(20f, 0f), Faction.HostileBeast);
        SetAttackingActive(player);

        _system.Update(0.016f);

        Assert.False(_entities.IsAlive(barrel));
        Assert.Equal(1, _system.BurningOilCount);
        Assert.True(_system.IsPointLitByBurningOil(Vector2.Zero));
        Assert.True(_system.IsPointLitByBurningOil(new Vector2(100f, 0f)));
        Assert.False(_system.IsPointLitByBurningOil(new Vector2(500f, 0f)));

        _system.Update(1f);

        Assert.Equal(100f - WorldPropSystem.BurningOilDamagePerSecond, GetStats(enemy).CurrentHealth);
    }

    [Fact]
    public void OilBarrelDetonatesFromAFireProjectile()
    {
        int barrel = CreateBarrel(Vector2.Zero);
        CreateFireProjectile(Vector2.Zero);

        _system.Update(0.016f);

        Assert.False(_entities.IsAlive(barrel));
        Assert.Equal(1, _system.BurningOilCount);
        Assert.True(_system.IsPointLitByBurningOil(Vector2.Zero));
    }

    [Fact]
    public void BurningOilPatchExpiresAfterItsDuration()
    {
        int barrel = CreateBarrel(Vector2.Zero);
        CreateFireProjectile(Vector2.Zero);
        _system.Update(0f);

        Assert.Equal(1, _system.BurningOilCount);

        _system.Update(WorldPropSystem.BurningOilDuration + 0.1f);

        Assert.Equal(0, _system.BurningOilCount);
        Assert.True(_entities.IsAlive(barrel) == false);
    }

    [Fact]
    public void OneWayGateIsLockedFromItsBlockedSideAndShowsTheLocalizedMessage()
    {
        int gate = CreateGate(Vector2.Zero, "WoodsGate", -Vector2.UnitX);
        int player = CreatePlayer(new Vector2(-40f, 0f), Vector2.UnitX, lanternLit: false);
        List<WorldPropMessageEvent> messages = new();
        _events.Subscribe<WorldPropMessageEvent>(messages.Add);

        PressInteract();

        Assert.False(GetProp(gate).IsOpen);
        Assert.True(_entities.GetPool<ColliderComponent>().Get(gate).IsSolid);
        Assert.Equal(WorldPropMessageKind.GateLocked, _system.LastMessageKind);
        Assert.False(_system.IsShortcutUnlocked("WoodsGate"));
        Assert.Single(messages);
        Assert.Equal(WorldPropMessageKind.GateLocked, messages[0].Kind);
        Assert.Equal(player, messages[0].PlayerId);

        LocalizationService localization = LocalizationService.Load(
            Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization"));
        Assert.Equal("Locked from the other side", localization.Get("world.prop.gateLocked"));
    }

    [Fact]
    public void OneWayGateOpensPermanentlyFromTheReverseSide()
    {
        int gate = CreateGate(Vector2.Zero, "WoodsGate", -Vector2.UnitX);
        CreatePlayer(new Vector2(40f, 0f), -Vector2.UnitX, lanternLit: false);

        PressInteract();

        Assert.True(GetProp(gate).IsOpen);
        Assert.False(_entities.GetPool<ColliderComponent>().Get(gate).IsSolid);
        Assert.Equal(WorldPropMessageKind.GateUnlocked, _system.LastMessageKind);
        Assert.True(_system.IsShortcutUnlocked("WoodsGate"));

        // A second press on an open gate does nothing and keeps it open.
        PressInteract();
        Assert.True(GetProp(gate).IsOpen);
    }

    [Fact]
    public void UnlockedGateStaysOpenAcrossZoneReloads()
    {
        int gate = CreateGate(Vector2.Zero, "WoodsGate", -Vector2.UnitX);
        CreatePlayer(new Vector2(40f, 0f), -Vector2.UnitX, lanternLit: false);
        PressInteract();
        Assert.True(GetProp(gate).IsOpen);

        // Simulate a zone reload that destroys the gate and spawns a fresh closed one with the same id.
        _entities.DestroyEntity(gate);
        int reloaded = CreateGate(Vector2.Zero, "WoodsGate", -Vector2.UnitX);

        _system.Update(0f);

        Assert.True(GetProp(reloaded).IsOpen);
        Assert.False(_entities.GetPool<ColliderComponent>().Get(reloaded).IsSolid);
    }

    [Fact]
    public void UnlockedShortcutsRoundTripThroughSaveDataAndSaveService()
    {
        int gate = CreateGate(Vector2.Zero, "WoodsGate", -Vector2.UnitX);
        CreatePlayer(new Vector2(40f, 0f), -Vector2.UnitX, lanternLit: false);
        PressInteract();
        Assert.True(GetProp(gate).IsOpen);

        int player = CreatePlayer(new Vector2(200f, 0f), Vector2.UnitX, lanternLit: false);
        _entities.AddComponent(player, new SkillComponent());

        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-prop-save-" + Guid.NewGuid().ToString("N"));
        SaveService save = new(
            _entities,
            new QuestService(_entities, _events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>()),
            new InventoryService(_entities, new Dictionary<string, ItemDefinition>()),
            directory,
            worldProps: _system);

        try
        {
            SaveData captured = Assert.IsType<SaveData>(save.Capture(player));
            Assert.Contains("WoodsGate", captured.UnlockedShortcuts);

            WorldPropSystem restored = new(_entities, _events);
            SaveService restoredSave = new(
                _entities,
                new QuestService(_entities, _events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>()),
                new InventoryService(_entities, new Dictionary<string, ItemDefinition>()),
                directory,
                worldProps: restored);

            Assert.True(restoredSave.Apply(player, captured));
            Assert.True(restored.IsShortcutUnlocked("WoodsGate"));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void ParseLayoutDecodesOilBarrelBearTrapAndWhiteWorldPropMarkers()
    {
        Color[] pixels =
        {
            new(230, 130, 30),
            new(180, 10, 180),
            new(240, 240, 240),
        };

        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(pixels, 3, 1);

        Assert.Equal(1, layout.CountSpawns(ZoneSpawnKind.OilBarrel));
        Assert.Equal(1, layout.CountSpawns(ZoneSpawnKind.BearTrap));
        Assert.Equal(1, layout.CountSpawns(ZoneSpawnKind.WorldProp));
        Assert.True(layout.IsWalkable(0, 0));
        Assert.True(layout.IsWalkable(1, 0));
        Assert.True(layout.IsWalkable(2, 0));
    }

    [Fact]
    public void SpawnZoneCreatesMarkersAndDefinedProps()
    {
        ZoneDefinition zone = new()
        {
            Id = "CursedWoods",
            Kind = ZoneKind.Dark,
            MapPath = "map.png",
            GroundTextureKey = "ground",
            WallTextureKey = "wall",
            AmbientAudioKey = "ambient",
            Props = new[]
            {
                new ZonePropDefinition(WorldPropKind.OneWayGate, 2, 0, "WoodsGate", -Vector2.UnitX),
            },
        };
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[] { new Color(230, 130, 30), new Color(180, 10, 180), new Color(240, 240, 240) },
            3,
            1);
        EntityManager entities = new();

        ZoneSpawnResult result = ZoneLoaderService.SpawnZone(
            entities,
            zone,
            layout,
            new Dictionary<string, EnemyDefinition>());

        Assert.Equal(3, result.PropCount);
        ReadOnlySpan<int> props = entities.GetPool<WorldPropComponent>().Entities;
        Assert.Equal(3, props.Length);

        bool foundGate = false;
        for (int i = 0; i < props.Length; i++)
        {
            WorldPropComponent prop = entities.GetPool<WorldPropComponent>().Get(props[i]);

            if (prop.Kind == WorldPropKind.OneWayGate)
            {
                foundGate = true;
                Assert.Equal("WoodsGate", prop.PropId);
                Assert.True(entities.GetPool<ColliderComponent>().Get(props[i]).IsSolid);
            }
        }

        Assert.True(foundGate);
    }

    private int CreatePlayer(Vector2 position, Vector2 facing, bool lanternLit)
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(position, facing));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        _entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(player, new StealthComponent(lanternLit));
        _entities.AddComponent(player, new ColliderComponent(28, 22, isSolid: false));
        return player;
    }

    private int CreateEnemy(Vector2 position, Faction faction)
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new TransformComponent(position, Vector2.UnitX));
        _entities.AddComponent(enemy, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        _entities.AddComponent(enemy, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(enemy, new FactionComponent(faction));
        _entities.AddComponent(enemy, new ColliderComponent(28, 22, isSolid: false));
        return enemy;
    }

    private int CreateBarrel(Vector2 position)
    {
        int barrel = CreateProp(WorldPropKind.OilBarrel, position, string.Empty, Vector2.Zero, WorldPropSystem.OilExplosionRadius, requiresLight: false);
        _entities.AddComponent(barrel, new ColliderComponent(32, 32, isSolid: true));
        return barrel;
    }

    private int CreateGate(Vector2 position, string shortcutId, Vector2 lockedSide)
    {
        int gate = CreateProp(WorldPropKind.OneWayGate, position, shortcutId, lockedSide, 72f, requiresLight: false);
        _entities.AddComponent(gate, new ColliderComponent(48, 48, isSolid: true));
        return gate;
    }

    private int CreateProp(
        WorldPropKind kind,
        Vector2 position,
        string propId = "",
        Vector2 lockedSide = default,
        float effectRadius = 24f,
        bool requiresLight = false)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(position));
        _entities.AddComponent(entity, new SpriteComponent("prop_" + kind.ToString().ToLowerInvariant()));
        _entities.AddComponent(entity, new WorldPropComponent
        {
            Kind = kind,
            EffectRadius = effectRadius,
            RequiresLightToSpot = requiresLight,
            PropId = propId,
            LockedSide = lockedSide,
        });
        return entity;
    }

    private void CreateFireProjectile(Vector2 position)
    {
        int projectile = _entities.CreateEntity();
        _entities.AddComponent(projectile, new TransformComponent(position, Vector2.UnitX));
        _entities.AddComponent(projectile, new ColliderComponent(6, 6, isSolid: false));
        _entities.AddComponent(projectile, new ProjectileComponent(
            999,
            Faction.Player,
            Vector2.UnitX,
            300f,
            10f,
            0f,
            400f,
            0f,
            0f,
            false,
            isFire: true));
    }

    private void SetAttackingActive(int entity)
    {
        ref ActionStateComponent action = ref _entities.GetPool<ActionStateComponent>().Get(entity);
        action.CurrentState = ActionState.Attacking;
        action.CurrentPhase = ActionPhase.Active;
    }

    private WorldPropComponent GetProp(int entity)
    {
        return _entities.GetPool<WorldPropComponent>().Get(entity);
    }

    private SpriteComponent GetSprite(int entity)
    {
        return _entities.GetPool<SpriteComponent>().Get(entity);
    }

    private StatsComponent GetStats(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity);
    }

    private void PressInteract()
    {
        _source.Keyboard = new KeyboardState(Keys.E);
        _input.Update();
        _system.Update(0f);

        _source.Keyboard = new KeyboardState();
        _input.Update();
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
