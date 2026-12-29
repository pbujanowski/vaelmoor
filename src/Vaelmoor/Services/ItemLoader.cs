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

    /// <summary>Single-use item that restores a pool, reduces Dread or applies a timed combat effect.</summary>
    Consumable,

    /// <summary>Crafting material carried as loot or requested by a quest.</summary>
    Material,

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

    /// <summary>Off-hand ritual catalyst that trades a survival resource for a dark magic effect (T17.2).</summary>
    Catalyst,
}

/// <summary>Survival resource that an off-hand ritual catalyst spends on cast (T17.2).</summary>
public enum CatalystResource
{
    /// <summary>Not a catalyst.</summary>
    None,

    /// <summary>Spends lantern oil from <see cref="Components.StatsComponent.LanternFuel"/>.</summary>
    LanternFuel,

    /// <summary>Adds Dread to <see cref="Components.StatsComponent.CurrentDread"/>.</summary>
    Dread,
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

    /// <summary>Manifest key of the unique 64x64 inventory/shop/world-drop icon (T15.1).</summary>
    public string IconKey { get; init; } = string.Empty;

    /// <summary>Manifest key of the item's unique 64x64 sprite; matches <see cref="IconKey"/> (T15.1).</summary>
    public string SpriteKey { get; init; } = string.Empty;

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

    /// <summary>Lantern oil restored by a consumable on use (T6.4).</summary>
    public float RestoreLanternFuel { get; init; }

    /// <summary>Temporary melee damage bonus of a consumable, as a fraction (<c>0.15</c> is +15%) (T6.4).</summary>
    public float MeleeDamageBonus { get; init; }

    /// <summary>Duration of the temporary melee or monster damage bonus, in seconds (T6.4, T7.5).</summary>
    public float BuffDuration { get; init; }

    /// <summary>Damage bonus against <see cref="Components.Faction.HostileMonster"/> targets, as a fraction (T7.5).</summary>
    public float MonsterDamageBonus { get; init; }

    /// <summary>Seconds the equipped weapon keeps burning targets after a Fire Oil Flask is used (T7.5).</summary>
    public float IgniteDuration { get; init; }

    /// <summary>Burn damage per second a Fire Oil coated weapon applies (T7.5).</summary>
    public float IgniteDamagePerSecond { get; init; }

    /// <summary>Seconds one hit sets a target on fire for while the weapon is coated in Fire Oil (T7.5).</summary>
    public float IgniteBurnDuration { get; init; }

    /// <summary>Melee reach in pixels of a weapon; <c>0</c> keeps the system fallback (T6.4).</summary>
    public float Reach { get; init; }

    /// <summary>Extra backstab factor of a weapon; <c>0.35</c> raises the multiplier by 35% (T6.4).</summary>
    public float BackstabBonus { get; init; }

    /// <summary>Per-weapon attack windup in seconds; <c>0</c> keeps the combat tuning default (T26.2).</summary>
    public float Windup { get; init; }

    /// <summary>Per-weapon active damage window in seconds; <c>0</c> keeps the combat tuning default (T26.2).</summary>
    public float Active { get; init; }

    /// <summary>Per-weapon attack recovery in seconds; <c>0</c> keeps the tuning default (T26.2).</summary>
    public float Recovery { get; init; }

    /// <summary>
    /// Half-angle of the weapon's frontal arc in degrees; <c>0</c> keeps the tuning cone. A smaller angle is a
    /// narrower weapon and a larger angle sweeps a wider arc (T26.2).
    /// </summary>
    public float Arc { get; init; }

    /// <summary>
    /// Recovery multiplier of a weapon; <c>1.0</c> is the baseline and a lower value reloads faster (T6.4).
    /// </summary>
    public float RecoveryMultiplier { get; init; } = 1f;

    /// <summary>Largest stack of this item; <c>0</c> means unlimited (T6.4).</summary>
    public int MaxStack { get; init; }

    /// <summary>Resource that an off-hand ritual catalyst spends on cast (T17.2).</summary>
    public CatalystResource CatalystResource { get; init; }

    /// <summary>Amount of <see cref="CatalystResource"/> spent by one catalyst cast (T17.2).</summary>
    public float CatalystCost { get; init; }

