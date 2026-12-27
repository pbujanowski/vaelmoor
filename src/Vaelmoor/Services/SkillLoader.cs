using System.Diagnostics;
using System.Text.Json;

namespace Vaelmoor.Services;

/// <summary>Kind of a class skill: passive bonuses apply as soon as it is ranked, an active skill also unlocks an ability.</summary>
public enum SkillKind
{
    /// <summary>Always-on statistical bonus.</summary>
    Passive,

    /// <summary>Unlocks the active ability named by <see cref="SkillDefinition.ActiveAbilityId"/>.</summary>
    Active,
}

/// <summary>Stat raised by one rank of a skill. The first four values are the <see cref="Components.AttributeType"/> attributes.</summary>
public enum SkillStat
{
    Strength,

    Dexterity,

    Vitality,

    Endurance,

    MaxHealth,

    MaxStamina,

    StaminaRegenRate,

    /// <summary>Fractional change of the movement speed, for example <c>0.02</c> for two percent per rank.</summary>
    MoveSpeedPercent,
}

/// <summary>One stat change granted by a single rank of a skill.</summary>
public sealed class SkillModifierDefinition
{
    public SkillStat Stat { get; init; }

    /// <summary>Change applied once per rank; never <see cref="float.NaN"/> or infinite.</summary>
    public float ValuePerRank { get; init; }
}

/// <summary>
/// Immutable definition of one class skill, loaded from <c>Data/Classes/skills.json</c>. Values are pure data;
/// <see cref="Systems.ProgressionSystem"/> applies <see cref="Modifiers"/> when the skill is ranked up.
/// </summary>
public sealed class SkillDefinition
{
    public string Id { get; init; } = string.Empty;

    /// <summary>Localization key of the display name, for example <c>skill.swordMastery.name</c>.</summary>
    public string NameKey { get; init; } = string.Empty;

    /// <summary>Localization key of the description text.</summary>
    public string DescriptionKey { get; init; } = string.Empty;

    /// <summary>Class allowed to learn the skill; empty means every class may learn it.</summary>
    public string ClassId { get; init; } = string.Empty;

    public SkillKind Kind { get; init; }

    /// <summary>Highest rank the skill can reach.</summary>
    public int MaxRank { get; init; }

    /// <summary>Progression tier; the skill can only be unlocked once the character reached this level (T22.3).</summary>
    public int Tier { get; init; } = 1;

    /// <summary>Shared id of an either/or capstone pair (T22.3); empty for normally unlocked skills.</summary>
    public string ExclusiveGroup { get; init; } = string.Empty;

    /// <summary>Localization key of the compact choice label shown in the capstone prompt; defaults to <see cref="NameKey"/>.</summary>
    public string ChoiceKey { get; init; } = string.Empty;

    /// <summary>Ability unlocked by an active skill, for example <c>PiercingBolt</c>; empty for passive skills.</summary>
    public string ActiveAbilityId { get; init; } = string.Empty;

    /// <summary>Bonus applied once for every rank the entity unlocks.</summary>
    public IReadOnlyList<SkillModifierDefinition> Modifiers { get; init; } = Array.Empty<SkillModifierDefinition>();

    /// <summary>True for a skill that unlocks an active ability.</summary>
    public bool IsActive => Kind == SkillKind.Active;
}

/// <summary>
/// One either/or capstone group of a class (T22.3): exactly two tier-matched options that share an
/// <c>exclusiveGroup</c> in <c>skills.json</c>. Choosing one option locks the other for the run.
/// </summary>
public sealed class SkillExclusiveGroup
{
    public string GroupId { get; init; } = string.Empty;

    /// <summary>Class allowed to choose this capstone.</summary>
    public string ClassId { get; init; } = string.Empty;

    /// <summary>Character level at which the pair is offered.</summary>
    public int Tier { get; init; }

    /// <summary>The two mutually exclusive options, ordered by id.</summary>
    public IReadOnlyList<SkillDefinition> Options { get; init; } = Array.Empty<SkillDefinition>();
}

