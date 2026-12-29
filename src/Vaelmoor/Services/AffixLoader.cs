using System.Diagnostics;
using System.Text.Json;

using Microsoft.Xna.Framework;

using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>Immutable definition of one elite affix, loaded from <c>Data/Enemies/affixes.json</c> (T26.1).</summary>
public sealed class EliteAffixDefinition
{
    public string Id { get; init; } = string.Empty;

    public string NameKey { get; init; } = string.Empty;

    public string DescKey { get; init; } = string.Empty;

    public string FlavorKey { get; init; } = string.Empty;

    /// <summary>Relative selection weight of the affix in the <c>0..1</c> range.</summary>
    public float Chance { get; init; }

    /// <summary>Tag list; only <c>Elite</c> is valid, so an affix can never reach a non-elite or a boss.</summary>
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    /// <summary>Roles this affix may attach to; <see cref="EnemyRole.Boss"/> is never valid here.</summary>
    public IReadOnlyList<EnemyRole> Roles { get; init; } = Array.Empty<EnemyRole>();

    public float HealthMultiplier { get; init; } = 1f;

    public float DamageMultiplier { get; init; } = 1f;

    public float WindupMultiplier { get; init; } = 1f;

    public float RecoveryMultiplier { get; init; } = 1f;

    public float MoveSpeedMultiplier { get; init; } = 1f;

    public int BonusComboHits { get; init; }

    public float LeechPercent { get; init; }

    public float LeechCap { get; init; }

    public Color Tint { get; init; } = new(255, 214, 120);
}

/// <summary>Loads and clamps the elite affixes of <c>Data/Enemies/affixes.json</c> (T26.1).</summary>
public static class AffixLoader
{
    public const string AffixesFileName = "affixes.json";

    public const string EliteTag = "Elite";

    public const float MinHealthMultiplier = 0.7f;
    public const float MaxHealthMultiplier = 1.6f;
    public const float MinDamageMultiplier = 0.8f;
    public const float MaxDamageMultiplier = 1.3f;
    public const float MinWindupMultiplier = 0.6f;
    public const float MaxWindupMultiplier = 1.5f;
    public const float MinRecoveryMultiplier = 0.5f;
    public const float MaxRecoveryMultiplier = 2f;
    public const float MinMoveSpeedMultiplier = 0.7f;
    public const float MaxMoveSpeedMultiplier = 1.3f;
    public const int MaxBonusComboHits = 2;
    public const float MaxLeechPercent = 1f;
    public const float MaxLeechCap = 0.5f;

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Lazy<IReadOnlyDictionary<string, EliteAffixDefinition>> _shipped =
        new(() => LoadAffixes(), isThreadSafe: true);

    /// <summary>The shipped affix catalogue, loaded once.</summary>
    public static IReadOnlyDictionary<string, EliteAffixDefinition> Shipped => _shipped.Value;

    /// <summary>Loads the shipped affixes from <c>{AppContext.BaseDirectory}/Data/Enemies/affixes.json</c>.</summary>
    public static IReadOnlyDictionary<string, EliteAffixDefinition> LoadAffixes(Action<string>? warningSink = null)
    {
        return LoadAffixes(
            Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Enemies"),
            warningSink);
    }

    /// <summary>
    /// Loads all valid affixes from <paramref name="enemiesDirectory"/>. Broken entries are skipped with a
    /// warning; a missing or malformed file returns an empty catalogue so the game stays playable.
    /// </summary>
    public static IReadOnlyDictionary<string, EliteAffixDefinition> LoadAffixes(
        string enemiesDirectory,
        Action<string>? warningSink = null)
    {
        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, EliteAffixDefinition> affixes = new(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(enemiesDirectory))
        {
            warn("Affix data directory is blank; elite affixes are disabled.");
            return affixes;
        }

        string path = Path.Combine(enemiesDirectory, AffixesFileName);

        if (!File.Exists(path))
        {
            warn($"Affix data file is missing ({path}); elite affixes are disabled.");
            return affixes;
        }

        AffixFileDto? file;

        try
        {
            file = JsonSerializer.Deserialize<AffixFileDto>(File.ReadAllText(path), _jsonOptions);
        }
        catch (JsonException ex)
        {
            warn($"Affix data file has invalid JSON ({path}): {ex.Message}");
            return affixes;
        }

        if (file?.Affixes is null)
        {
            warn($"Affix data file has no 'affixes' array ({path}).");
            return affixes;
        }

        for (int i = 0; i < file.Affixes.Length; i++)
        {
            EliteAffixDto? dto = file.Affixes[i];

            if (dto is null || !TryCreate(dto, i, path, warn, out EliteAffixDefinition definition))
            {
                continue;
            }

            if (!affixes.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate affix '{definition.Id}' in {path}; the first definition wins.");
            }
        }

        return affixes;
    }

    /// <summary>
    /// Heals an attacker for <paramref name="damage"/> times <see cref="EliteAffixComponent.LeechPercent"/>,
    /// capped per hit at <see cref="EliteAffixComponent.LeechCap"/> of max health. Pure math, no allocation.
    /// </summary>
    public static float ComputeLeechHeal(float damage, float maxHealth, in EliteAffixComponent affix)
    {
        if (!(damage > 0f) || !(maxHealth > 0f) || !(affix.LeechPercent > 0f) || !(affix.LeechCap > 0f))
        {
            return 0f;
        }

        float heal = damage * affix.LeechPercent;
        float capPerHit = maxHealth * affix.LeechCap;
        return MathF.Min(heal, capPerHit);
    }