    /// <summary>Reach or radius in pixels of a catalyst effect (T17.2).</summary>
    public float CatalystRange { get; init; }

    /// <summary>Direct damage dealt by a catalyst cast (T17.2).</summary>
    public float CatalystDamage { get; init; }

    /// <summary>Frontal cone dot threshold of a catalyst cast; zero or less makes the cast radial (T17.2).</summary>
    public float CatalystConeDot { get; init; }

    /// <summary>Movement multiplier of the slow a catalyst applies (T17.2).</summary>
    public float CatalystSlowMultiplier { get; init; }

    /// <summary>Seconds a catalyst slow lasts (T17.2).</summary>
    public float CatalystSlowDuration { get; init; }

    /// <summary>Seconds a catalyst staggers affected targets (T17.2).</summary>
    public float CatalystStaggerDuration { get; init; }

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
            || dto.RestoreHealth < 0f || dto.RestoreStamina < 0f || dto.ReduceDread < 0f
            || dto.RestoreLanternFuel < 0f || dto.MeleeDamageBonus < 0f || dto.BuffDuration < 0f
            || dto.MonsterDamageBonus < 0f || dto.IgniteDuration < 0f || dto.IgniteDamagePerSecond < 0f
            || dto.IgniteBurnDuration < 0f
            || dto.CatalystCost < 0f || dto.CatalystRange < 0f || dto.CatalystDamage < 0f
            || dto.CatalystSlowMultiplier < 0f || dto.CatalystSlowDuration < 0f
            || dto.CatalystStaggerDuration < 0f
            || dto.Reach < 0f || dto.BackstabBonus < 0f || dto.MaxStack < 0
            || dto.Windup < 0f || dto.Active < 0f || dto.Recovery < 0f || dto.Arc < 0f)
        {
            warn($"Skipping item '{id}' in {path}: stats and consumable effects cannot be negative.");
            return false;
        }

        if (dto.Arc > WeaponArchetype.MaxArcDegrees)
        {
            warn($"Skipping item '{id}' in {path}: 'arc' must be at most {WeaponArchetype.MaxArcDegrees} degrees.");
            return false;
        }

        if (!TryParseCatalystResource(dto.CatalystResource, out CatalystResource catalystResource))
        {
            warn($"Skipping item '{id}' in {path}: unknown catalyst resource '{dto.CatalystResource}'.");
            return false;
        }

        bool isCatalyst = weaponType == WeaponType.Catalyst;

        if (isCatalyst && (catalystResource == CatalystResource.None || dto.CatalystCost <= 0f || dto.CatalystRange <= 0f))
        {
            warn($"Skipping item '{id}' in {path}: a catalyst needs a resource, a positive 'catalystCost' and a positive 'catalystRange'.");
            return false;
        }

        if (!isCatalyst && catalystResource != CatalystResource.None)
        {
            warn($"Skipping item '{id}' in {path}: only off-hand catalysts may set 'catalystResource'.");
            return false;
        }

        if (dto.RecoveryMultiplier < 0f || dto.RecoveryMultiplier > 1f)
        {
            warn($"Skipping item '{id}' in {path}: 'recoveryMultiplier' must be in the [0, 1] range; 0 selects the 1.0 default.");
            return false;
        }

        bool hasConsumableEffect = dto.RestoreHealth > 0f || dto.RestoreStamina > 0f || dto.ReduceDread > 0f
            || dto.RestoreLanternFuel > 0f || dto.MeleeDamageBonus > 0f || dto.MonsterDamageBonus > 0f
            || dto.IgniteDuration > 0f || dto.IgniteDamagePerSecond > 0f;

        if (type == ItemType.Consumable && !hasConsumableEffect)
        {
            warn($"Skipping item '{id}' in {path}: a consumable needs at least one positive effect.");
            return false;
        }

        if (type != ItemType.Consumable && hasConsumableEffect)
        {
            warn($"Skipping item '{id}' in {path}: only consumables may restore health, stamina, Dread or lantern fuel, or grant a damage or ignite effect.");
            return false;
        }

        if ((dto.MeleeDamageBonus > 0f || dto.MonsterDamageBonus > 0f) && dto.BuffDuration <= 0f)
        {
            warn($"Skipping item '{id}' in {path}: a damage bonus needs a positive 'buffDuration'.");
            return false;
        }

        if ((dto.IgniteDuration > 0f) != (dto.IgniteDamagePerSecond > 0f))
        {
            warn($"Skipping item '{id}' in {path}: 'igniteDuration' and 'igniteDamagePerSecond' must be set together.");
            return false;
        }

        if (dto.IgniteBurnDuration > 0f && dto.IgniteDuration <= 0f)
        {
            warn($"Skipping item '{id}' in {path}: 'igniteBurnDuration' needs a positive 'igniteDuration'.");
            return false;
        }

        definition = new ItemDefinition
        {
            Id = id,
            NameKey = dto.NameKey.Trim(),
            DescriptionKey = dto.DescriptionKey.Trim(),
            IconKey = dto.IconKey?.Trim() ?? string.Empty,
            SpriteKey = dto.SpriteKey?.Trim() ?? string.Empty,
            Type = type,
            WeaponType = weaponType,
            Damage = dto.Damage,
            Defense = dto.Defense,
            RequiredClass = dto.RequiredClass?.Trim() ?? string.Empty,
            RestoreHealth = dto.RestoreHealth,
            RestoreStamina = dto.RestoreStamina,
            ReduceDread = dto.ReduceDread,
            RestoreLanternFuel = dto.RestoreLanternFuel,
            MeleeDamageBonus = dto.MeleeDamageBonus,
            BuffDuration = dto.BuffDuration,
            MonsterDamageBonus = dto.MonsterDamageBonus,
            IgniteDuration = dto.IgniteDuration,
            IgniteDamagePerSecond = dto.IgniteDamagePerSecond,
            IgniteBurnDuration = dto.IgniteBurnDuration,
            CatalystResource = catalystResource,
            CatalystCost = dto.CatalystCost,
            CatalystRange = dto.CatalystRange,
            CatalystDamage = dto.CatalystDamage,
            CatalystConeDot = dto.CatalystConeDot,
            CatalystSlowMultiplier = dto.CatalystSlowMultiplier,
            CatalystSlowDuration = dto.CatalystSlowDuration,
            CatalystStaggerDuration = dto.CatalystStaggerDuration,
            Reach = dto.Reach,
            BackstabBonus = dto.BackstabBonus,
            Windup = dto.Windup,
            Active = dto.Active,
            Recovery = dto.Recovery,
            Arc = dto.Arc,
            RecoveryMultiplier = dto.RecoveryMultiplier > 0f ? dto.RecoveryMultiplier : 1f,
            MaxStack = dto.MaxStack,
        };

        return true;
    }

    private static bool TryParseCatalystResource(string? value, out CatalystResource resource)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            resource = CatalystResource.None;
            return true;
        }

        return Enum.TryParse(value, ignoreCase: true, out resource) && Enum.IsDefined(resource);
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
            ItemType.OffHand => weaponType is WeaponType.Shield or WeaponType.Lantern or WeaponType.Catalyst,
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

        public string? IconKey { get; set; }

        public string? SpriteKey { get; set; }

        public string? Type { get; set; }

        public string? WeaponType { get; set; }

        public float Damage { get; set; }

        public float Defense { get; set; }

        public string? RequiredClass { get; set; }

        public float RestoreHealth { get; set; }

        public float RestoreStamina { get; set; }

        public float ReduceDread { get; set; }

        public float RestoreLanternFuel { get; set; }

        public float MeleeDamageBonus { get; set; }

        public float BuffDuration { get; set; }

        public float MonsterDamageBonus { get; set; }

        public float IgniteDuration { get; set; }

        public float IgniteDamagePerSecond { get; set; }

        public float IgniteBurnDuration { get; set; }

        public string? CatalystResource { get; set; }

        public float CatalystCost { get; set; }

        public float CatalystRange { get; set; }

        public float CatalystDamage { get; set; }

        public float CatalystConeDot { get; set; }

        public float CatalystSlowMultiplier { get; set; }

        public float CatalystSlowDuration { get; set; }

        public float CatalystStaggerDuration { get; set; }

        public float Reach { get; set; }

        public float BackstabBonus { get; set; }

        public float Windup { get; set; }

        public float Active { get; set; }

        public float Recovery { get; set; }

        public float Arc { get; set; }

        public float RecoveryMultiplier { get; set; }

        public int MaxStack { get; set; }
    }
}
