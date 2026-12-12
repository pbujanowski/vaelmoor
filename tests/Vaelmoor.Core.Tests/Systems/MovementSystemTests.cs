using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor.Components;
using Vaelmoor.Core;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Core.Tests.Systems;

public sealed class MovementSystemTests
{
    private readonly EntityManager _entities = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly MovementSystem _system;

    public MovementSystemTests()
    {
        _input = new InputService(_source);
        _system = new MovementSystem(_entities, _input);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new MovementSystem(null!, _input));
        Assert.Throws<ArgumentNullException>(() => new MovementSystem(_entities, null!));
    }

    [Fact]
    public void TransformFacingDefaultsToDown()
    {
        TransformComponent transform = new(new Vector2(10f, 20f));

        Assert.Equal(new Vector2(0f, 1f), transform.FacingDirection);
        Assert.Equal(new Vector2(10f, 20f), transform.Position);
    }

    [Fact]
    public void StationaryPlayerHasZeroVelocity()
    {
        int player = CreatePlayer(new Vector2(32f, 32f), baseSpeed: 120f);

        Update();

        Assert.Equal(Vector2.Zero, VelocityOf(player));
        Assert.Equal(new Vector2(32f, 32f), TransformOf(player).Position);
        Assert.Equal(new Vector2(0f, 1f), TransformOf(player).FacingDirection);
    }

    [Theory]
    [InlineData(Keys.W, 0f, -1f)]
    [InlineData(Keys.S, 0f, 1f)]
    [InlineData(Keys.A, -1f, 0f)]
    [InlineData(Keys.D, 1f, 0f)]
    public void MoveInputSetsVelocityAndFacing(Keys key, float expectedX, float expectedY)
    {
        int player = CreatePlayer(Vector2.Zero, baseSpeed: 100f);
        _source.Keyboard = new KeyboardState(key);

        Update();

        Vector2 expected = new(expectedX, expectedY);
        Assert.Equal(expected * 100f, VelocityOf(player));
        Assert.Equal(expected, TransformOf(player).FacingDirection);
    }

    [Fact]
    public void DiagonalInputIsNormalizedToUnitLength()
    {
        int player = CreatePlayer(Vector2.Zero, baseSpeed: 100f);
        _source.Keyboard = new KeyboardState(Keys.W, Keys.D);

        Update();

        Vector2 velocity = VelocityOf(player);
        Assert.Equal(100f, velocity.Length(), 3);
        Assert.Equal(1f, TransformOf(player).FacingDirection.Length(), 3);
    }

    [Fact]
    public void PlayerMovesByVelocityTimesDeltaTime()
    {
        int player = CreatePlayer(Vector2.Zero, baseSpeed: 200f);
        _source.Keyboard = new KeyboardState(Keys.D);

        _input.Update();
        _system.Update(0.5f);

        Assert.Equal(new Vector2(100f, 0f), TransformOf(player).Position);
    }

    [Fact]
    public void BlockingLocksFacingWhileThePlayerStillMoves()
    {
        int player = CreatePlayer(Vector2.Zero, baseSpeed: 100f);
        _source.Keyboard = new KeyboardState(Keys.D);
        Update();
        Assert.Equal(Vector2.UnitX, TransformOf(player).FacingDirection);

        _source.Keyboard = new KeyboardState(Keys.D, Keys.K);
        Update();

        Assert.Equal(Vector2.UnitX, TransformOf(player).FacingDirection);
        Assert.Equal(new Vector2(100f, 0f), VelocityOf(player));
    }

    [Fact]
    public void ReleasingBlockUpdatesFacingAgain()
    {
        int player = CreatePlayer(Vector2.Zero, baseSpeed: 100f);
        _source.Keyboard = new KeyboardState(Keys.D, Keys.K);
        Update();

        _source.Keyboard = new KeyboardState(Keys.W);
        Update();

        Assert.Equal(-Vector2.UnitY, TransformOf(player).FacingDirection);
    }

    [Fact]
    public void StationaryPlayerKeepsItsFacing()
    {
        int player = CreatePlayer(Vector2.Zero, baseSpeed: 100f);
        _source.Keyboard = new KeyboardState(Keys.A);
        Update();
        Assert.Equal(-Vector2.UnitX, TransformOf(player).FacingDirection);

        _source.Keyboard = new KeyboardState();
        Update();

        Assert.Equal(-Vector2.UnitX, TransformOf(player).FacingDirection);
        Assert.Equal(Vector2.Zero, VelocityOf(player));
    }

    [Fact]
    public void PlayerWithoutVelocityComponentIsSkipped()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(Vector2.Zero));
        _entities.AddComponent(entity, new PlayerTagComponent());
        _source.Keyboard = new KeyboardState(Keys.D);

        Update();

        Assert.False(_entities.HasComponent<VelocityComponent>(entity));
        Assert.Equal(Vector2.Zero, TransformOf(entity).Position);
    }

    [Fact]
    public void NonPlayerEntitiesMoveButIgnoreInput()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new TransformComponent(new Vector2(5f, 5f), new Vector2(0f, 1f)));
        _entities.AddComponent(enemy, new VelocityComponent(new Vector2(50f, 0f), 50f));
        _source.Keyboard = new KeyboardState(Keys.W);

        _input.Update();
        _system.Update(1f);

        Assert.Equal(new Vector2(55f, 5f), TransformOf(enemy).Position);
        Assert.Equal(new Vector2(0f, 1f), TransformOf(enemy).FacingDirection);
    }

    [Fact]
    public void EntitiesWithAColliderAreLeftToTheCollisionSystem()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(Vector2.Zero));
        _entities.AddComponent(entity, new VelocityComponent(new Vector2(100f, 0f), 100f));
        _entities.AddComponent(entity, new ColliderComponent(8, 8, isSolid: true));

        _input.Update();
        _system.Update(1f);

        Assert.Equal(Vector2.Zero, TransformOf(entity).Position);
    }

    [Fact]
    public void VelocityWithoutTransformIsIgnored()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new VelocityComponent(new Vector2(10f, 0f), 10f));

        Update();

        Assert.True(_entities.HasComponent<VelocityComponent>(entity));
    }

    [Fact]
    public void PlayerWithoutTransformIsSkipped()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new VelocityComponent(100f));
        _entities.AddComponent(entity, new PlayerTagComponent());
        _source.Keyboard = new KeyboardState(Keys.D);

        Update();

        Assert.True(_entities.TryGetComponent(entity, out VelocityComponent velocity));
        Assert.Equal(Vector2.Zero, velocity.Velocity);
    }

    [Fact]
    public void PartialStickInputIsNormalizedToFullSpeed()
    {
        int player = CreatePlayer(Vector2.Zero, baseSpeed: 100f);
        _source.GamePad = new GamePadState(
            new GamePadThumbSticks(new Vector2(0.5f, 0f), Vector2.Zero),
            new GamePadTriggers(),
            new GamePadButtons(),
            new GamePadDPad());

        Update();

        Assert.Equal(Vector2.UnitX * 100f, VelocityOf(player));
        Assert.Equal(Vector2.UnitX, TransformOf(player).FacingDirection);
    }

    [Fact]
    public void ColliderKeepsItsData()
    {
        ColliderComponent collider = new(new Rectangle(0, 0, 32, 16), new Vector2(-16f, -16f), isSolid: true);

        Assert.Equal(32, collider.Bounds.Width);
        Assert.Equal(16, collider.Bounds.Height);
        Assert.Equal(new Vector2(-16f, -16f), collider.Offset);
        Assert.True(collider.IsSolid);
    }

    private int CreatePlayer(Vector2 position, float baseSpeed)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(position));
        _entities.AddComponent(entity, new VelocityComponent(baseSpeed));
        _entities.AddComponent(entity, new PlayerTagComponent());
        return entity;
    }

    private void Update()
    {
        _input.Update();
        _system.Update(1f / 60f);
    }

    private Vector2 VelocityOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out VelocityComponent velocity));
        return velocity.Velocity;
    }

    private TransformComponent TransformOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out TransformComponent transform));
        return transform;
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
