using System.Diagnostics;
using System.Text.Json;

using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Systems;

namespace Vaelmoor.Services;

/// <summary>
/// One weighted entry of a drop table (T3.5). The chance is rolled independently for every entry when an
/// enemy dies, so a table with two entries can drop zero, one or both items.
/// </summary>
public sealed class DropEntry
{
    /// <summary>Identifier of the item that is spawned as a world drop.</summary>
    public string ItemId { get; init; } = string.Empty;

    /// <summary>Lowest quantity of one successful roll.</summary>
    public int MinQuantity { get; init; } = 1;

    /// <summary>Highest quantity of one successful roll.</summary>
    public int MaxQuantity { get; init; } = 1;

    /// <summary>Success probability in the <c>(0, 1]</c> range; <c>1</c> always drops.</summary>
    public float Chance { get; init; } = 1f;
}

/// <summary>
/// Immutable drop table, referenced by <see cref="EnemyDefinition.DropTableId"/>, loaded from
/// <c>Data/Items/dropTables.json</c>. Values are pure data; <see cref="Systems.LootSystem"/> rolls them.
/// </summary>
public sealed class DropTableDefinition
{
    public string Id { get; init; } = string.Empty;

    /// <summary>Entries rolled independently on death; an empty table never drops anything.</summary>
    public IReadOnlyList<DropEntry> Drops { get; init; } = Array.Empty<DropEntry>();
}

/// <summary>
/// Loads data-driven drop tables. A missing file, invalid JSON or malformed entry is reported through the
/// warning sink and skipped; loading never throws because of user data (AGENTS.md fallback rule).
/// </summary>
public static class DropTableLoader
{
    public const string DropTablesFileName = "dropTables.json";

    /// <summary>Shared greybox sprite key of every world drop; item-specific art arrives with the asset pipeline (T5.1).</summary>
    public const string LootTextureKey = "loot/drop";

    private const string ItemsFolderName = "Items";

    private static readonly Point _lootFrameSize = new(AssetResolution.LootWorldFrame, AssetResolution.LootWorldFrame);

    private static readonly Color _lootTint = new(242, 206, 110);

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads the shipped drop tables from <c>{AppContext.BaseDirectory}/Data/Items/dropTables.json</c>.</summary>
    public static IReadOnlyDictionary<string, DropTableDefinition> LoadDropTables(Action<string>? warningSink = null)
    {
        return LoadDropTables(Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, ItemsFolderName), warningSink);
    }

    /// <summary>
    /// Loads all valid drop tables from <c>{itemsDirectory}/dropTables.json</c>, keyed by
    /// <see cref="DropTableDefinition.Id"/> using a case-insensitive comparer. Invalid entries are skipped.
    /// </summary>
    public static IReadOnlyDictionary<string, DropTableDefinition> LoadDropTables(string itemsDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemsDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, DropTableDefinition> tables = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(itemsDirectory, DropTablesFileName);

        if (!File.Exists(path))
        {
            warn($"Drop table data file not found: {path}");
            return tables;
        }

        DropTableFileDto? file = ReadDropTableFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return tables;
        }

        if (file?.DropTables is null)
        {
            warn(file is null
                ? $"Drop table data file is empty or null: {path}"
                : $"Drop table data file has no 'dropTables' array: {path}");

            return tables;
        }

        for (int i = 0; i < file.DropTables.Length; i++)
        {
            DropTableDto? dto = file.DropTables[i];

            if (dto is null)
            {
                warn($"Skipping null drop table entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreateDefinition(dto, i, path, warn, out DropTableDefinition definition))
            {
                continue;
            }

            if (!tables.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate drop table '{definition.Id}' in {path}; the first definition wins.");
            }
        }

        return tables;
    }

    /// <summary>
    /// Creates an empty drop entity in <paramref name="entities"/> at <paramref name="position"/>. The entity
    /// carries only the components the pickup and render systems need, so drops never block movement or attacks.
    /// </summary>
    public static int SpawnDrop(EntityManager entities, string itemId, int quantity, Vector2 position)
    {
        ArgumentNullException.ThrowIfNull(entities);

        int drop = entities.CreateEntity();
        string iconKey = EquipmentVisualRules.ResolveIconTextureKey(itemId);
        bool hasItemIcon = iconKey.Length > 0;

        entities.AddComponent(drop, new TransformComponent(position));
        entities.AddComponent(drop, new SpriteComponent(
            hasItemIcon ? iconKey : LootTextureKey,
            _lootFrameSize,
            hasItemIcon ? Color.White : _lootTint));
        entities.AddComponent(drop, new WorldDropComponent(itemId, quantity));

        return drop;
    }

    private static DropTableFileDto? ReadDropTableFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<DropTableFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Drop table data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Drop table data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Drop table data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static bool TryCreateDefinition(
        DropTableDto dto,
        int index,
        string path,
        Action<string> warn,
        out DropTableDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping drop table entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        string id = dto.Id.Trim();
        DropEntryDto?[]? drops = dto.Drops;
        List<DropEntry> entries = new(drops?.Length ?? 0);

        if (drops is not null)
        {
            for (int i = 0; i < drops.Length; i++)
            {
                if (!TryCreateEntry(drops[i], id, i, path, warn, out DropEntry entry))
                {
                    continue;
                }

                entries.Add(entry);
            }
        }

        if (entries.Count == 0)
        {
            warn($"Drop table '{id}' in {path} has no valid drops; it will never drop anything.");
        }

        definition = new DropTableDefinition
        {
            Id = id,
            Drops = entries,
        };

        return true;
    }

    private static bool TryCreateEntry(
        DropEntryDto? dto,
        string tableId,
        int index,
        string path,
        Action<string> warn,
        out DropEntry entry)
    {
        entry = null!;

        if (dto is null)
        {
            warn($"Skipping null drop entry {index} of table '{tableId}' in {path}.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.ItemId))
        {
            warn($"Skipping drop entry {index} of table '{tableId}' in {path}: missing 'itemId'.");
            return false;
        }

        if (dto.MinQuantity < 1 || dto.MaxQuantity < dto.MinQuantity)
        {
            warn($"Skipping drop entry '{dto.ItemId}' of table '{tableId}' in {path}: quantities must satisfy 1 <= minQuantity <= maxQuantity.");
            return false;
        }

        if (!(dto.Chance > 0f && dto.Chance <= 1f))
        {
            warn($"Skipping drop entry '{dto.ItemId}' of table '{tableId}' in {path}: 'chance' must be in the (0, 1] range.");
            return false;
        }

        entry = new DropEntry
        {
            ItemId = dto.ItemId.Trim(),
            MinQuantity = dto.MinQuantity,
            MaxQuantity = dto.MaxQuantity,
            Chance = dto.Chance,
        };

        return true;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[DropTableLoader] " + message);
    }

    private sealed class DropTableFileDto
    {
        public DropTableDto?[]? DropTables { get; set; }
    }

    private sealed class DropTableDto
    {
        public string? Id { get; set; }

        public DropEntryDto?[]? Drops { get; set; }
    }

    private sealed class DropEntryDto
    {
        public string? ItemId { get; set; }

        public int MinQuantity { get; set; } = 1;

        public int MaxQuantity { get; set; } = 1;

        public float Chance { get; set; } = 1f;
    }
}
