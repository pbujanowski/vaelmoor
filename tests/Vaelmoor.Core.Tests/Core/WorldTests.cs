using Vaelmoor.Core;

using Xunit;

namespace Vaelmoor.Core.Tests.Core;

public sealed class WorldTests
{
    private static readonly string[] _inputAiMovement = new[] { "input", "ai", "movement" };
    private static readonly string[] _twoFullRounds = new[] { "first", "second", "first", "second" };

    [Fact]
    public void EmptyWorldUpdatesWithoutError()
    {
        World world = new();

        world.Update(0.016f);

        Assert.Equal(0, world.SystemCount);
    }

    [Fact]
    public void UpdateRunsSystemsInRegistrationOrder()
    {
        World world = new();
        List<string> log = new();
        RecordingSystem input = new("input", log);
        RecordingSystem ai = new("ai", log);
        RecordingSystem movement = new("movement", log);
        world.AddSystem(input);
        world.AddSystem(ai);
        world.AddSystem(movement);

        world.Update(0.016f);

        Assert.Equal(_inputAiMovement, log);
        Assert.Equal(1, input.UpdateCount);
        Assert.Equal(1, ai.UpdateCount);
        Assert.Equal(1, movement.UpdateCount);
    }

    [Fact]
    public void UpdateRunsSystemsOnceInOrderOnEveryCall()
    {
        World world = new();
        List<string> log = new();
        RecordingSystem first = new("first", log);
        RecordingSystem second = new("second", log);
        world.AddSystem(first);
        world.AddSystem(second);

        world.Update(0.5f);
        world.Update(0.25f);

        Assert.Equal(_twoFullRounds, log);
        Assert.Equal(0.5f, first.FirstDt);
        Assert.Equal(0.25f, second.LastDt);
    }

    [Fact]
    public void SystemsCanCreateEntitiesThroughWorld()
    {
        World world = new();
        world.AddSystem(new EntityCreatingSystem(world));

        world.Update(0.016f);

        Assert.Equal(1, world.Entities.Count);
    }

    [Fact]
    public void AddSystemRejectsNull()
    {
        World world = new();

        Assert.Throws<ArgumentNullException>(() => world.AddSystem(null!));
    }

    [Fact]
    public void AddSystemRejectsDuplicateInstance()
    {
        World world = new();
        RecordingSystem system = new("dup", new List<string>());
        world.AddSystem(system);

        Assert.Throws<ArgumentException>(() => world.AddSystem(system));
        Assert.Equal(1, world.SystemCount);
    }

    [Fact]
    public void AddSystemAfterFirstUpdateThrows()
    {
        World world = new();
        world.AddSystem(new RecordingSystem("first", new List<string>()));
        world.Update(0.016f);

        Assert.Throws<InvalidOperationException>(() => world.AddSystem(new RecordingSystem("late", new List<string>())));
        Assert.Equal(1, world.SystemCount);
    }

    [Fact]
    public void SystemsListExposesRegistrationOrder()
    {
        World world = new();
        RecordingSystem first = new("first", new List<string>());
        world.AddSystem(first);

        Assert.Same(first, world.Systems[0]);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new World(null!, new EventBus()));
        Assert.Throws<ArgumentNullException>(() => new World(new EntityManager(), null!));
    }

    [Fact]
    public void ConstructorUsesProvidedDependencies()
    {
        EntityManager entities = new();
        EventBus events = new();

        World world = new(entities, events);

        Assert.Same(entities, world.Entities);
        Assert.Same(events, world.Events);
    }

    private sealed class RecordingSystem : ISystem
    {
        private readonly string _name;
        private readonly List<string> _log;

        public RecordingSystem(string name, List<string> log)
        {
            _name = name;
            _log = log;
        }

        public int UpdateCount { get; private set; }

        public float FirstDt { get; private set; }

        public float LastDt { get; private set; }

        public void Update(float dt)
        {
            if (UpdateCount == 0)
            {
                FirstDt = dt;
            }

            LastDt = dt;
            UpdateCount++;
            _log.Add(_name);
        }
    }

    private sealed class EntityCreatingSystem : ISystem
    {
        private readonly World _world;

        public EntityCreatingSystem(World world)
        {
            _world = world;
        }

        public void Update(float dt)
        {
            _world.Entities.CreateEntity();
        }
    }
}
