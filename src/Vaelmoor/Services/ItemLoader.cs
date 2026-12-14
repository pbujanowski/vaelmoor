using System.Diagnostics;
using System.Text.Json;

namespace Vaelmoor.Services;

/// <summary>Broad category of an item, matching the <c>type</c> field of <c>Data/Items/items.json</c>.</summary>
public enum ItemType
{
    /// <summary>One- or two-handed weapon used in the main hand.</summary>
    Weapon,

    /// <summary>Shield or Lantern used in the off hand.</summary>
    OffHand,

    /// <summary>Body armor worn in the armor slot.</summary>
    Armor,

    /// <summary>Single-use item that restores a pool or reduces Dread.</summary>
    Consumable,

    /// <summary>Story item that cannot be equipped or consumed.</summary>
    QuestItem,
}

/// <summary>
/// Weapon family of an item. The off-hand families (<see cref="Shield"/> and <see cref="Lantern"/>) share the
/// enum with the main-hand weapons because <c>items.json</c> uses one <c>weaponType</c> field for both.
/// </summary>
public enum WeaponType
{
    /// <summary>Not a weapon; used by armor, consumables and quest items.</summary>
    None,

    /// <summary>Vanguard main-hand weapon.</summary>
    Sword,

    /// <summary>Stalker main-hand weapon.</summary>
    Dagger,

    /// <summary>Two-handed WitchHunter weapon; occupies both hands.</summary>
    Bow,

    /// <summary>Two-handed WitchHunter weapon; occupies both hands.</summary>
    Crossbow,

    /// <summary>Vanguard off-hand defense.</summary>
    Shield,

    /// <summary>Off-hand light source; usable by every class.</summary>
    Lantern,
}

/// <summary>
/// Immutable definition of one item, loaded from <c>Data/Items/items.json</c>. Values are pure data; the
/// <see cref="InventoryService"/> enforces the class restriction and hand rules.
/// </summary>
public sealed class ItemDefinition
{
    public string Id { get; init; } = string.Empty;

    /// <summary>Localization key of the display name, for example <c>item.rustyBlade.name</c>.</summary>
    public string NameKey { get; init; } = string.Empty;

    /// <summary>Localization key of the flavor/description text.</summary>
    public string DescriptionKey { get; init; } = string.Empty;

    public ItemType Type { get; init; }

    /// <summary>Weapon family; <see cref="WeaponType.None"/> for armor, consumables and quest items.</summary>
    public WeaponType WeaponType { get; init; }

    /// <summary>Bonus damage when used in the main hand; never negative.</summary>
    public float Damage { get; init; }

    /// <summary>Bonus defense from armor or an off-hand shield; never negative.</summary>
    public float Defense { get; init; }

    /// <summary>Class id allowed to equip the item; empty means every class may equip it.</summary>
    public string RequiredClass { get; init; } = string.Empty;

    /// <summary>Health restored by a consumable on use.</summary>
    public float RestoreHealth { get; init; }

    /// <summary>Stamina restored by a consumable on use.</summary>
    public float RestoreStamina { get; init; }

    /// <summary>Dread removed by a consumable on use.</summary>
    public float ReduceDread { get; init; }

    /// <summary>Bow and crossbow need both hands, so equipping one frees the off-hand slot.</summary>
    public bool IsTwoHanded => WeaponType is WeaponType.Bow or WeaponType.Crossbow;
}

/// <summary>
/// Loads data-driven item definitions. A missing file, invalid JSON or malformed entry is reported through the
/// warning sink and skipped; loading never throws because of user data (AGENTS.md fallback rule).
/// </summary>
public static class ItemLoader
{
    public const string ItemsFileName = "items.json";