/// <summary>
/// Data-driven level-up rules shared by every class. The shipped values live in <c>Data/Classes/skills.json</c>;
/// <see cref="Default"/> is only the fallback used when the file or one of its fields is missing.
/// </summary>
public sealed class LevelingDefinition
{
    /// <summary>Fallback rules used when <c>skills.json</c> cannot supply a valid leveling block.</summary>
    public static LevelingDefinition Default { get; } = new()
    {
        AttributePointsPerLevel = 2,
        SkillPointsPerLevel = 1,
        HealthPerLevel = 8f,
        StaminaPerLevel = 5f,
        HealthPerAttributePoint = 6f,
        StaminaPerAttributePoint = 4f,
        StaminaRegenPerEndurancePoint = 0.5f,
        NextLevelXpMultiplier = 1.5f,
        MaxLevel = 30,
        HealOnLevelUp = true,
    };

    public int AttributePointsPerLevel { get; init; }

    public int SkillPointsPerLevel { get; init; }

    /// <summary>Maximum health added on every level-up.</summary>
    public float HealthPerLevel { get; init; }

    /// <summary>Maximum stamina added on every level-up.</summary>
    public float StaminaPerLevel { get; init; }

    /// <summary>Maximum health added by one point spent on Vitality.</summary>
    public float HealthPerAttributePoint { get; init; }

    /// <summary>Maximum stamina added by one point spent on Endurance.</summary>
    public float StaminaPerAttributePoint { get; init; }

    /// <summary>Stamina regeneration added by one point spent on Endurance.</summary>
    public float StaminaRegenPerEndurancePoint { get; init; }

    /// <summary>Each level needs this many times the experience of the previous one; always at least <c>1.0</c>.</summary>
    public float NextLevelXpMultiplier { get; init; }

    /// <summary>Highest reachable level; no further points are granted after it.</summary>
    public int MaxLevel { get; init; }

    /// <summary>Restores health and stamina to their maximum on every level-up.</summary>
    public bool HealOnLevelUp { get; init; }
}

/// <summary>
/// Skills plus the level-up rules loaded from one <c>skills.json</c> file. Passing the catalog to
/// <see cref="Systems.ProgressionSystem"/> keeps the system independent from file access.
/// </summary>
public sealed class SkillCatalog
{
    /// <summary>Empty catalog with the fallback leveling rules, used when the data file is missing.</summary>
    public static SkillCatalog Empty { get; } = new(
        new Dictionary<string, SkillDefinition>(StringComparer.OrdinalIgnoreCase),
        LevelingDefinition.Default);

    public SkillCatalog(IReadOnlyDictionary<string, SkillDefinition> skills, LevelingDefinition leveling)
    {
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(leveling);

        Skills = skills;
        Leveling = leveling;
        ExclusiveGroups = BuildExclusiveGroups(skills);
    }

    /// <summary>Skills keyed by id with a case-insensitive comparer.</summary>
    public IReadOnlyDictionary<string, SkillDefinition> Skills { get; }

    public LevelingDefinition Leveling { get; }

    /// <summary>Either/or capstone groups built from skills that share an <c>exclusiveGroup</c>, ordered by group id (T22.3).</summary>
    public IReadOnlyList<SkillExclusiveGroup> ExclusiveGroups { get; }

    private static List<SkillExclusiveGroup> BuildExclusiveGroups(IReadOnlyDictionary<string, SkillDefinition> skills)
    {
        Dictionary<string, List<SkillDefinition>> buckets = new(StringComparer.OrdinalIgnoreCase);

        foreach (KeyValuePair<string, SkillDefinition> pair in skills)
        {
            SkillDefinition skill = pair.Value;

            if (skill is null || string.IsNullOrWhiteSpace(skill.ExclusiveGroup))
            {
                continue;
            }

            if (!buckets.TryGetValue(skill.ExclusiveGroup, out List<SkillDefinition>? bucket))
            {
                bucket = new List<SkillDefinition>(2);
                buckets[skill.ExclusiveGroup] = bucket;
            }

            bucket.Add(skill);
        }

        List<SkillExclusiveGroup> groups = new(buckets.Count);

        foreach (KeyValuePair<string, List<SkillDefinition>> pair in buckets)
        {
            List<SkillDefinition> options = pair.Value;

            if (!IsValidExclusiveGroup(options))
            {
                continue;
            }

            options.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Id, right.Id));
            groups.Add(new SkillExclusiveGroup
            {
                GroupId = pair.Key,
                ClassId = options[0].ClassId,
                Tier = options[0].Tier,
                Options = options,
            });
        }

        groups.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.GroupId, right.GroupId));
        return groups;
    }

    private static bool IsValidExclusiveGroup(List<SkillDefinition> options)
    {
        if (options.Count != 2)
        {
            return false;
        }

        SkillDefinition first = options[0];
        SkillDefinition second = options[1];

        return string.Equals(first.ClassId, second.ClassId, StringComparison.OrdinalIgnoreCase)
            && first.Tier == second.Tier;
    }
}

