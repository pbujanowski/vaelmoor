using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class LootSystemTests : IDisposable
{
    private const float FrameTime = 1f / 60f;

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly Dictionary<string, EnemyDefinition> _enemies = new(StringComparer.OrdinalIgnoreCase);
    private readonly LootSystem _system;

    public LootSystemTests()
    {
        _input = new InputService(_source);

        _enemies["DireWolf"] = Enemy("DireWolf", "Guaranteed");
        _enemies["Bandit"] = Enemy("Bandit", "TwoEntries");
        _enemies["Archer"] = Enemy("Archer", "WideQuantity");
        _enemies["Ghost"] = Enemy("Ghost", "MissingTable");
        _enemies["NoLuck"] = Enemy("NoLuck", "NeverDrops");

        Dictionary<string, DropTableDefinition> tables = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Guaranteed"] = Table("Guaranteed", Entry("BeastHide")),
            ["TwoEntries"] = Table("TwoEntries", Entry("BanditCoin", 1, 2), Entry("RustyBlade")),
            ["WideQuantity"] = Table("WideQuantity", Entry("ArcherArrow", 2, 5)),
            ["NeverDrops"] = Table("NeverDrops", Entry("BeastHide", chance: 0f)),
        };

        _system = new LootSystem(_entities, _events, _enemies, tables, _input, new Random(1337));
    }

    public void Dispose()
    {
        _system.Dispose();
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = new Dictionary<string, EnemyDefinition>();
        IReadOnlyDictionary<string, DropTableDefinition> tables = new Dictionary<string, DropTableDefinition>();

        Assert.Throws<ArgumentNullException>(() => new LootSystem(null!, _events, enemies, tables, _input));
        Assert.Throws<ArgumentNullException>(() => new LootSystem(_entities, null!, enemies, tables, _input));
        Assert.Throws<ArgumentNullException>(() => new LootSystem(_entities, _events, null!, tables, _input));
        Assert.Throws<ArgumentNullException>(() => new LootSystem(_entities, _events, enemies, null!, _input));
        Assert.Throws<ArgumentNullException>(() => new LootSystem(_entities, _events, enemies, tables, null!));
    }

    [Fact]
    public void EnemyDeathSpawnsADropAtTheDeathPosition()
    {
        Vector2 position = new(120f, 80f);
        int enemy = CreateEnemy("DireWolf", position);
        CreatePlayer(new Vector2(1000f, 1000f));

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(1, Drops.Count);
        int drop = Drops.Entities[0];
        WorldDropComponent component = Drops.Get(drop);

        Assert.Equal("BeastHide", component.ItemId);
        Assert.Equal(1, component.Quantity);
        Assert.Equal(WorldDropComponent.DefaultPickupRadius, component.PickupRadius);
        Assert.Equal(0f, component.BobTimer);
        Assert.Equal(position, _entities.GetPool<TransformComponent>().Get(drop).Position);
        Assert.True(_entities.HasComponent<SpriteComponent>(drop));
    }

    [Fact]
    public void EnemyWithSeveralEntriesCanSpawnSeveralDrops()
    {
        int enemy = CreateEnemy("Bandit", Vector2.Zero);

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(2, Drops.Count);
        List<string> itemIds = new();

        for (int i = 0; i < Drops.Count; i++)
        {
            itemIds.Add(Drops.Get(Drops.Entities[i]).ItemId);
        }

        Assert.Contains("BanditCoin", itemIds);
        Assert.Contains("RustyBlade", itemIds);
    }

    [Fact]
    public void TrainingEnemyNeverDropsLootEvenWithGuaranteedTable()
    {
        int enemy = CreateEnemy("DireWolf", Vector2.Zero);
        _entities.AddComponent(enemy, new TrainingEnemyComponent());

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(0, Drops.Count);
    }

    [Fact]
    public void RolledQuantityStaysInsideTheEntryRange()
    {
        int enemy = CreateEnemy("Archer", Vector2.Zero);

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        int quantity = Drops.Get(Drops.Entities[0]).Quantity;
        Assert.InRange(quantity, 2, 5);
    }

    [Fact]
    public void ZeroChanceEntryNeverDrops()
    {
        int enemy = CreateEnemy("NoLuck", Vector2.Zero);

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(0, Drops.Count);
    }

    [Fact]
    public void EnemyWithUnknownArchetypeSpawnsNothing()
    {
        int enemy = CreateEnemy("Rabbit", Vector2.Zero);

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(0, Drops.Count);
    }

    [Fact]
    public void EnemyWithMissingDropTableSpawnsNothing()
    {
        int enemy = CreateEnemy("Ghost", Vector2.Zero);

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(0, Drops.Count);
    }

    [Fact]
    public void DeathOfAPlayerSpawnsNothing()
    {
        int player = CreatePlayer(Vector2.Zero, classId: "DireWolf");

        _events.Publish(new EntityDiedEvent(player, EntityManager.InvalidEntity));

        Assert.Equal(0, Drops.Count);
    }

    [Fact]
    public void DeathOfAnUnknownOrDeadEntityIsIgnored()
    {
        _events.Publish(new EntityDiedEvent(EntityManager.InvalidEntity, EntityManager.InvalidEntity));

        int enemy = CreateEnemy("DireWolf", Vector2.Zero);
        _entities.DestroyEntity(enemy);
        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(0, Drops.Count);
    }

    [Fact]
    public void DuplicateDeathEventRollsTheDropTableOnlyOnce()
    {
        int enemy = CreateEnemy("DireWolf", Vector2.Zero);

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));
        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(1, Drops.Count);
    }

    [Fact]
    public void RecycledEntityIdCanDropAgainAfterCleanup()
    {
        CreatePlayer(new Vector2(500f, 0f));

        int enemy = CreateEnemy("DireWolf", Vector2.Zero);
        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));
        Assert.Equal(1, Drops.Count);

        _entities.DestroyEntity(enemy);
        Step();

        int reused = CreateEnemy("DireWolf", Vector2.Zero);
        Assert.Equal(enemy, reused);

        _events.Publish(new EntityDiedEvent(reused, EntityManager.InvalidEntity));

        Assert.Equal(2, Drops.Count);
    }

    [Fact]
    public void DisposeStopsSpawningDrops()
    {
        int enemy = CreateEnemy("DireWolf", Vector2.Zero);

        _system.Dispose();
        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(0, Drops.Count);
    }

    [Fact]
    public void DropOutsideThePickupRadiusIsNotCollected()
    {
        int enemy = CreateEnemy("DireWolf", Vector2.Zero);
        int player = CreatePlayer(new Vector2(100f, 0f));

        _events.Publish(new EntityDiedEvent(enemy, player));
        Step();

        Assert.Equal(1, Drops.Count);
        Assert.Empty(InventoryOf(player).Items);
        Assert.Equal(FrameTime, Drops.Get(Drops.Entities[0]).BobTimer, 5);
    }

    [Fact]
    public void DropInsideThePickupRadiusIsCollectedAutomatically()
    {
        int enemy = CreateEnemy("DireWolf", Vector2.Zero);
        int player = CreatePlayer(new Vector2(10f, 0f));

        _events.Publish(new EntityDiedEvent(enemy, player));
        Step();

        Assert.Equal(0, Drops.Count);
        InventorySlot slot = Assert.Single(InventoryOf(player).Items);
        Assert.Equal("BeastHide", slot.ItemId);
        Assert.Equal(1, slot.Quantity);
    }

    [Fact]
    public void DropAtThePickupRadiusEdgeIsCollected()
    {
        int enemy = CreateEnemy("DireWolf", Vector2.Zero);
        int player = CreatePlayer(new Vector2(WorldDropComponent.DefaultPickupRadius, 0f));

        _events.Publish(new EntityDiedEvent(enemy, player));
        Step();

        Assert.Equal(0, Drops.Count);
    }

    [Fact]
    public void CollectedDropPublishesItemCollectedEvent()
    {
        List<ItemCollectedEvent> collected = new();
        _events.Subscribe<ItemCollectedEvent>(collected.Add);

        int enemy = CreateEnemy("DireWolf", Vector2.Zero);
        int player = CreatePlayer(new Vector2(10f, 0f));

        _events.Publish(new EntityDiedEvent(enemy, player));
        Step();

        ItemCollectedEvent evt = Assert.Single(collected);
        Assert.Equal(player, evt.CollectorId);
        Assert.Equal("BeastHide", evt.ItemId);
        Assert.Equal(1, evt.Quantity);
    }

    [Fact]
    public void CollectedDropIsOnlyReportedOnce()
    {
        int count = 0;
        _events.Subscribe<ItemCollectedEvent>(_ => count++);

        int enemy = CreateEnemy("DireWolf", Vector2.Zero);
        int player = CreatePlayer(new Vector2(10f, 0f));

        _events.Publish(new EntityDiedEvent(enemy, player));
        Step();
        Step();

        Assert.Equal(1, count);
        Assert.Single(InventoryOf(player).Items);
    }

    [Fact]
    public void InteractCollectsADropOutsideTheAutomaticRadius()
    {
        int enemy = CreateEnemy("DireWolf", Vector2.Zero);
        int player = CreatePlayer(new Vector2(WorldDropComponent.DefaultPickupRadius * 1.5f, 0f));

        _events.Publish(new EntityDiedEvent(enemy, player));

        Step();
        Assert.Equal(1, Drops.Count);

        Step(FrameTime, Keys.E);

        Assert.Equal(0, Drops.Count);
        Assert.Single(InventoryOf(player).Items);
    }

    [Fact]
    public void InteractDoesNotCollectOutsideTheInteractRange()
    {
        int enemy = CreateEnemy("DireWolf", Vector2.Zero);
        float farDistance = WorldDropComponent.DefaultPickupRadius * WorldDropComponent.InteractRadiusMultiplier * 2f;
        int player = CreatePlayer(new Vector2(farDistance, 0f));

        _events.Publish(new EntityDiedEvent(enemy, player));
        Step(FrameTime, Keys.E);

        Assert.Equal(1, Drops.Count);
        Assert.Empty(InventoryOf(player).Items);
    }

    [Fact]
    public void PickedUpItemsStackInASingleSlot()
    {
        int player = CreatePlayer(Vector2.Zero);

        DropTableLoader.SpawnDrop(_entities, "BeastHide", 1, Vector2.Zero);
        DropTableLoader.SpawnDrop(_entities, "BeastHide", 2, new Vector2(4f, 0f));
        Step();

        InventorySlot slot = Assert.Single(InventoryOf(player).Items);
        Assert.Equal("BeastHide", slot.ItemId);
        Assert.Equal(3, slot.Quantity);
    }

    [Fact]
    public void DifferentItemsUseSeparateSlots()
    {
        int player = CreatePlayer(Vector2.Zero);

        DropTableLoader.SpawnDrop(_entities, "BeastHide", 1, Vector2.Zero);
        DropTableLoader.SpawnDrop(_entities, "WolfFang", 1, new Vector2(4f, 0f));
        Step();

        Assert.Equal(2, InventoryOf(player).Items.Count);
    }

    [Fact]
    public void ItemStackingIgnoresCase()
    {
        int player = CreatePlayer(Vector2.Zero);

        DropTableLoader.SpawnDrop(_entities, "beasthide", 1, Vector2.Zero);
        DropTableLoader.SpawnDrop(_entities, "BeastHide", 1, new Vector2(4f, 0f));
        Step();

        Assert.Equal(2, Assert.Single(InventoryOf(player).Items).Quantity);
    }

    [Fact]
    public void FullInventoryKeepsTheDropInTheWorld()
    {
        int player = CreatePlayer(Vector2.Zero, maxSlots: 1);
        InventoryOf(player).Items.Add(new InventorySlot("WolfFang", 1));

        DropTableLoader.SpawnDrop(_entities, "BeastHide", 1, Vector2.Zero);
        Step();

        Assert.Equal(1, Drops.Count);
        InventorySlot slot = Assert.Single(InventoryOf(player).Items);
        Assert.Equal("WolfFang", slot.ItemId);
    }

    [Fact]
    public void EmptyDropIsNotCollected()
    {
        int player = CreatePlayer(Vector2.Zero);

        DropTableLoader.SpawnDrop(_entities, "BeastHide", 0, Vector2.Zero);
        Step();

        Assert.Equal(1, Drops.Count);
        Assert.Empty(InventoryOf(player).Items);
    }

    [Fact]
    public void PlayerWithoutAnInventoryDoesNotCollect()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });

        DropTableLoader.SpawnDrop(_entities, "BeastHide", 1, Vector2.Zero);
        Step();

        Assert.Equal(1, Drops.Count);
    }

    [Fact]
    public void DeadPlayerDoesNotCollect()
    {
        int player = CreatePlayer(Vector2.Zero, health: 0f);

        DropTableLoader.SpawnDrop(_entities, "BeastHide", 1, Vector2.Zero);
        Step();

        Assert.Equal(1, Drops.Count);
    }

    [Fact]
    public void DropWithoutTransformIsRemoved()
    {
        int drop = _entities.CreateEntity();
        _entities.AddComponent(drop, new WorldDropComponent("BeastHide", 1));

        Step();

        Assert.False(_entities.IsAlive(drop));
    }

    [Fact]
    public void BobTimerAdvancesWhileTheDropWaits()
    {
        int player = CreatePlayer(new Vector2(500f, 0f));
        int drop = DropTableLoader.SpawnDrop(_entities, "BeastHide", 1, Vector2.Zero);

        Step(0.5f);

        Assert.True(_entities.IsAlive(drop));
        Assert.Equal(0.5f, Drops.Get(drop).BobTimer, 5);
    }

    [Fact]
    public void LootRunsWithoutAnyDeathOrDrop()
    {
        int player = CreatePlayer(Vector2.Zero);

        Step();

        Assert.Equal(0, Drops.Count);
        Assert.Empty(InventoryOf(player).Items);
    }

    [Fact]
    public void GoldDropIsScaledByTheEnemyGoldMultiplier()
    {
        _enemies["CoinRat"] = Enemy("CoinRat", "CoinPile");
        // Rebuild with a table that always drops ten coins, so the multiplier is the only variable.
        Dictionary<string, DropTableDefinition> tables = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Guaranteed"] = Table("Guaranteed", Entry("BeastHide")),
            ["TwoEntries"] = Table("TwoEntries", Entry("BanditCoin", 1, 2), Entry("RustyBlade")),
            ["WideQuantity"] = Table("WideQuantity", Entry("ArcherArrow", 2, 5)),
            ["NeverDrops"] = Table("NeverDrops", Entry("BeastHide", chance: 0f)),
            ["CoinPile"] = Table("CoinPile", Entry(LootSystem.GoldItemId, 10, 10)),
        };
        LootSystem system = new(_entities, _events, _enemies, tables, _input, new Random(1337));

        int enemy = CreateEnemy("CoinRat", Vector2.Zero);
        _entities.GetPool<StatsComponent>().Get(enemy).GoldDropMultiplier = 1.5f;
        int player = CreatePlayer(Vector2.Zero, health: 100f);
        _events.Publish(new EntityDiedEvent(enemy, player));

        Assert.Equal(1, Drops.Count);
        Assert.Equal(15, Drops.Get(Drops.Entities[0]).Quantity);

        Step();

        Assert.Equal(0, Drops.Count);
        Assert.Equal(15, InventoryOf(player).Gold);
        system.Dispose();
    }

    [Fact]
    public void GoldDropScalingRoundsAwayFromZeroAndNeverDropsBelowOneCoin()
    {
        _enemies["CoinRat"] = Enemy("CoinRat", "OddCoinPile");
        Dictionary<string, DropTableDefinition> tables = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Guaranteed"] = Table("Guaranteed", Entry("BeastHide")),
            ["TwoEntries"] = Table("TwoEntries", Entry("BanditCoin", 1, 2), Entry("RustyBlade")),
            ["WideQuantity"] = Table("WideQuantity", Entry("ArcherArrow", 2, 5)),
            ["NeverDrops"] = Table("NeverDrops", Entry("BeastHide", chance: 0f)),
            ["OddCoinPile"] = Table("OddCoinPile", Entry(LootSystem.GoldItemId, 3, 3)),
        };
        LootSystem system = new(_entities, _events, _enemies, tables, _input, new Random(1337));

        int enemy = CreateEnemy("CoinRat", Vector2.Zero);
        _entities.GetPool<StatsComponent>().Get(enemy).GoldDropMultiplier = 1.5f;
        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(5, Drops.Get(Drops.Entities[0]).Quantity);

        int tinyEnemy = CreateEnemy("CoinRat", Vector2.Zero);
        _entities.GetPool<StatsComponent>().Get(tinyEnemy).GoldDropMultiplier = 0.01f;
        _events.Publish(new EntityDiedEvent(tinyEnemy, EntityManager.InvalidEntity));

        Assert.Equal(1, Drops.Get(Drops.Entities[1]).Quantity);
        system.Dispose();
    }

    private int CreateEnemy(string classId, Vector2 position, float health = 0f)
    {
        int enemy = _entities.CreateEntity();

        _entities.AddComponent(enemy, new TransformComponent(position));
        _entities.AddComponent(enemy, new FactionComponent(Faction.HostileBeast));
        _entities.AddComponent(enemy, new StatsComponent(classId, DefensiveStyle.ParryBlock)
        {
            CurrentHealth = health,
            MaxHealth = 100f,
        });

        return enemy;
    }

    private int CreatePlayer(
        Vector2 position,
        string classId = "Vanguard",
        float health = 100f,
        int maxSlots = InventoryComponent.DefaultMaxSlots)
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new TransformComponent(position));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new FactionComponent(Faction.Player));
        _entities.AddComponent(player, new StatsComponent(classId, DefensiveStyle.ParryBlock)
        {
            CurrentHealth = health,
            MaxHealth = 100f,
        });
        _entities.AddComponent(player, new InventoryComponent(maxSlots));

        return player;
    }

    private void Step(float dt = FrameTime, params Keys[] keys)
    {
        _source.Keyboard = new KeyboardState(keys);
        _input.Update();
        _system.Update(dt);
    }

    private ComponentPool<WorldDropComponent> Drops => _entities.GetPool<WorldDropComponent>();

    private InventoryComponent InventoryOf(int entity)
    {
        return _entities.GetPool<InventoryComponent>().Get(entity);
    }

    private static EnemyDefinition Enemy(string id, string dropTableId)
    {
        return new EnemyDefinition
        {
            Id = id,
            DropTableId = dropTableId,
        };
    }

    private static DropTableDefinition Table(string id, params DropEntry[] entries)
    {
        return new DropTableDefinition
        {
            Id = id,
            Drops = entries,
        };
    }

    private static DropEntry Entry(string itemId, int minQuantity = 1, int maxQuantity = 1, float chance = 1f)
    {
        return new DropEntry
        {
            ItemId = itemId,
            MinQuantity = minQuantity,
            MaxQuantity = maxQuantity,
            Chance = chance,
        };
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