    private static bool TryCreate(
        EliteAffixDto dto,
        int index,
        string path,
        Action<string> warn,
        out EliteAffixDefinition definition)
    {
        definition = null!;
        string id = (dto.Id ?? string.Empty).Trim();

        if (id.Length == 0)
        {
            warn($"Skipping affix at index {index} in {path}: id is empty.");
            return false;
        }

        string nameKey = (dto.NameKey ?? string.Empty).Trim();
        string descKey = (dto.DescKey ?? string.Empty).Trim();
        string flavorKey = (dto.FlavorKey ?? string.Empty).Trim();

        if (nameKey.Length == 0 || descKey.Length == 0 || flavorKey.Length == 0)
        {
            warn($"Skipping affix '{id}' in {path}: nameKey, descKey and flavorKey are required.");
            return false;
        }

        if (!(dto.Chance > 0f) || !float.IsFinite(dto.Chance))
        {
            warn($"Skipping affix '{id}' in {path}: chance must be greater than zero.");
            return false;
        }

        string[] tags = dto.Tags ?? Array.Empty<string>();

        if (tags.Length == 0)
        {
            warn($"Skipping affix '{id}' in {path}: at least the 'Elite' tag is required.");
            return false;
        }

        for (int i = 0; i < tags.Length; i++)
        {
            if (!string.Equals(tags[i]?.Trim(), EliteTag, StringComparison.OrdinalIgnoreCase))
            {
                warn($"Skipping affix '{id}' in {path}: unknown tag '{tags[i]}' (only '{EliteTag}' is valid).");
                return false;
            }
        }

        string[] roleNames = dto.Roles ?? Array.Empty<string>();

        if (roleNames.Length == 0)
        {
            warn($"Skipping affix '{id}' in {path}: at least one role tag is required.");
            return false;
        }

        List<EnemyRole> roles = new(roleNames.Length);

        for (int i = 0; i < roleNames.Length; i++)
        {
            string roleName = (roleNames[i] ?? string.Empty).Trim();

            if (!Enum.TryParse(roleName, ignoreCase: true, out EnemyRole role)
                || role == EnemyRole.Boss
                || !Enum.IsDefined(role))
            {
                warn($"Skipping affix '{id}' in {path}: unknown or invalid role tag '{roleName}'.");
                return false;
            }

            if (!roles.Contains(role))
            {
                roles.Add(role);
            }
        }

        definition = new EliteAffixDefinition
        {
            Id = id,
            NameKey = nameKey,
            DescKey = descKey,
            FlavorKey = flavorKey,
            Chance = MathF.Min(dto.Chance, 1f),
            Tags = new[] { EliteTag },
            Roles = roles,
            HealthMultiplier = ClampMultiplier(dto.HealthMultiplier, MinHealthMultiplier, MaxHealthMultiplier),
            DamageMultiplier = ClampMultiplier(dto.DamageMultiplier, MinDamageMultiplier, MaxDamageMultiplier),
            WindupMultiplier = ClampMultiplier(dto.WindupMultiplier, MinWindupMultiplier, MaxWindupMultiplier),
            RecoveryMultiplier = ClampMultiplier(dto.RecoveryMultiplier, MinRecoveryMultiplier, MaxRecoveryMultiplier),
            MoveSpeedMultiplier = ClampMultiplier(dto.MoveSpeedMultiplier, MinMoveSpeedMultiplier, MaxMoveSpeedMultiplier),
            BonusComboHits = Math.Clamp(dto.BonusComboHits, 0, MaxBonusComboHits),
            LeechPercent = Math.Clamp(NonNegative(dto.LeechPercent), 0f, MaxLeechPercent),
            LeechCap = Math.Clamp(NonNegative(dto.LeechCap), 0f, MaxLeechCap),
            Tint = ParseTint(dto.Tint),
        };

        return true;
    }

    private static float ClampMultiplier(float value, float min, float max)
    {
        return float.IsFinite(value) && value > 0f ? Math.Clamp(value, min, max) : 1f;
    }

    private static float NonNegative(float value)
    {
        return float.IsFinite(value) && value > 0f ? value : 0f;
    }

    private static Color ParseTint(int[]? rgb)
    {
        if (rgb is null || rgb.Length < 3)
        {
            return new Color(255, 214, 120);
        }

        return new Color(
            Math.Clamp(rgb[0], 0, 255),
            Math.Clamp(rgb[1], 0, 255),
            Math.Clamp(rgb[2], 0, 255));
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[AffixLoader] " + message);
    }

    private sealed class AffixFileDto
    {
        public EliteAffixDto?[]? Affixes { get; set; }
    }

    private sealed class EliteAffixDto
    {
        public string? Id { get; set; }

        public string? NameKey { get; set; }

        public string? DescKey { get; set; }

        public string? FlavorKey { get; set; }

        public float Chance { get; set; }

        public string[]? Tags { get; set; }

        public string[]? Roles { get; set; }

        public float HealthMultiplier { get; set; } = 1f;

        public float DamageMultiplier { get; set; } = 1f;

        public float WindupMultiplier { get; set; } = 1f;

        public float RecoveryMultiplier { get; set; } = 1f;

        public float MoveSpeedMultiplier { get; set; } = 1f;

        public int BonusComboHits { get; set; }

        public float LeechPercent { get; set; }

        public float LeechCap { get; set; }

        public int[]? Tint { get; set; }
    }
}