/// <summary>
/// Loads the data-driven class skill tree and level-up rules from <c>Data/Classes/skills.json</c>. A missing file,
/// invalid JSON or malformed entry is reported through the warning sink and skipped; loading never throws because
/// of user data (AGENTS.md fallback rule).
/// </summary>
public static class SkillLoader
{
    public const string SkillsFileName = "skills.json";

    private const string ClassesFolderName = "Classes";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads the shipped skills from <c>{AppContext.BaseDirectory}/Data/Classes/skills.json</c>.</summary>
    public static SkillCatalog LoadSkills(Action<string>? warningSink = null)
    {
        return LoadSkills(Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, ClassesFolderName), warningSink);
    }

    /// <summary>
    /// Loads every valid skill from <c>{classesDirectory}/skills.json</c>, keyed by <see cref="SkillDefinition.Id"/>
    /// using a case-insensitive comparer. Invalid entries are skipped with a warning.
    /// </summary>
    public static SkillCatalog LoadSkills(string classesDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(classesDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, SkillDefinition> skills = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(classesDirectory, SkillsFileName);

        if (!File.Exists(path))
        {
            warn($"Skill data file not found: {path}");
            return new SkillCatalog(skills, LevelingDefinition.Default);
        }

        SkillsFileDto? file = ReadSkillsFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return new SkillCatalog(skills, LevelingDefinition.Default);
        }

        LevelingDefinition leveling = CreateLeveling(file?.Leveling, path, warn);

        if (file?.Skills is null)
        {
            warn(file is null
                ? $"Skill data file is empty or null: {path}"
                : $"Skill data file has no 'skills' array: {path}");

            return new SkillCatalog(skills, leveling);
        }

        for (int i = 0; i < file.Skills.Length; i++)
        {
            SkillDefinitionDto? dto = file.Skills[i];

            if (dto is null)
            {
                warn($"Skipping null skill entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreateDefinition(dto, i, path, warn, out SkillDefinition definition))
            {
                continue;
            }

            if (!skills.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate skill '{definition.Id}' in {path}; the first definition wins.");
            }
        }

        WarnInvalidExclusiveGroups(skills, path, warn);
        return new SkillCatalog(skills, leveling);
    }

    private static SkillsFileDto? ReadSkillsFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<SkillsFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Skill data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Skill data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Skill data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static LevelingDefinition CreateLeveling(LevelingDefinitionDto? dto, string path, Action<string> warn)
    {
        LevelingDefinition defaults = LevelingDefinition.Default;

        if (dto is null)
        {
            return defaults;
        }

        return new LevelingDefinition
        {
            AttributePointsPerLevel = ReadNonNegative(dto.AttributePointsPerLevel, defaults.AttributePointsPerLevel, "attributePointsPerLevel", path, warn),
            SkillPointsPerLevel = ReadNonNegative(dto.SkillPointsPerLevel, defaults.SkillPointsPerLevel, "skillPointsPerLevel", path, warn),
            HealthPerLevel = ReadNonNegative(dto.HealthPerLevel, defaults.HealthPerLevel, "healthPerLevel", path, warn),
            StaminaPerLevel = ReadNonNegative(dto.StaminaPerLevel, defaults.StaminaPerLevel, "staminaPerLevel", path, warn),
            HealthPerAttributePoint = ReadNonNegative(dto.HealthPerAttributePoint, defaults.HealthPerAttributePoint, "healthPerAttributePoint", path, warn),
            StaminaPerAttributePoint = ReadNonNegative(dto.StaminaPerAttributePoint, defaults.StaminaPerAttributePoint, "staminaPerAttributePoint", path, warn),
            StaminaRegenPerEndurancePoint = ReadNonNegative(dto.StaminaRegenPerEndurancePoint, defaults.StaminaRegenPerEndurancePoint, "staminaRegenPerEndurancePoint", path, warn),
            NextLevelXpMultiplier = ReadXpMultiplier(dto.NextLevelXpMultiplier, path, warn),
            MaxLevel = ReadMaxLevel(dto.MaxLevel, path, warn),
            HealOnLevelUp = dto.HealOnLevelUp ?? defaults.HealOnLevelUp,
        };
    }

    private static int ReadNonNegative(int? value, int fallback, string field, string path, Action<string> warn)
    {
        if (value is null)
        {
            return fallback;
        }

        if (value.Value < 0)
        {
            warn($"Leveling field '{field}' in {path} cannot be negative; using {fallback}.");
            return fallback;
        }

        return value.Value;
    }

    private static float ReadNonNegative(float? value, float fallback, string field, string path, Action<string> warn)
    {
        if (value is null)
        {
            return fallback;
        }

        if (!float.IsFinite(value.Value) || value.Value < 0f)
        {
            warn($"Leveling field '{field}' in {path} cannot be negative or infinite; using {fallback}.");
            return fallback;
        }

        return value.Value;
    }

    private static float ReadXpMultiplier(float? value, string path, Action<string> warn)
    {
        float fallback = LevelingDefinition.Default.NextLevelXpMultiplier;

        if (value is null)
        {
            return fallback;
        }

        if (!float.IsFinite(value.Value) || value.Value < 1f)
        {
            warn($"Leveling field 'nextLevelXpMultiplier' in {path} must be at least 1.0; using {fallback}.");
            return fallback;
        }

        return value.Value;
    }

    private static int ReadMaxLevel(int? value, string path, Action<string> warn)
    {
        int fallback = LevelingDefinition.Default.MaxLevel;

        if (value is null)
        {
            return fallback;
        }

        if (value.Value < 1)
        {
            warn($"Leveling field 'maxLevel' in {path} must be positive; using {fallback}.");
            return fallback;
        }

        return value.Value;
    }

    private static bool TryCreateDefinition(
        SkillDefinitionDto dto,
        int index,
        string path,
        Action<string> warn,
        out SkillDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping skill entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        string id = dto.Id.Trim();

        if (string.IsNullOrWhiteSpace(dto.NameKey))
        {
            warn($"Skipping skill '{id}' in {path}: missing 'nameKey'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.DescriptionKey))
        {
            warn($"Skipping skill '{id}' in {path}: missing 'descriptionKey'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.ClassId))
        {
            warn($"Skipping skill '{id}' in {path}: missing 'classId'.");
            return false;
        }

        if (!Enum.TryParse(dto.Kind, ignoreCase: true, out SkillKind kind) || !Enum.IsDefined(kind))
        {
            warn($"Skipping skill '{id}' in {path}: unknown kind '{dto.Kind}'.");
            return false;
        }

        if (dto.MaxRank < 1)
        {
            warn($"Skipping skill '{id}' in {path}: 'maxRank' must be positive.");
            return false;
        }

        int tier = dto.Tier ?? 1;

        if (tier < 1)
        {
            warn($"Skipping skill '{id}' in {path}: 'tier' must be positive.");
            return false;
        }

        if (kind == SkillKind.Active && string.IsNullOrWhiteSpace(dto.ActiveAbilityId))
        {
            warn($"Skipping skill '{id}' in {path}: an active skill needs an 'activeAbilityId'.");
            return false;
        }

        if (!TryCreateModifiers(dto.Modifiers, id, path, warn, out SkillModifierDefinition[] modifiers))
        {
            return false;
        }

        string nameKey = dto.NameKey.Trim();

        definition = new SkillDefinition
        {
            Id = id,
            NameKey = nameKey,
            DescriptionKey = dto.DescriptionKey.Trim(),
            ClassId = dto.ClassId.Trim(),
            Kind = kind,
            MaxRank = dto.MaxRank,
            Tier = tier,
            ExclusiveGroup = dto.ExclusiveGroup?.Trim() ?? string.Empty,
            ChoiceKey = string.IsNullOrWhiteSpace(dto.ChoiceKey) ? nameKey : dto.ChoiceKey.Trim(),
            ActiveAbilityId = dto.ActiveAbilityId?.Trim() ?? string.Empty,
            Modifiers = modifiers,
        };

        return true;
    }

    private static void WarnInvalidExclusiveGroups(
        IReadOnlyDictionary<string, SkillDefinition> skills,
        string path,
        Action<string> warn)
    {
        Dictionary<string, List<SkillDefinition>> buckets = new(StringComparer.OrdinalIgnoreCase);

        foreach (KeyValuePair<string, SkillDefinition> pair in skills)
        {
            SkillDefinition skill = pair.Value;

            if (string.IsNullOrWhiteSpace(skill.ExclusiveGroup))
            {
                continue;
            }

            if (!buckets.TryGetValue(skill.ExclusiveGroup, out List<SkillDefinition>? bucket))
            {
                bucket = new List<SkillDefinition>(2);
                buckets[skill.ExclusiveGroup] = bucket;
            }

            bucket.Add(skill);
        }

        foreach (KeyValuePair<string, List<SkillDefinition>> pair in buckets)
        {
            List<SkillDefinition> options = pair.Value;
            bool valid = options.Count == 2
                && string.Equals(options[0].ClassId, options[1].ClassId, StringComparison.OrdinalIgnoreCase)
                && options[0].Tier == options[1].Tier;

            if (!valid)
            {
                warn($"Exclusive skill group '{pair.Key}' in {path} must have exactly two options of one class and tier; it is ignored.");
            }
        }
    }

    private static bool TryCreateModifiers(
        SkillModifierDefinitionDto?[]? dtos,
        string skillId,
        string path,
        Action<string> warn,
        out SkillModifierDefinition[] modifiers)
    {
        if (dtos is null || dtos.Length == 0)
        {
            modifiers = Array.Empty<SkillModifierDefinition>();
            return true;
        }

        modifiers = new SkillModifierDefinition[dtos.Length];

        for (int i = 0; i < dtos.Length; i++)
        {
            SkillModifierDefinitionDto? dto = dtos[i];

            if (dto is null)
            {
                warn($"Skipping skill '{skillId}' in {path}: modifier at index {i} is null.");
                modifiers = Array.Empty<SkillModifierDefinition>();
                return false;
            }

            if (!Enum.TryParse(dto.Stat, ignoreCase: true, out SkillStat stat) || !Enum.IsDefined(stat))
            {
                warn($"Skipping skill '{skillId}' in {path}: unknown modifier stat '{dto.Stat}'.");
                modifiers = Array.Empty<SkillModifierDefinition>();
                return false;
            }

            if (!float.IsFinite(dto.ValuePerRank))
            {
                warn($"Skipping skill '{skillId}' in {path}: modifier value at index {i} is not a finite number.");
                modifiers = Array.Empty<SkillModifierDefinition>();
                return false;
            }

            if (stat == SkillStat.MoveSpeedPercent && dto.ValuePerRank <= -1f)
            {
                warn($"Skipping skill '{skillId}' in {path}: a move speed modifier cannot reduce speed by 100% or more.");
                modifiers = Array.Empty<SkillModifierDefinition>();
                return false;
            }

            modifiers[i] = new SkillModifierDefinition
            {
                Stat = stat,
                ValuePerRank = dto.ValuePerRank,
            };
        }

        return true;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[SkillLoader] " + message);
    }

    private sealed class SkillsFileDto
    {
        public LevelingDefinitionDto? Leveling { get; set; }

        public SkillDefinitionDto?[]? Skills { get; set; }
    }

    private sealed class LevelingDefinitionDto
    {
        public int? AttributePointsPerLevel { get; set; }

        public int? SkillPointsPerLevel { get; set; }

        public float? HealthPerLevel { get; set; }

        public float? StaminaPerLevel { get; set; }

        public float? HealthPerAttributePoint { get; set; }

        public float? StaminaPerAttributePoint { get; set; }

        public float? StaminaRegenPerEndurancePoint { get; set; }

        public float? NextLevelXpMultiplier { get; set; }

        public int? MaxLevel { get; set; }

        public bool? HealOnLevelUp { get; set; }
    }

    private sealed class SkillDefinitionDto
    {
        public string? Id { get; set; }

        public string? NameKey { get; set; }

        public string? DescriptionKey { get; set; }

        public string? ClassId { get; set; }

        public string? Kind { get; set; }

        public int MaxRank { get; set; }

        public int? Tier { get; set; }

        public string? ExclusiveGroup { get; set; }

        public string? ChoiceKey { get; set; }

        public string? ActiveAbilityId { get; set; }

        public SkillModifierDefinitionDto?[]? Modifiers { get; set; }
    }

    private sealed class SkillModifierDefinitionDto
    {
        public string? Stat { get; set; }

        public float ValuePerRank { get; set; }
    }
}