    private const string ItemsFolderName = "Items";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads the shipped items from <c>{AppContext.BaseDirectory}/Data/Items/items.json</c>.</summary>
    public static IReadOnlyDictionary<string, ItemDefinition> LoadItems(Action<string>? warningSink = null)
    {
        return LoadItems(Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, ItemsFolderName), warningSink);
    }

    /// <summary>
    /// Loads all valid items from <c>{itemsDirectory}/items.json</c>, keyed by <see cref="ItemDefinition.Id"/>
    /// using a case-insensitive comparer. Invalid entries are skipped with a warning.
    /// </summary>
    public static IReadOnlyDictionary<string, ItemDefinition> LoadItems(string itemsDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemsDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(itemsDirectory, ItemsFileName);

        if (!File.Exists(path))
        {
            warn($"Item data file not found: {path}");
            return items;
        }

        ItemFileDto? file = ReadItemFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return items;
        }

        if (file?.Items is null)
        {
            warn(file is null
                ? $"Item data file is empty or null: {path}"
                : $"Item data file has no 'items' array: {path}");

            return items;
        }

        for (int i = 0; i < file.Items.Length; i++)
        {
            ItemDefinitionDto? dto = file.Items[i];

            if (dto is null)
            {
                warn($"Skipping null item entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreateDefinition(dto, i, path, warn, out ItemDefinition definition))
            {
                continue;
            }

            if (!items.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate item '{definition.Id}' in {path}; the first definition wins.");
            }
        }

        return items;
    }

    private static ItemFileDto? ReadItemFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<ItemFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Item data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Item data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Item data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static bool TryCreateDefinition(
        ItemDefinitionDto dto,
        int index,
        string path,
        Action<string> warn,
        out ItemDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping item entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        string id = dto.Id.Trim();

        if (string.IsNullOrWhiteSpace(dto.NameKey))
        {
            warn($"Skipping item '{id}' in {path}: missing 'nameKey'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.DescriptionKey))
        {
            warn($"Skipping item '{id}' in {path}: missing 'descriptionKey'.");
            return false;
        }

        if (!Enum.TryParse(dto.Type, ignoreCase: true, out ItemType type) || !Enum.IsDefined(type))
        {
            warn($"Skipping item '{id}' in {path}: unknown item type '{dto.Type}'.");
            return false;
        }

        if (!TryParseWeaponType(dto.WeaponType, out WeaponType weaponType))
        {
            warn($"Skipping item '{id}' in {path}: unknown weapon type '{dto.WeaponType}'.");
            return false;
        }

        if (!IsWeaponTypeValidForItemType(type, weaponType))
        {
            warn($"Skipping item '{id}' in {path}: weapon type '{weaponType}' is not valid for item type '{type}'.");
            return false;
        }

        if (dto.Damage < 0f || dto.Defense < 0f
            || dto.RestoreHealth < 0f || dto.RestoreStamina < 0f || dto.ReduceDread < 0f)
        {
            warn($"Skipping item '{id}' in {path}: stats and consumable effects cannot be negative.");
            return false;
        }

        bool hasConsumableEffect = dto.RestoreHealth > 0f || dto.RestoreStamina > 0f || dto.ReduceDread > 0f;

        if (type == ItemType.Consumable && !hasConsumableEffect)
        {
            warn($"Skipping item '{id}' in {path}: a consumable needs at least one positive effect.");
            return false;
        }

        if (type != ItemType.Consumable && hasConsumableEffect)
        {
            warn($"Skipping item '{id}' in {path}: only consumables may restore health, stamina or Dread.");
            return false;
        }

        definition = new ItemDefinition
        {
            Id = id,
            NameKey = dto.NameKey.Trim(),
            DescriptionKey = dto.DescriptionKey.Trim(),
            Type = type,
            WeaponType = weaponType,
            Damage = dto.Damage,
            Defense = dto.Defense,
            RequiredClass = dto.RequiredClass?.Trim() ?? string.Empty,
            RestoreHealth = dto.RestoreHealth,
            RestoreStamina = dto.RestoreStamina,
            ReduceDread = dto.ReduceDread,
        };

        return true;
    }

    private static bool TryParseWeaponType(string? value, out WeaponType weaponType)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            weaponType = WeaponType.None;
            return true;
        }

        return Enum.TryParse(value, ignoreCase: true, out weaponType) && Enum.IsDefined(weaponType);
    }

    private static bool IsWeaponTypeValidForItemType(ItemType type, WeaponType weaponType)
    {
        return type switch
        {
            ItemType.Weapon => weaponType is WeaponType.Sword or WeaponType.Dagger or WeaponType.Bow or WeaponType.Crossbow,
            ItemType.OffHand => weaponType is WeaponType.Shield or WeaponType.Lantern,
            _ => weaponType == WeaponType.None,
        };
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[ItemLoader] " + message);
    }

    private sealed class ItemFileDto
    {
        public ItemDefinitionDto?[]? Items { get; set; }
    }

    private sealed class ItemDefinitionDto
    {
        public string? Id { get; set; }

        public string? NameKey { get; set; }

        public string? DescriptionKey { get; set; }

        public string? Type { get; set; }

        public string? WeaponType { get; set; }

        public float Damage { get; set; }

        public float Defense { get; set; }

        public string? RequiredClass { get; set; }

        public float RestoreHealth { get; set; }

        public float RestoreStamina { get; set; }

        public float ReduceDread { get; set; }
    }
}
