using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class PlayerDeathSystemTests : IDisposable
{
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly PlayerDeathSystem _system;
    private readonly List<PlayerDiedEvent> _deaths = new();
    private readonly List<PlayerRespawnedEvent> _respawns = new();

    public PlayerDeathSystemTests()
    {
        _input = new InputService(_source);
        _system = new PlayerDeathSystem(_entities, _events, _input);

        _events.Subscribe<PlayerDiedEvent>(_deaths.Add);
        _events.Subscribe<PlayerRespawnedEvent>(_respawns.Add);
    }

    public void Dispose()
    {
        _system.Dispose();
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new PlayerDeathSystem(null!, _events, _input));
        Assert.Throws<ArgumentNullException>(() => new PlayerDeathSystem(_entities, null!, _input));
        Assert.Throws<ArgumentNullException>(() => new PlayerDeathSystem(_entities, _events, null!));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-50, 0)]
    [InlineData(1, 0)]
    [InlineData(3, 0)]
    [InlineData(4, 1)]
    [InlineData(100, 25)]
    [InlineData(200, 50)]
    [InlineData(999, 249)]
    public void XpLossIsAQuarterRoundedDown(int unspentXp, int expected)
    {
        Assert.Equal(expected, PlayerDeathSystem.CalculateXpLoss(unspentXp));
    }

    [Fact]
    public void DeathDeductsAQuarterOfTheUnspentExperience()
    {
        int player = CreatePlayer(xp: 200);

        Die(player);

        StatsComponent stats = GetStats(player);
        Assert.Equal(150, stats.CurrentXP);
        Assert.Equal(50, _system.LastLostXp);
        Assert.True(_system.IsPlayerDead);
        Assert.Equal(player, _system.PlayerId);
        Assert.Equal(1, _system.DeathCount);
    }

    [Fact]
    public void DeathClearsDread()
    {
        int player = CreatePlayer(dread: 90f);

        Die(player);

        Assert.Equal(0f, GetStats(player).CurrentDread);
    }

    [Fact]
    public void DeathPublishesTheDeathEvent()
    {
        int player = CreatePlayer(xp: 100, position: new Vector2(12f, 34f));

        Die(player);

        PlayerDiedEvent death = Assert.Single(_deaths);
        Assert.Equal(player, death.PlayerId);
        Assert.Equal(25, death.LostXp);
        Assert.Equal(75, death.RemainingXp);
        Assert.Equal(new Vector2(12f, 34f), death.DeathPosition);
    }

    [Fact]
    public void DeathOfANonPlayerIsIgnored()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 60f,
        });

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.False(_system.IsPlayerDead);
        Assert.Empty(_deaths);
    }

    [Fact]
    public void DuplicateDeathEventsApplyThePenaltyOnce()
    {
        int player = CreatePlayer(xp: 200);

        Die(player);
        Die(player);
        _events.Publish(new EntityDiedEvent(player, EntityManager.InvalidEntity));

        Assert.Equal(150, GetStats(player).CurrentXP);
        Assert.Equal(1, _system.DeathCount);
        Assert.Single(_deaths);
    }

    [Fact]
    public void RespawnRestoresVitalsAndClearsTheDeathFlag()
    {
        int player = CreatePlayer(health: 0f, stamina: 5f, xp: 100);

        Die(player);
        PressRespawn();

        StatsComponent stats = GetStats(player);
        Assert.Equal(stats.MaxHealth, stats.CurrentHealth);
        Assert.Equal(stats.MaxStamina, stats.CurrentStamina);
        Assert.False(_system.IsPlayerDead);
        Assert.Single(_respawns);
    }

    [Fact]
    public void RespawnWithoutACampfireUsesTheFallbackPoint()
    {
        int player = CreatePlayer(position: new Vector2(10f, 10f));
        _system.SetFallbackRespawnPoint(new Vector2(500f, 400f));

        Die(player);
        PressRespawn();

        Assert.Equal(new Vector2(500f, 400f), GetTransform(player).Position);
        Assert.Equal(EntityManager.InvalidEntity, _system.RespawnCampfire);
    }

    [Fact]
    public void RespawnAtTheLastRestedCampfireTeleportsThePlayer()
    {
        int player = CreatePlayer(position: new Vector2(10f, 10f));
        _system.SetFallbackRespawnPoint(new Vector2(500f, 400f));

        int campfire = _entities.CreateEntity();
        _events.Publish(new CampfireRestedEvent(campfire, player, new Vector2(120f, 140f), respawnsZoneEnemies: true));

        Die(player);
        PressRespawn();

        Assert.Equal(new Vector2(120f, 140f), GetTransform(player).Position);
        Assert.Equal(campfire, _system.RespawnCampfire);
        Assert.Equal(new Vector2(120f, 140f), _system.RespawnPoint);

        PlayerRespawnedEvent respawn = Assert.Single(_respawns);
        Assert.Equal(campfire, respawn.CampfireEntity);
        Assert.Equal(new Vector2(120f, 140f), respawn.RespawnPosition);
    }

    [Fact]
    public void CampfireSetAfterADeathIsUsedByTheRespawn()
    {
        int player = CreatePlayer(position: new Vector2(10f, 10f));

        Die(player);

        int campfire = _entities.CreateEntity();
        _events.Publish(new CampfireRestedEvent(campfire, player, new Vector2(200f, 240f), respawnsZoneEnemies: false));

        PressRespawn();

        Assert.Equal(new Vector2(200f, 240f), GetTransform(player).Position);
    }

    [Fact]
    public void RespawnKeyDoesNothingWhileThePlayerIsAlive()
    {
        int player = CreatePlayer(position: new Vector2(10f, 10f));
        _system.SetFallbackRespawnPoint(new Vector2(500f, 400f));

        PressRespawn();

        Assert.Equal(new Vector2(10f, 10f), GetTransform(player).Position);
        Assert.Empty(_respawns);
        Assert.False(_system.Respawn());
    }

    [Fact]
    public void RespawnAfterThePlayerEntityWasDestroyedStillEndsTheDeath()
    {
        int player = CreatePlayer(xp: 100);
        _system.SetFallbackRespawnPoint(new Vector2(500f, 400f));

        Die(player);
        _entities.DestroyEntity(player);
        PressRespawn();

        Assert.False(_system.IsPlayerDead);
        PlayerRespawnedEvent respawn = Assert.Single(_respawns);
        Assert.Equal(player, respawn.PlayerId);
        Assert.Equal(new Vector2(500f, 400f), respawn.RespawnPosition);
    }

    [Fact]
    public void DeathOfAPlayerWithoutStatsPaysNoPenaltyAndDoesNotCrash()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(new Vector2(3f, 4f), Vector2.UnitX));
        _entities.AddComponent(player, new PlayerTagComponent());

        _events.Publish(new EntityDiedEvent(player, EntityManager.InvalidEntity));

        Assert.True(_system.IsPlayerDead);
        Assert.Equal(0, _system.LastLostXp);
        Assert.Single(_deaths);

        PressRespawn();

        Assert.False(_system.IsPlayerDead);
        Assert.Equal(Vector2.Zero, _system.RespawnPoint);
    }

    [Fact]
    public void DeathOfADestroyedPlayerIsIgnored()
    {
        int player = CreatePlayer(xp: 100);
        _events.Publish(new EntityDiedEvent(player, EntityManager.InvalidEntity));
        PressRespawn();
        _entities.DestroyEntity(player);

        _events.Publish(new EntityDiedEvent(player, EntityManager.InvalidEntity));

        Assert.False(_system.IsPlayerDead);
        Assert.Single(_deaths);
    }

    [Fact]
    public void DisposeStopsListeningToDeaths()
    {
        int player = CreatePlayer(xp: 200);

        _system.Dispose();
        Die(player);

        Assert.False(_system.IsPlayerDead);
        Assert.Empty(_deaths);
    }

    private int CreatePlayer(
        float health = 100f,
        float stamina = 100f,
        float dread = 0f,
        int xp = 0,
        Vector2? position = null)
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new TransformComponent(position ?? Vector2.Zero, Vector2.UnitX));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentXP = xp,
            NextLevelXP = 1_000,
            CurrentHealth = health,
            MaxHealth = 100f,
            CurrentStamina = stamina,
            MaxStamina = 100f,
            CurrentDread = dread,
        });

        return player;
    }

    private void Die(int player)
    {
        ref StatsComponent stats = ref _entities.GetPool<StatsComponent>().Get(player);
        stats.CurrentHealth = 0f;

        _events.Publish(new EntityDiedEvent(player, EntityManager.InvalidEntity));
    }

    private StatsComponent GetStats(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity);
    }

    private TransformComponent GetTransform(int entity)
    {
        return _entities.GetPool<TransformComponent>().Get(entity);
    }

    private void PressRespawn()
    {
        _source.Keyboard = new KeyboardState(Keys.R);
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
