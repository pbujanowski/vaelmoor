using System.Text.Json.Nodes;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Integration;

/// <summary>
/// T23.6 consolidation guards: retired BloodChalice saves migrate to gold, legacy forge upgrade fields in old save
/// JSON are ignored without a crash, and unknown removed item ids load safely.
/// </summary>
#pragma warning disable CA1707 // Type name follows the task spec.
public sealed class T23_6ConsolidationTests : IDisposable
#pragma warning restore CA1707
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-t236-" + Guid.NewGuid().ToString("N"));
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items = ItemLoader.LoadItems();
    private readonly QuestService _quests;
    private readonly InventoryService _inventory;
    private readonly SaveService _save;
    private readonly List<string> _warnings = new();

    public T23_6ConsolidationTests()
    {
        _quests = new QuestService(
            _entities,
            _events,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, EnemyDefinition>(StringComparer.OrdinalIgnoreCase));
        _inventory = new InventoryService(_entities, _items, RelicCatalog.Default, _events);
        _save = new SaveService(_entities, _quests, _inventory, saveDirectory: _directory, warningSink: _warnings.Add);
    }

    public void Dispose()
    {
        _save.Dispose();
        _quests.Dispose();

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    [Fact]
    public void LegacySaveWithBloodChaliceUpgradeLevelAndUnknownIdLoadsSafely()
    {
        SaveData data = new()
        {
            SlotId = "LegacySlot",
            ClassId = "Vanguard",
            Level = 1,
            Gold = 10,
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
            StaminaRegenRate = 10f,
            InventoryItems = new List<InventoryItemSaveData>
            {
                new() { ItemId = "RustyBlade", Quantity = 1 },
                new() { ItemId = SaveService.LegacyBloodChaliceItemId, Quantity = 2 },
                new() { ItemId = "RetiredTrinket", Quantity = 1 },
            },
            EquippedItems = new EquipmentSaveData
            {
                MainHandItemId = "RustyBlade",
                OffHandItemId = SaveService.LegacyBloodChaliceItemId,
            },
        };

        Assert.True(_save.Save(data));

        // Write the retired T7.5 forge upgrade field back into the saved inventory stack, as an old save has it.
        string path = Path.Combine(_directory, "save_LegacySlot.json");
        Assert.True(File.Exists(path));
        JsonNode root = JsonNode.Parse(File.ReadAllText(path))!;
        root["InventoryItems"]![0]!["UpgradeLevel"] = 2;
        File.WriteAllText(path, root.ToJsonString());

        SaveData? loaded = _save.Load();
        Assert.NotNull(loaded);

        int player = CreatePlayer();
        Assert.True(_save.Apply(player, loaded!));

        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        EquipmentComponent equipment = _entities.GetPool<EquipmentComponent>().Get(player);

        // Two retired chalices convert to gold once; the unknown id stays inert and the off-hand falls back to empty.
        Assert.Equal(10 + (2 * SaveService.LegacyBloodChaliceGoldConversion), inventory.Gold);
        Assert.DoesNotContain(inventory.Items, slot => slot.ItemId == SaveService.LegacyBloodChaliceItemId);
        Assert.Contains(inventory.Items, slot => slot.ItemId == "RustyBlade");
        Assert.Equal("RustyBlade", equipment.MainHandItemId);
        Assert.Equal(string.Empty, equipment.OffHandItemId);
        Assert.Contains(_warnings, warning => warning.Contains("BloodChalice", StringComparison.Ordinal));

        // Applying a second time does not pay the retired-item gold a second time.
        Assert.True(_save.Apply(player, loaded!));
        Assert.Equal(10 + (2 * SaveService.LegacyBloodChaliceGoldConversion), inventory.Gold);
    }

    private int CreatePlayer()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent());
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new FactionComponent(Faction.Player));
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock));
        _entities.AddComponent(player, new SkillComponent());
        _entities.AddComponent(player, new InventoryComponent());
        _entities.AddComponent(player, new EquipmentComponent());
        return player;
    }
}
