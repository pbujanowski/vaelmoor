using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Core;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Core.Tests.Systems;

public sealed class CollisionSystemTests
{
    private readonly EntityManager _entities = new();
    private readonly CollisionSystem _system;

    public CollisionSystemTests()
    {
        _system = new CollisionSystem(_entities);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new CollisionSystem(null!));
    }

    [Fact]
    public void EntityMovesByVelocityTimesDeltaTime()
    {
        int body = CreateBody(Vector2.Zero, new Vector2(100f, 50f), 10, 10, isSolid: false);

        _system.Update(0.5f);

        Assert.Equal(new Vector2(50f, 25f), TransformOf(body).Position);
    }

    [Fact]
    public void ZeroDeltaTimeKeepsThePosition()
    {
        int body = CreateBody(new Vector2(5f, 5f), new Vector2(100f, 50f), 10, 10, isSolid: false);

        _system.Update(0f);

        Assert.Equal(new Vector2(5f, 5f), TransformOf(body).Position);
    }

    [Fact]
    public void SolidWallStopsMotionToTheRight()
    {
        int body = CreateBody(Vector2.Zero, new Vector2(100f, 0f), 10, 10, isSolid: false);
        CreateBody(new Vector2(30f, 0f), Vector2.Zero, 10, 10, isSolid: true);

        Step(10, 0.05f);

        Assert.Equal(20f, TransformOf(body).Position.X, 3);
        Assert.Equal(0f, TransformOf(body).Position.Y, 3);
    }

    [Fact]
    public void SolidWallStopsMotionToTheLeft()
    {
        int body = CreateBody(new Vector2(50f, 0f), new Vector2(-100f, 0f), 10, 10, isSolid: false);
        CreateBody(new Vector2(20f, 0f), Vector2.Zero, 10, 10, isSolid: true);

        Step(10, 0.05f);

        Assert.Equal(30f, TransformOf(body).Position.X, 3);
    }

    [Fact]
    public void SolidFloorStopsMotionDownward()
    {
        int body = CreateBody(Vector2.Zero, new Vector2(0f, 100f), 10, 10, isSolid: false);
        CreateBody(new Vector2(0f, 30f), Vector2.Zero, 10, 10, isSolid: true);

        Step(10, 0.05f);

        Assert.Equal(20f, TransformOf(body).Position.Y, 3);
    }

    [Fact]
    public void CeilingStopsMotionUpward()
    {
        int body = CreateBody(new Vector2(0f, 50f), new Vector2(0f, -100f), 10, 10, isSolid: false);
        CreateBody(new Vector2(0f, 20f), Vector2.Zero, 10, 10, isSolid: true);

        Step(10, 0.05f);

        Assert.Equal(30f, TransformOf(body).Position.Y, 3);
    }

    [Fact]
    public void EntitySlidesAlongAWall()
    {
        int body = CreateBody(new Vector2(0f, 100f), new Vector2(100f, 50f), 10, 10, isSolid: false);
        CreateBody(new Vector2(30f, 0f), Vector2.Zero, 10, 200, isSolid: true);

        _system.Update(0.2f);

        Assert.Equal(20f, TransformOf(body).Position.X, 3);
        Assert.Equal(110f, TransformOf(body).Position.Y, 3);
    }

    [Fact]
    public void NonSolidColliderDoesNotBlock()
    {
        int body = CreateBody(Vector2.Zero, new Vector2(100f, 0f), 10, 10, isSolid: false);
        CreateBody(new Vector2(30f, 0f), Vector2.Zero, 10, 10, isSolid: false);

        Step(10, 0.05f);

        Assert.Equal(50f, TransformOf(body).Position.X, 3);
    }

    [Fact]
    public void StaticSolidStaysInPlace()
    {
        int wall = CreateBody(new Vector2(30f, 0f), Vector2.Zero, 10, 10, isSolid: true);

        _system.Update(1f);

        Assert.Equal(new Vector2(30f, 0f), TransformOf(wall).Position);
    }

    [Fact]
    public void SolidWithoutVelocityStaysInPlace()
    {
        int wall = _entities.CreateEntity();
        _entities.AddComponent(wall, new TransformComponent(new Vector2(30f, 0f)));
        _entities.AddComponent(wall, new ColliderComponent(10, 10, isSolid: true));

        _system.Update(1f);

        Assert.Equal(new Vector2(30f, 0f), TransformOf(wall).Position);
    }

    [Fact]
    public void EntityWithoutColliderIsNotMoved()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(Vector2.Zero));
        _entities.AddComponent(entity, new VelocityComponent(new Vector2(100f, 0f), 100f));

        _system.Update(1f);

        Assert.Equal(Vector2.Zero, TransformOf(entity).Position);
    }

    [Fact]
    public void ColliderWithoutTransformIsSkipped()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new VelocityComponent(new Vector2(100f, 0f), 100f));
        _entities.AddComponent(entity, new ColliderComponent(10, 10, isSolid: false));

        _system.Update(1f);

        Assert.False(_entities.HasComponent<TransformComponent>(entity));
    }

    [Fact]
    public void EntityNeverBlocksItself()
    {
        int body = CreateBody(Vector2.Zero, new Vector2(100f, 0f), 10, 10, isSolid: true);

        _system.Update(1f);

        Assert.Equal(new Vector2(100f, 0f), TransformOf(body).Position);
    }

    [Fact]
    public void ColliderOffsetIsRespected()
    {
        int body = _entities.CreateEntity();
        _entities.AddComponent(body, new TransformComponent(Vector2.Zero));
        _entities.AddComponent(body, new VelocityComponent(new Vector2(100f, 0f), 100f));
        _entities.AddComponent(body, new ColliderComponent(new Rectangle(0, 0, 10, 10), new Vector2(5f, 0f), isSolid: false));
        CreateBody(new Vector2(30f, 0f), Vector2.Zero, 10, 10, isSolid: true);

        Step(10, 0.05f);

        Assert.Equal(15f, TransformOf(body).Position.X, 3);
    }

    [Fact]
    public void OverlapsReturnsTrueForPartialOverlap()
    {
        ColliderComponent box = new(10, 10, isSolid: false);

        Assert.True(CollisionSystem.Overlaps(Vector2.Zero, box, new Vector2(5f, 5f), box));
    }

    [Fact]
    public void OverlapsReturnsFalseForTouchingEdges()
    {
        ColliderComponent box = new(10, 10, isSolid: false);

        Assert.False(CollisionSystem.Overlaps(Vector2.Zero, box, new Vector2(10f, 0f), box));
        Assert.False(CollisionSystem.Overlaps(Vector2.Zero, box, new Vector2(0f, 10f), box));
    }

    [Fact]
    public void OverlapsReturnsFalseForSeparatedBoxes()
    {
        ColliderComponent box = new(10, 10, isSolid: false);

        Assert.False(CollisionSystem.Overlaps(Vector2.Zero, box, new Vector2(50f, 50f), box));
    }

    [Fact]
    public void OverlapsUsesTheColliderOffset()
    {
        ColliderComponent box = new(10, 10, isSolid: false);
        ColliderComponent shifted = new(new Rectangle(0, 0, 10, 10), new Vector2(-5f, 0f), isSolid: false);

        Assert.True(CollisionSystem.Overlaps(Vector2.Zero, box, Vector2.Zero, shifted));
    }

    [Fact]
    public void GetWorldBoundsAppliesPositionAndOffset()
    {
        ColliderComponent collider = new(new Rectangle(0, 0, 8, 12), new Vector2(-5f, -10f), isSolid: true);

        Rectangle bounds = CollisionSystem.GetWorldBounds(new Vector2(10f, 20f), collider);

        Assert.Equal(new Rectangle(5, 10, 8, 12), bounds);
    }

    private int CreateBody(Vector2 position, Vector2 velocity, int width, int height, bool isSolid)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(position));
        _entities.AddComponent(entity, new VelocityComponent(velocity, velocity.Length()));
        _entities.AddComponent(entity, new ColliderComponent(width, height, isSolid));
        return entity;
    }

    private void Step(int count, float dt)
    {
        for (int i = 0; i < count; i++)
        {
            _system.Update(dt);
        }
    }

    private TransformComponent TransformOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out TransformComponent transform));
        return transform;
    }
}
