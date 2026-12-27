using System.Diagnostics;
using System.Text.Json;

namespace Vaelmoor.Services;

public static class BestiaryLoader
{
    public const string BestiaryFileName = "bestiary.json";
    public const string DefaultEpilogueTitleKey = "bestiary.epilogue.title";
    public const string DefaultEpilogueTextKey = "bestiary.epilogue.body";

    private const string BestiaryFolderName = "Bestiary";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static IReadOnlyDictionary<string, BestiaryDefinition> LoadBestiary(Action<string>? warningSink = null)
    {
        return LoadBestiary(Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, BestiaryFolderName), warningSink);
    }

    public static IReadOnlyDictionary<string, BestiaryDefinition> LoadBestiary(string bestiaryDirectory, Action<string>? warningSink = null)
    {
        return LoadCatalog(bestiaryDirectory, warningSink).Entries;
    }

    /// <summary>Loads entries, per-zone completion boons and epilogue keys from the shipped directory.</summary>
    public static BestiaryCatalog LoadCatalog(Action<string>? warningSink = null)
    {
        return LoadCatalog(Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, BestiaryFolderName), warningSink);
    }

    /// <summary>Loads entries, per-zone completion boons and epilogue keys from <paramref name="bestiaryDirectory"/>.</summary>
    public static BestiaryCatalog LoadCatalog(string bestiaryDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bestiaryDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, BestiaryDefinition> entries = new(StringComparer.OrdinalIgnoreCase);
        List<BestiaryZoneRewardDefinition> rewards = new();
        string path = Path.Combine(bestiaryDirectory, BestiaryFileName);

        if (!File.Exists(path))
        {
            warn($"Bestiary data file not found: {path}");
            return EmptyCatalog(entries, rewards);
        }

        BestiaryFileDto? file = ReadFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return EmptyCatalog(entries, rewards);
        }

        BestiaryDefinitionDto[]? items = file?.Bestiary ?? file?.Entries;

        if (items is null)
        {
            warn(file is null
                ? $"Bestiary data file is empty or null: {path}"
                : $"Bestiary data file has no 'bestiary'/'entries' array: {path}");

            return EmptyCatalog(entries, rewards);
        }

        for (int i = 0; i < items.Length; i++)
        {
            BestiaryDefinitionDto? dto = items[i];

            if (dto is null)
            {
                warn($"Skipping null bestiary entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreate(dto, i, path, warn, out BestiaryDefinition definition))
            {
                continue;
            }

            if (!entries.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate bestiary '{definition.Id}' in {path}; the first wins.");
            }
        }

        HashSet<string> seenZones = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seenBoons = new(StringComparer.OrdinalIgnoreCase);
        BestiaryZoneRewardDto[]? rewardDtos = file?.ZoneRewards;

        if (rewardDtos is not null)
        {
            for (int i = 0; i < rewardDtos.Length; i++)
            {
                BestiaryZoneRewardDto? dto = rewardDtos[i];

                if (dto is null)
                {
                    warn($"Skipping null bestiary zone reward at index {i} in {path}.");
                    continue;
                }

                if (!TryCreateReward(dto, i, path, entries, warn, out BestiaryZoneRewardDefinition reward))
                {
                    continue;
                }

                if (!seenZones.Add(reward.ZoneId))
                {
                    warn($"Skipping duplicate bestiary zone reward for zone '{reward.ZoneId}' in {path}; the first wins.");
                    continue;
                }

                if (!seenBoons.Add(reward.BoonId))
                {
                    warn($"Skipping duplicate bestiary boon '{reward.BoonId}' in {path}; the first wins.");
                    continue;
                }

                rewards.Add(reward);
            }
        }

        string titleKey = string.IsNullOrWhiteSpace(file?.EpilogueTitleKey)
            ? DefaultEpilogueTitleKey
            : file!.EpilogueTitleKey!.Trim();
        string textKey = string.IsNullOrWhiteSpace(file?.EpilogueTextKey)
            ? DefaultEpilogueTextKey
            : file!.EpilogueTextKey!.Trim();

        return new BestiaryCatalog
        {
            Entries = entries,
            ZoneRewards = rewards.ToArray(),
            EpilogueTitleKey = titleKey,
            EpilogueTextKey = textKey,
        };
    }

    private static BestiaryCatalog EmptyCatalog(
        Dictionary<string, BestiaryDefinition> entries,
        List<BestiaryZoneRewardDefinition> rewards)
    {
        return new BestiaryCatalog
        {
            Entries = entries,
            ZoneRewards = rewards.ToArray(),
        };
    }

    private static BestiaryFileDto? ReadFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<BestiaryFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Bestiary data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Bestiary data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Bestiary data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static bool TryCreate(BestiaryDefinitionDto dto, int index, string path, Action<string> warn, out BestiaryDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping bestiary entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.LoreTextKey))
        {
            warn($"Skipping bestiary entry '{dto.Id}' in {path}: missing 'loreTextKey'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.LightReactionKey))
        {
            warn($"Skipping bestiary entry '{dto.Id}' in {path}: missing 'lightReactionKey'.");
            return false;
        }

        definition = new BestiaryDefinition
        {
            Id = dto.Id.Trim(),
            LoreTextKey = dto.LoreTextKey.Trim(),
            LightReactionKey = dto.LightReactionKey.Trim(),
        };

        return true;
    }

    private static bool TryCreateReward(
        BestiaryZoneRewardDto dto,
        int index,
        string path,
        Dictionary<string, BestiaryDefinition> entries,
        Action<string> warn,
        out BestiaryZoneRewardDefinition reward)
    {
        reward = null!;

        if (string.IsNullOrWhiteSpace(dto.ZoneId))
        {
            warn($"Skipping bestiary zone reward at index {index} in {path}: missing 'zoneId'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.BoonId))
        {
            warn($"Skipping bestiary zone reward '{dto.ZoneId}' in {path}: missing 'boonId'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.NameKey) || string.IsNullOrWhiteSpace(dto.DescriptionKey))
        {
            warn($"Skipping bestiary zone reward '{dto.ZoneId}' in {path}: missing 'nameKey' or 'descriptionKey'.");
            return false;
        }

        if (dto.ArchetypeIds is null || dto.ArchetypeIds.Count == 0)
        {
            warn($"Skipping bestiary zone reward '{dto.ZoneId}' in {path}: missing 'archetypeIds'.");
            return false;
        }

        List<string> archetypeIds = new(dto.ArchetypeIds.Count);

        for (int i = 0; i < dto.ArchetypeIds.Count; i++)
        {
            string archetypeId = dto.ArchetypeIds[i]?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(archetypeId))
            {
                warn($"Skipping blank archetype id on bestiary zone reward '{dto.ZoneId}' in {path}.");
                continue;
            }

            if (!entries.ContainsKey(archetypeId))
            {
                warn($"Bestiary zone reward '{dto.ZoneId}' in {path} references unknown archetype '{archetypeId}'.");
                continue;
            }

            bool known = false;

            for (int j = 0; j < archetypeIds.Count; j++)
            {
                if (string.Equals(archetypeIds[j], archetypeId, StringComparison.OrdinalIgnoreCase))
                {
                    known = true;
                    break;
                }
            }

            if (!known)
            {
                archetypeIds.Add(archetypeId);
            }
        }

        if (archetypeIds.Count == 0)
        {
            warn($"Skipping bestiary zone reward '{dto.ZoneId}' in {path}: no valid archetype ids.");
            return false;
        }

        reward = new BestiaryZoneRewardDefinition
        {
            ZoneId = dto.ZoneId.Trim(),
            BoonId = dto.BoonId.Trim(),
            NameKey = dto.NameKey.Trim(),
            DescriptionKey = dto.DescriptionKey.Trim(),
            ArchetypeIds = archetypeIds.ToArray(),
            DryLanternDreadMultiplier = ClampMultiplier(dto.DryLanternDreadMultiplier),
            DreadRiseMultiplier = ClampMultiplier(dto.DreadRiseMultiplier),
            LanternFuelEfficiencyMultiplier = ClampMultiplier(dto.LanternFuelEfficiencyMultiplier),
            LanternDreadDecayMultiplier = ClampMultiplier(dto.LanternDreadDecayMultiplier),
            MonsterDamageMultiplier = ClampMultiplier(dto.MonsterDamageMultiplier),
        };

        return true;
    }

    private static float ClampMultiplier(float value)
    {
        if (!float.IsFinite(value) || value <= 0f)
        {
            return 1f;
        }

        return Math.Clamp(value, BestiaryZoneRewardDefinition.MinBoonMultiplier, BestiaryZoneRewardDefinition.MaxBoonMultiplier);
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[BestiaryLoader] " + message);
    }

    private sealed class BestiaryFileDto
    {
        public BestiaryDefinitionDto[]? Bestiary { get; set; }

        public BestiaryDefinitionDto[]? Entries { get; set; }

        public BestiaryZoneRewardDto[]? ZoneRewards { get; set; }

        public string? EpilogueTitleKey { get; set; }

        public string? EpilogueTextKey { get; set; }
    }

    private sealed class BestiaryDefinitionDto
    {
        public string? Id { get; set; }

        public string? LoreTextKey { get; set; }

        public string? LightReactionKey { get; set; }
    }

    private sealed class BestiaryZoneRewardDto
    {
        public string? ZoneId { get; set; }

        public string? BoonId { get; set; }

        public string? NameKey { get; set; }

        public string? DescriptionKey { get; set; }

        public List<string?>? ArchetypeIds { get; set; }

        public float DryLanternDreadMultiplier { get; set; } = 1f;

        public float DreadRiseMultiplier { get; set; } = 1f;

        public float LanternFuelEfficiencyMultiplier { get; set; } = 1f;

        public float LanternDreadDecayMultiplier { get; set; } = 1f;

        public float MonsterDamageMultiplier { get; set; } = 1f;
    }
}
