using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class CampfireSystemTests
{
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly CampfireSystem _system;
    private readonly List<CampfireRestedEvent> _rests = new();
    private readonly List<AutoSaveRequestedEvent> _saves = new();

    public CampfireSystemTests()
    {
        _input = new InputService(_source);
        _system = new CampfireSystem(_entities, _events, _input);

        _events.Subscribe<CampfireRestedEvent>(_rests.Add);
        _events.Subscribe<AutoSaveRequestedEvent>(_saves.Add);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new CampfireSystem(null!, _events, _input));
        Assert.Throws<ArgumentNullException>(() => new CampfireSystem(_entities, null!, _input));
        Assert.Throws<ArgumentNullException>(() => new CampfireSystem(_entities, _events, null!));
    }

    [Fact]
    public void RestRestoresHealthStaminaAndClearsDread()
    {
        int player = CreatePlayer(Vector2.Zero, health: 20f, stamina: 10f, dread: 80f);
        int campfire = CreateCampfire(new Vector2(30f, 0f));

        PressInteract();

        StatsComponent stats = GetStats(player);
        Assert.Equal(stats.MaxHealth, stats.CurrentHealth);
        Assert.Equal(stats.MaxStamina, stats.CurrentStamina);
        Assert.Equal(0f, stats.CurrentDread);
        Assert.Equal(campfire, _system.LastRestedCampfire);
        Assert.Equal(1, _system.RestCount);
    }

    [Fact]
    public void RestPublishesRestAndAutoSaveEvents()
    {
        CreatePlayer(Vector2.Zero);
        int campfire = CreateCampfire(new Vector2(30f, 0f));

        PressInteract();

        CampfireRestedEvent rest = Assert.Single(_rests);
        Assert.Equal(campfire, rest.CampfireEntity);
        Assert.Equal(new Vector2(30f, 0f), rest.RestPosition);
        Assert.True(rest.RespawnsZoneEnemies);

        AutoSaveRequestedEvent save = Assert.Single(_saves);
        Assert.Equal(campfire, save.CampfireEntity);
    }

    [Fact]
    public void CampfireWithoutAutoSaveSkipsTheSaveRequest()
    {
        CreatePlayer(Vector2.Zero);
        CreateCampfire(new Vector2(30f, 0f), autoSave: false);

        PressInteract();

        Assert.Single(_rests);
        Assert.Empty(_saves);
    }

    [Fact]
    public void CampfireWithoutEnemyRespawnReportsItInTheEvent()
    {
        CreatePlayer(Vector2.Zero);
        CreateCampfire(new Vector2(30f, 0f), respawnsZoneEnemies: false);

        PressInteract();

        Assert.False(Assert.Single(_rests).RespawnsZoneEnemies);
    }

    [Fact]
    public void CampfireOutsideItsRangeIsIgnored()
    {
        int player = CreatePlayer(new Vector2(200f, 0f), health: 20f);
        CreateCampfire(Vector2.Zero);

        PressInteract();

        Assert.Equal(20f, GetStats(player).CurrentHealth);
        Assert.Empty(_rests);
        Assert.Equal(EntityManager.InvalidEntity, _system.LastRestedCampfire);
    }

    [Fact]
    public void CampfireBehindThePlayerIsIgnored()
    {
        CreatePlayer(new Vector2(0f, 0f));
        CreateCampfire(new Vector2(-30f, 0f));

        PressInteract();

        Assert.Empty(_rests);
    }

    [Fact]
    public void DeadPlayerCannotRest()
    {
        CreatePlayer(Vector2.Zero, health: 0f);
        CreateCampfire(new Vector2(30f, 0f));

        PressInteract();

        Assert.Empty(_rests);
        Assert.Equal(EntityManager.InvalidEntity, _system.LastRestedCampfire);
    }

    [Fact]
    public void InteractWithoutCampfireDoesNothing()
    {
        CreatePlayer(Vector2.Zero);

        PressInteract();

        Assert.Empty(_rests);
        Assert.Equal(0, _system.RestCount);
    }

    [Fact]
    public void PlayerWithoutStatsStillRestsAndReportsTheEvent()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        _entities.AddComponent(player, new PlayerTagComponent());
        int campfire = CreateCampfire(new Vector2(30f, 0f));

        PressInteract();

        Assert.Equal(campfire, _system.LastRestedCampfire);
        Assert.Single(_rests);
        Assert.Single(_saves);
    }

    [Fact]
    public void PlayerStandingOnTheCampfireRestsWithoutAFacingCheck()
    {
        int player = CreatePlayer(Vector2.Zero, health: 5f);
        _entities.GetPool<TransformComponent>().Get(player).FacingDirection = Vector2.Zero;
        CreateCampfire(Vector2.Zero, interactRange: 10f);

        PressInteract();

        Assert.Single(_rests);
    }

    [Fact]
    public void NearestCampfireInReachIsChosen()
    {
        CreatePlayer(new Vector2(0f, 0f));
        CreateCampfire(new Vector2(20f, 0f), campfireId: "Near");
        CreateCampfire(new Vector2(60f, 0f), campfireId: "Far");

        PressInteract();

        CampfireRestedEvent rest = Assert.Single(_rests);
        Assert.Equal("Near", _entities.GetPool<CampfireComponent>().Get(rest.CampfireEntity).CampfireId);
    }

    private int CreatePlayer(Vector2 position, float health = 100f, float stamina = 100f, float dread = 0f)
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new TransformComponent(position, Vector2.UnitX));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = health,
            MaxHealth = 100f,
            CurrentStamina = stamina,
            MaxStamina = 100f,
            CurrentDread = dread,
        });

        return player;
    }

    private int CreateCampfire(
        Vector2 position,
        string campfireId = "Camp",
        bool autoSave = true,
        bool respawnsZoneEnemies = true,
        float interactRange = CampfireComponent.DefaultInteractRange)
    {
        int campfire = _entities.CreateEntity();

        _entities.AddComponent(campfire, new TransformComponent(position));
        _entities.AddComponent(campfire, new CampfireComponent(campfireId, "CursedWoods", interactRange, autoSave, respawnsZoneEnemies));

        return campfire;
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
