using System.Diagnostics;
using System.Text.Json;

using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>
/// Immutable definition of one rigid player class, loaded from <c>Data/Classes/classes.json</c>.
/// The loader validates entries so a single broken class never prevents the others from loading.
/// </summary>
public sealed class ClassDefinition
{
    public string Id { get; init; } = string.Empty;

    public DefensiveStyle DefensiveStyle { get; init; }

    /// <summary>Fixed weapon types this class is proficient with (for example Sword, Shield, Dagger, Bow).</summary>
    public IReadOnlyList<string> WeaponAffinities { get; init; } = Array.Empty<string>();

    public int Strength { get; init; }

    public int Dexterity { get; init; }

    public int Vitality { get; init; }

    public int Endurance { get; init; }

    public float MaxHealth { get; init; }

    public float MaxStamina { get; init; }

    public float StaminaRegenRate { get; init; }

    public int NextLevelXP { get; init; }
}

/// <summary>
/// Loads data-driven game definitions. A missing file, invalid JSON or malformed entry is reported through
/// the warning sink and skipped; loading never throws because of user data (AGENTS.md fallback rule).
/// </summary>
public static class DataLoader
{
    public const string DataDirectoryName = "Data";

    public const string ClassesFileName = "classes.json";

    private const string ClassesFolderName = "Classes";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads the shipped classes from <c>{AppContext.BaseDirectory}/Data/Classes/classes.json</c>.</summary>
    public static IReadOnlyDictionary<string, ClassDefinition> LoadClasses(Action<string>? warningSink = null)
    {
        return LoadClasses(Path.Combine(AppContext.BaseDirectory, DataDirectoryName, ClassesFolderName), warningSink);
    }

    /// <summary>
    /// Loads all valid classes from <c>{classesDirectory}/classes.json</c>, keyed by <see cref="ClassDefinition.Id"/>
    /// using a case-insensitive comparer. Invalid entries are skipped with a warning.
    /// </summary>
    public static IReadOnlyDictionary<string, ClassDefinition> LoadClasses(string classesDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(classesDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, ClassDefinition> classes = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(classesDirectory, ClassesFileName);

        if (!File.Exists(path))
        {
            warn($"Class data file not found: {path}");
            return classes;
        }

        ClassFileDto? file = ReadClassFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return classes;
        }

        if (file?.Classes is null)
        {
            warn(file is null
                ? $"Class data file is empty or null: {path}"
                : $"Class data file has no 'classes' array: {path}");

            return classes;
        }

        for (int i = 0; i < file.Classes.Length; i++)
        {
            ClassDefinitionDto? dto = file.Classes[i];

            if (dto is null)
            {
                warn($"Skipping null class entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreateDefinition(dto, i, path, warn, out ClassDefinition definition))
            {
                continue;
            }

            if (!classes.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate class '{definition.Id}' in {path}; the first definition wins.");
            }
        }

        return classes;
    }

    /// <summary>
    /// Builds a level-1 component with full health and stamina, zero XP and zero Dread from a class definition.
    /// </summary>
    public static StatsComponent CreateStats(ClassDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return new StatsComponent(definition.Id, definition.DefensiveStyle)
        {
            Level = 1,
            CurrentXP = 0,
            NextLevelXP = definition.NextLevelXP,
            Strength = definition.Strength,
            Dexterity = definition.Dexterity,
            Vitality = definition.Vitality,
            Endurance = definition.Endurance,
            CurrentHealth = definition.MaxHealth,
            MaxHealth = definition.MaxHealth,
            CurrentStamina = definition.MaxStamina,
            MaxStamina = definition.MaxStamina,
            StaminaRegenRate = definition.StaminaRegenRate,
            CurrentDread = 0f,
        };
    }

    private static ClassFileDto? ReadClassFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<ClassFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Class data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Class data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Class data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static bool TryCreateDefinition(
        ClassDefinitionDto dto,
        int index,
        string path,
        Action<string> warn,
        out ClassDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping class entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        if (!Enum.TryParse(dto.DefensiveStyle, ignoreCase: true, out DefensiveStyle defensiveStyle)
            || !Enum.IsDefined(defensiveStyle))
        {
            warn($"Skipping class '{dto.Id}' in {path}: unknown defensive style '{dto.DefensiveStyle}'.");
            return false;
        }

        if (dto.MaxHealth <= 0f || dto.MaxStamina <= 0f || dto.StaminaRegenRate < 0f)
        {
            warn($"Skipping class '{dto.Id}' in {path}: maxHealth and maxStamina must be positive and staminaRegenRate cannot be negative.");
            return false;
        }

        if (dto.NextLevelXP <= 0)
        {
            warn($"Skipping class '{dto.Id}' in {path}: 'nextLevelXP' must be positive.");
            return false;
        }

        string[] weaponAffinities = CopyWeaponAffinities(dto.WeaponAffinities);

        definition = new ClassDefinition
        {
            Id = dto.Id.Trim(),
            DefensiveStyle = defensiveStyle,
            WeaponAffinities = weaponAffinities,
            Strength = dto.Strength,
            Dexterity = dto.Dexterity,
            Vitality = dto.Vitality,
            Endurance = dto.Endurance,
            MaxHealth = dto.MaxHealth,
            MaxStamina = dto.MaxStamina,
            StaminaRegenRate = dto.StaminaRegenRate,
            NextLevelXP = dto.NextLevelXP,
        };

        return true;
    }

    private static string[] CopyWeaponAffinities(string[]? source)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<string>();
        }

        string[] copy = new string[source.Length];

        for (int i = 0; i < source.Length; i++)
        {
            copy[i] = source[i] ?? string.Empty;
        }

        return copy;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[DataLoader] " + message);
    }

    private sealed class ClassFileDto
    {
        public ClassDefinitionDto?[]? Classes { get; set; }
    }

    private sealed class ClassDefinitionDto
    {
        public string? Id { get; set; }

        public string? DefensiveStyle { get; set; }

        public string[]? WeaponAffinities { get; set; }

        public int Strength { get; set; }

        public int Dexterity { get; set; }

        public int Vitality { get; set; }

        public int Endurance { get; set; }

        public float MaxHealth { get; set; }

        public float MaxStamina { get; set; }

        public float StaminaRegenRate { get; set; }

        public int NextLevelXP { get; set; }
    }
}
