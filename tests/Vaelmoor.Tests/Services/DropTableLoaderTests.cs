using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class DropTableLoaderTests : IDisposable
{
    private readonly string _directory;

    public DropTableLoaderTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-drops-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void ShippedDropTablesResolveEveryEnemyDropTableId()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables();

        Assert.Equal(11, tables.Count);

        foreach (EnemyDefinition enemy in enemies.Values)
        {
            Assert.True(
                tables.ContainsKey(enemy.DropTableId),
                $"Enemy '{enemy.Id}' references missing drop table '{enemy.DropTableId}'.");
        }
    }

    [Fact]
    public void ShippedDropEntriesAreValid()
    {
        foreach (DropTableDefinition table in DropTableLoader.LoadDropTables().Values)
        {
            Assert.False(string.IsNullOrWhiteSpace(table.Id));
            Assert.NotEmpty(table.Drops);

            foreach (DropEntry entry in table.Drops)
            {
                Assert.False(string.IsNullOrWhiteSpace(entry.ItemId));
                Assert.InRange(entry.MinQuantity, 1, entry.MaxQuantity);
                Assert.InRange(entry.Chance, float.Epsilon, 1f);
            }
        }
    }

    [Fact]
    public void LookupIsCaseInsensitive()
    {
        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables();

        Assert.True(tables.TryGetValue("direwolfdrops", out DropTableDefinition? table));
        Assert.Equal("DireWolfDrops", table.Id);
    }

    [Fact]
    public void LoadRejectsBlankDirectory()
    {
        Assert.Throws<ArgumentException>(() => DropTableLoader.LoadDropTables(" "));
    }

    [Fact]
    public void MissingFileReturnsEmptyMapAndWarns()
    {
        List<string> warnings = new();

        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables(_directory, warnings.Add);

        Assert.Empty(tables);
        Assert.Single(warnings);
        Assert.Contains("not found", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidJsonReturnsEmptyMapAndWarns()
    {
        WriteDropTablesFile("{ this is not json");
        List<string> warnings = new();

        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables(_directory, warnings.Add);

        Assert.Empty(tables);
        Assert.Single(warnings);
        Assert.Contains("invalid JSON", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void FileWithoutDropTablesArrayWarns()
    {
        WriteDropTablesFile("""{ "other": [] }""");
        List<string> warnings = new();

        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables(_directory, warnings.Add);

        Assert.Empty(tables);
        Assert.Single(warnings);
        Assert.Contains("no 'dropTables' array", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ValidTableIsTrimmedAndParsed()
    {
        WriteDropTablesFile(
            """
            {
              "dropTables": [
                {
                  "id": "  DireWolfDrops  ",
                  "drops": [
                    { "itemId": "  BeastHide  ", "minQuantity": 2, "maxQuantity": 4, "chance": 0.5 }
                  ]
                }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables(_directory, warnings.Add);

        DropTableDefinition table = Assert.Single(tables).Value;
        Assert.Equal("DireWolfDrops", table.Id);
        DropEntry entry = Assert.Single(table.Drops);
        Assert.Equal("BeastHide", entry.ItemId);
        Assert.Equal(2, entry.MinQuantity);
        Assert.Equal(4, entry.MaxQuantity);
        Assert.Equal(0.5f, entry.Chance);
        Assert.Empty(warnings);
    }

    [Fact]
    public void MissingQuantitiesAndChanceUseDefaults()
    {
        WriteDropTablesFile(
            """
            {
              "dropTables": [
                { "id": "Loot", "drops": [ { "itemId": "BeastHide" } ] }
              ]
            }
            """);

        DropEntry entry = Assert.Single(DropTableLoader.LoadDropTables(_directory)["Loot"].Drops);

        Assert.Equal(1, entry.MinQuantity);
        Assert.Equal(1, entry.MaxQuantity);
        Assert.Equal(1f, entry.Chance);
    }

    [Fact]
    public void BlankTableIdIsSkippedWithAWarning()
    {
        WriteDropTablesFile(
            """
            {
              "dropTables": [
                { "id": "   ", "drops": [ { "itemId": "BeastHide" } ] }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables(_directory, warnings.Add);

        Assert.Empty(tables);
        Assert.Single(warnings);
        Assert.Contains("missing 'id'", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void NullTableEntryIsSkippedWithAWarning()
    {
        WriteDropTablesFile("""{ "dropTables": [ null ] }""");
        List<string> warnings = new();

        Assert.Empty(DropTableLoader.LoadDropTables(_directory, warnings.Add));
        Assert.Single(warnings);
        Assert.Contains("null drop table", warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "itemId": "  " }""")]
    [InlineData("""{ "itemId": "BeastHide", "minQuantity": 0 }""")]
    [InlineData("""{ "itemId": "BeastHide", "minQuantity": 3, "maxQuantity": 2 }""")]
    [InlineData("""{ "itemId": "BeastHide", "chance": 0 }""")]
    [InlineData("""{ "itemId": "BeastHide", "chance": 1.5 }""")]
    public void InvalidDropEntryIsSkippedWithAWarning(string entryJson)
    {
        WriteDropTablesFile(
            $$"""
            {
              "dropTables": [
                { "id": "Loot", "drops": [ {{entryJson}}, { "itemId": "WolfFang" } ] }
              ]
            }
            """);
        List<string> warnings = new();

        DropTableDefinition table = DropTableLoader.LoadDropTables(_directory, warnings.Add)["Loot"];

        DropEntry entry = Assert.Single(table.Drops);
        Assert.Equal("WolfFang", entry.ItemId);
        Assert.Single(warnings);
        Assert.Contains("Skipping drop entry", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void TableWithoutValidEntriesLoadsEmptyWithAWarning()
    {
        WriteDropTablesFile(
            """
            {
              "dropTables": [
                { "id": "Loot", "drops": [ { "itemId": "BeastHide", "chance": 0 } ] }
              ]
            }
            """);
        List<string> warnings = new();

        DropTableDefinition table = DropTableLoader.LoadDropTables(_directory, warnings.Add)["Loot"];

        Assert.Empty(table.Drops);
        Assert.Equal(2, warnings.Count);
        Assert.Contains("has no valid drops", warnings[1], StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateTableIdKeepsTheFirstDefinition()
    {
        WriteDropTablesFile(
            """
            {
              "dropTables": [
                { "id": "Loot", "drops": [ { "itemId": "BeastHide" } ] },
                { "id": "Loot", "drops": [ { "itemId": "WolfFang" } ] }
              ]
            }
            """);
        List<string> warnings = new();

        DropTableDefinition table = DropTableLoader.LoadDropTables(_directory, warnings.Add)["Loot"];

        Assert.Equal("BeastHide", Assert.Single(table.Drops).ItemId);
        Assert.Single(warnings);
        Assert.Contains("duplicate drop table", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void SpawnDropCreatesAPickupEntityAtTheGivenPosition()
    {
        EntityManager entities = new();
        Vector2 position = new(320f, 260f);

        int drop = DropTableLoader.SpawnDrop(entities, "BeastHide", 2, position);

        Assert.True(entities.IsAlive(drop));
        Assert.Equal(position, entities.GetPool<TransformComponent>().Get(drop).Position);
        Assert.Equal("BeastHide", entities.GetPool<WorldDropComponent>().Get(drop).ItemId);
        Assert.Equal(2, entities.GetPool<WorldDropComponent>().Get(drop).Quantity);
        Assert.Equal(
            "icon_beast_hide",
            entities.GetPool<SpriteComponent>().Get(drop).TextureKey);
        Assert.Equal(Color.White, entities.GetPool<SpriteComponent>().Get(drop).Tint);
        int fallback = DropTableLoader.SpawnDrop(entities, "UnknownItem", 1, position);
        Assert.Equal(DropTableLoader.LootTextureKey, entities.GetPool<SpriteComponent>().Get(fallback).TextureKey);
        Assert.False(entities.HasComponent<ColliderComponent>(drop));
        Assert.False(entities.HasComponent<VelocityComponent>(drop));
    }

    [Fact]
    public void SpawnDropRejectsNullEntityManager()
    {
        Assert.Throws<ArgumentNullException>(() => DropTableLoader.SpawnDrop(null!, "BeastHide", 1, Vector2.Zero));
    }

    private void WriteDropTablesFile(string json)
    {
        File.WriteAllText(Path.Combine(_directory, DropTableLoader.DropTablesFileName), json);
    }
}
