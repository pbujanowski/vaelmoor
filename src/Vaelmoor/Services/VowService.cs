using System.Diagnostics;
using System.Text.Json;

namespace Vaelmoor.Services;

/// <summary>
/// Immutable definition of one Run Vow, loaded from <c>Data/Progression/vows.json</c> (T22.1). A vow is a
/// risk/reward modifier chosen at run start or auto-enabled by the NG+ ascension tier. Values are pure data.
/// </summary>
public sealed class VowDefinition
{
    public string Id { get; init; } = string.Empty;

    public string NameKey { get; init; } = string.Empty;

    public string DescKey { get; init; } = string.Empty;

    public string FlavorKey { get; init; } = string.Empty;

    /// <summary>Ascension tier in the 1..4 range; an NG+ cycle at or above this tier enables the vow.</summary>
    public int AscensionTier { get; init; } = 1;

    /// <summary>True when the lantern starts with an empty flask.</summary>
    public bool LanternStartsDry { get; init; }

    /// <summary>Multiplier on lantern fuel efficiency; below 1.0 makes fuel drain faster.</summary>
    public float LanternFuelEfficiencyMultiplier { get; init; } = 1f;

    /// <summary>Multiplier on gold dropped by enemies.</summary>
    public float PlayerGoldMultiplier { get; init; } = 1f;

    /// <summary>Additive chance in the 0..1 range for non-elite kills to drop a cursed relic.</summary>
    public float RelicDropChanceBonus { get; init; }

    /// <summary>Minimum Dread for the player; zero means no floor.</summary>
    public float MinDreadFloor { get; init; }

    /// <summary>Multiplier on damage dealt by enemies.</summary>
    public float EnemyDamageMultiplier { get; init; } = 1f;

    /// <summary>Multiplier on experience awarded by enemies.</summary>
    public float EnemyXpMultiplier { get; init; } = 1f;

    /// <summary>Gold paid to rest at a campfire; zero means resting is free.</summary>
    public int CampfireRestGoldCost { get; init; }

    /// <summary>Multiplier on gold dropped by bosses.</summary>
    public float BossGoldMultiplier { get; init; } = 1f;
}

/// <summary>
/// Aggregated runtime effects of the active Run Vows (T22.1). A readonly value type so systems and tests can
/// query it every frame without allocating.
/// </summary>
public readonly struct VowEffects
{
    /// <summary>No active vows: all multipliers are 1.0 and every penalty or bonus is zero.</summary>
    public static readonly VowEffects None = new(false, 1f, 1f, 0f, 0f, 1f, 1f, 0, 1f);

    private VowEffects(
        bool lanternStartsDry,
        float lanternFuelEfficiencyMultiplier,
        float playerGoldMultiplier,
        float relicDropChanceBonus,
        float minDreadFloor,
        float enemyDamageMultiplier,
        float enemyXpMultiplier,
        int campfireRestGoldCost,
        float bossGoldMultiplier)
    {
        LanternStartsDry = lanternStartsDry;
        LanternFuelEfficiencyMultiplier = lanternFuelEfficiencyMultiplier;
        PlayerGoldMultiplier = playerGoldMultiplier;
        RelicDropChanceBonus = relicDropChanceBonus;
        MinDreadFloor = minDreadFloor;
        EnemyDamageMultiplier = enemyDamageMultiplier;
        EnemyXpMultiplier = enemyXpMultiplier;
        CampfireRestGoldCost = campfireRestGoldCost;
        BossGoldMultiplier = bossGoldMultiplier;
    }

    public bool LanternStartsDry { get; }

    public float LanternFuelEfficiencyMultiplier { get; }

    public float PlayerGoldMultiplier { get; }

    public float RelicDropChanceBonus { get; }

    public float MinDreadFloor { get; }

    public float EnemyDamageMultiplier { get; }

    public float EnemyXpMultiplier { get; }

    public int CampfireRestGoldCost { get; }

    public float BossGoldMultiplier { get; }

    /// <summary>Combines one vow onto an accumulated effect block: multipliers multiply, floors take the max.</summary>
    public static VowEffects Combine(VowEffects current, VowDefinition vow)
    {
        ArgumentNullException.ThrowIfNull(vow);

        return new VowEffects(
            current.LanternStartsDry || vow.LanternStartsDry,
            current.LanternFuelEfficiencyMultiplier * SafeMultiplier(vow.LanternFuelEfficiencyMultiplier),
            current.PlayerGoldMultiplier * SafeMultiplier(vow.PlayerGoldMultiplier),
            Math.Clamp(current.RelicDropChanceBonus + SafeNonNegative(vow.RelicDropChanceBonus), 0f, 1f),
            MathF.Max(current.MinDreadFloor, SafeNonNegative(vow.MinDreadFloor)),
            current.EnemyDamageMultiplier * SafeMultiplier(vow.EnemyDamageMultiplier),
            current.EnemyXpMultiplier * SafeMultiplier(vow.EnemyXpMultiplier),
            current.CampfireRestGoldCost + Math.Max(vow.CampfireRestGoldCost, 0),
            current.BossGoldMultiplier * SafeMultiplier(vow.BossGoldMultiplier));
    }

    /// <summary>Returns <paramref name="value"/> when it is a finite positive multiplier, otherwise 1.0.</summary>
    public static float SafeMultiplier(float value)
    {
        return float.IsFinite(value) && value > 0f ? value : 1f;
    }

    private static float SafeNonNegative(float value)
    {
        return float.IsFinite(value) && value > 0f ? value : 0f;
    }
}

/// <summary>
/// Shared lookup of the Run Vow definitions in <c>Data/Progression/vows.json</c> (T22.1), plus the NG+ ascension
/// tier mapping. Systems resolve vows through the data instead of hardcoding ids or balance numbers.
/// </summary>
public static class VowCatalog
{
    public const int MaxAscensionTier = 4;

    private static readonly Lazy<IReadOnlyDictionary<string, VowDefinition>> _default =
        new(() => VowLoader.LoadVows(), isThreadSafe: true);

    /// <summary>Shipped vow definitions, loaded once.</summary>
    public static IReadOnlyDictionary<string, VowDefinition> Default => _default.Value;

    /// <summary>Clamps an ascension tier into the <c>0..MaxAscensionTier</c> range.</summary>
    public static int ClampTier(int tier)
    {
        return Math.Clamp(tier, 0, MaxAscensionTier);
    }

    /// <summary>Resolves the vow definition of <paramref name="vowId"/> in <paramref name="source"/>.</summary>
    public static bool TryGet(
        IReadOnlyDictionary<string, VowDefinition>? source,
        string? vowId,
        out VowDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(vowId))
        {
            return false;
        }

        IReadOnlyDictionary<string, VowDefinition> catalog = source ?? Default;
        return catalog.TryGetValue(vowId.Trim(), out definition!);
    }

    /// <summary>Aggregated effects of the given vow ids; unknown or blank ids are ignored.</summary>
    public static VowEffects Evaluate(
        IReadOnlyDictionary<string, VowDefinition>? source,
        IEnumerable<string>? activeVowIds)
    {
        VowEffects effects = VowEffects.None;

        if (activeVowIds is null)
        {
            return effects;
        }

        IReadOnlyDictionary<string, VowDefinition> catalog = source ?? Default;

        foreach (string id in activeVowIds)
        {
            if (TryGet(catalog, id, out VowDefinition definition))
            {
                effects = VowEffects.Combine(effects, definition);
            }
        }

        return effects;
    }

    /// <summary>Vow ids with <see cref="VowDefinition.AscensionTier"/> at or below <paramref name="ascensionTier"/>, ordered by tier then id.</summary>
    public static IReadOnlyList<string> GetVowIdsForTier(
        IReadOnlyDictionary<string, VowDefinition>? source,
        int ascensionTier)
    {
        IReadOnlyDictionary<string, VowDefinition> catalog = source ?? Default;
        int tier = ClampTier(ascensionTier);
        List<VowDefinition> selected = new();

        foreach (KeyValuePair<string, VowDefinition> pair in catalog)
        {
            if (pair.Value.AscensionTier <= tier)
            {
                selected.Add(pair.Value);
            }
        }

        selected.Sort(static (left, right) =>
        {
            int tierCompare = left.AscensionTier.CompareTo(right.AscensionTier);
            return tierCompare != 0 ? tierCompare : string.Compare(left.Id, right.Id, StringComparison.OrdinalIgnoreCase);
        });

        string[] ids = new string[selected.Count];

        for (int i = 0; i < selected.Count; i++)
        {
            ids[i] = selected[i].Id;
        }

        return ids;
    }

    /// <summary>All vow definitions ordered by ascension tier then id, for the selection and journal UI.</summary>
    public static VowDefinition[] GetOrdered(IReadOnlyDictionary<string, VowDefinition>? source = null)
    {
        IReadOnlyDictionary<string, VowDefinition> catalog = source ?? Default;
        VowDefinition[] ordered = new VowDefinition[catalog.Count];
        int index = 0;

        foreach (KeyValuePair<string, VowDefinition> pair in catalog)
        {
            ordered[index++] = pair.Value;
        }

        Array.Sort(ordered, static (left, right) =>
        {
            int tierCompare = left.AscensionTier.CompareTo(right.AscensionTier);
            return tierCompare != 0 ? tierCompare : string.Compare(left.Id, right.Id, StringComparison.OrdinalIgnoreCase);
        });

        return ordered;
    }
}

/// <summary>
/// Active Run Vow state of one run (T22.1). The aggregated <see cref="VowEffects"/> are cached whenever the
/// active set changes, so the per-frame queries <see cref="GetEffects"/> and <see cref="HasVow"/> never allocate.
/// </summary>
public sealed class VowRunState
{
    private readonly IReadOnlyDictionary<string, VowDefinition> _catalog;
    private string[] _activeIds = Array.Empty<string>();
    private VowEffects _effects = VowEffects.None;

    public VowRunState(IReadOnlyDictionary<string, VowDefinition>? catalog = null)
    {
        _catalog = catalog ?? VowCatalog.Default;
    }

    /// <summary>Ids of the active vows in insertion order.</summary>
    public IReadOnlyList<string> ActiveVowIds => _activeIds;

    /// <summary>Cached aggregated effects of the active vows.</summary>
    public VowEffects Effects => _effects;

    /// <summary>Zero-allocation per-frame query of the cached effects.</summary>
    public VowEffects GetEffects()
    {
        return _effects;
    }

    /// <summary>Replaces the active vow set, deduplicates it and recomputes the cached effects.</summary>
    public void SetActiveVows(IEnumerable<string>? activeVowIds)
    {
        List<string> ids = new();
        VowEffects effects = VowEffects.None;

        if (activeVowIds is not null)
        {
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

            foreach (string raw in activeVowIds)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string id = raw.Trim();

                if (!seen.Add(id))
                {
                    continue;
                }

                ids.Add(id);

                if (VowCatalog.TryGet(_catalog, id, out VowDefinition definition))
                {
                    effects = VowEffects.Combine(effects, definition);
                }
            }
        }

        _activeIds = ids.Count == 0 ? Array.Empty<string>() : ids.ToArray();
        _effects = effects;
    }

    /// <summary>Clears every active vow.</summary>
    public void Clear()
    {
        _activeIds = Array.Empty<string>();
        _effects = VowEffects.None;
    }

    /// <summary>Zero-allocation per-frame check whether a vow is active.</summary>
    public bool HasVow(string? vowId)
    {
        if (string.IsNullOrWhiteSpace(vowId))
        {
            return false;
        }

        for (int i = 0; i < _activeIds.Length; i++)
        {
            if (string.Equals(_activeIds[i], vowId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Loads <c>Data/Progression/vows.json</c> (T22.1). A missing, malformed or empty file is reported through the
/// warning sink and falls back to the built-in shipped vows, so the game never crashes on user data.
/// </summary>
public static class VowLoader
{
    public const string VowsFileName = "vows.json";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads the shipped vows from <c>{AppContext.BaseDirectory}/Data/Progression/vows.json</c>.</summary>
    public static IReadOnlyDictionary<string, VowDefinition> LoadVows(Action<string>? warningSink = null)
    {
        return LoadVows(
            Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, DataLoader.ProgressionFolderName),
            warningSink);
    }

    /// <summary>Loads vows from <paramref name="progressionDirectory"/>; falls back to the shipped set on failure.</summary>
    public static IReadOnlyDictionary<string, VowDefinition> LoadVows(string progressionDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(progressionDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        string path = Path.Combine(progressionDirectory, VowsFileName);

        if (!File.Exists(path))
        {
            warn($"Vow data file not found: {path}");
            return CreateFallbackVows();
        }

        VowFileDto? file;

        try
        {
            string json = File.ReadAllText(path);
            file = JsonSerializer.Deserialize<VowFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Vow data file has invalid JSON ({path}): {exception.Message}");
            return CreateFallbackVows();
        }
        catch (IOException exception)
        {
            warn($"Vow data file could not be read ({path}): {exception.Message}");
            return CreateFallbackVows();
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Vow data file could not be read ({path}): {exception.Message}");
            return CreateFallbackVows();
        }

        if (file?.Vows is null)
        {
            warn($"Vow data file has no 'vows' array: {path}");
            return CreateFallbackVows();
        }

        Dictionary<string, VowDefinition> vows = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < file.Vows.Length; i++)
        {
            VowDefinitionDto? dto = file.Vows[i];

            if (dto is null)
            {
                warn($"Skipping null vow entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreate(dto, i, path, warn, out VowDefinition definition))
            {
                continue;
            }

            if (!vows.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate vow '{definition.Id}' in {path}; the first definition wins.");
            }
        }

        if (vows.Count == 0)
        {
            warn($"Vow data file has no valid vows ({path}); using the built-in vows.");
            return CreateFallbackVows();
        }

        return vows;
    }

    /// <summary>Built-in shipped vows used when the data file is missing or broken.</summary>
    public static IReadOnlyDictionary<string, VowDefinition> CreateFallbackVows()
    {
        Dictionary<string, VowDefinition> vows = new(StringComparer.OrdinalIgnoreCase)
        {
            [UnlitPilgrimId] = new VowDefinition
            {
                Id = UnlitPilgrimId,
                NameKey = "vow.unlitPilgrim.name",
                DescKey = "vow.unlitPilgrim.desc",
                FlavorKey = "vow.unlitPilgrim.flavor",
                AscensionTier = 1,
                LanternStartsDry = true,
                LanternFuelEfficiencyMultiplier = 0.65f,
                PlayerGoldMultiplier = 1.5f,
                RelicDropChanceBonus = 0.1f,
            },
            [DreadboundId] = new VowDefinition
            {
                Id = DreadboundId,
                NameKey = "vow.dreadbound.name",
                DescKey = "vow.dreadbound.desc",
                FlavorKey = "vow.dreadbound.flavor",
                AscensionTier = 2,
                MinDreadFloor = 50f,
                RelicDropChanceBonus = 0.2f,
            },
            [BloodpriceId] = new VowDefinition
            {
                Id = BloodpriceId,
                NameKey = "vow.bloodprice.name",
                DescKey = "vow.bloodprice.desc",
                FlavorKey = "vow.bloodprice.flavor",
                AscensionTier = 3,
                EnemyDamageMultiplier = 1.25f,
                EnemyXpMultiplier = 1.5f,
            },
            [AshenOathId] = new VowDefinition
            {
                Id = AshenOathId,
                NameKey = "vow.ashenOath.name",
                DescKey = "vow.ashenOath.desc",
                FlavorKey = "vow.ashenOath.flavor",
                AscensionTier = 4,
                CampfireRestGoldCost = 25,
                BossGoldMultiplier = 2f,
            },
        };

        return vows;
    }

    public const string UnlitPilgrimId = "UnlitPilgrim";
    public const string DreadboundId = "Dreadbound";
    public const string BloodpriceId = "Bloodprice";
    public const string AshenOathId = "AshenOath";

    private static bool TryCreate(VowDefinitionDto dto, int index, string path, Action<string> warn, out VowDefinition definition)
    {
        definition = null!;
        string id = (dto.Id ?? string.Empty).Trim();

        if (id.Length == 0)
        {
            warn($"Skipping vow at index {index} in {path}: id is empty.");
            return false;
        }

        string nameKey = (dto.NameKey ?? string.Empty).Trim();
        string descKey = (dto.DescKey ?? string.Empty).Trim();
        string flavorKey = (dto.FlavorKey ?? string.Empty).Trim();

        if (nameKey.Length == 0 || descKey.Length == 0 || flavorKey.Length == 0)
        {
            warn($"Skipping vow '{id}' in {path}: nameKey, descKey and flavorKey are required.");
            return false;
        }

        definition = new VowDefinition
        {
            Id = id,
            NameKey = nameKey,
            DescKey = descKey,
            FlavorKey = flavorKey,
            AscensionTier = Math.Clamp(dto.AscensionTier ?? 1, 1, VowCatalog.MaxAscensionTier),
            LanternStartsDry = dto.LanternStartsDry,
            LanternFuelEfficiencyMultiplier = VowEffects.SafeMultiplier(dto.LanternFuelEfficiencyMultiplier ?? 1f),
            PlayerGoldMultiplier = VowEffects.SafeMultiplier(dto.PlayerGoldMultiplier ?? 1f),
            RelicDropChanceBonus = Math.Clamp(NonNegative(dto.RelicDropChanceBonus ?? 0f), 0f, 1f),
            MinDreadFloor = Math.Clamp(NonNegative(dto.MinDreadFloor ?? 0f), 0f, 100f),
            EnemyDamageMultiplier = VowEffects.SafeMultiplier(dto.EnemyDamageMultiplier ?? 1f),
            EnemyXpMultiplier = VowEffects.SafeMultiplier(dto.EnemyXpMultiplier ?? 1f),
            CampfireRestGoldCost = Math.Max(dto.CampfireRestGoldCost ?? 0, 0),
            BossGoldMultiplier = VowEffects.SafeMultiplier(dto.BossGoldMultiplier ?? 1f),
        };

        return true;
    }

    private static float NonNegative(float value)
    {
        return float.IsFinite(value) && value > 0f ? value : 0f;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[VowLoader] " + message);
    }

    private sealed class VowFileDto
    {
        public VowDefinitionDto?[]? Vows { get; set; }
    }

    private sealed class VowDefinitionDto
    {
        public string? Id { get; set; }

        public string? NameKey { get; set; }

        public string? DescKey { get; set; }

        public string? FlavorKey { get; set; }

        public int? AscensionTier { get; set; }

        public bool LanternStartsDry { get; set; }

        public float? LanternFuelEfficiencyMultiplier { get; set; }

        public float? PlayerGoldMultiplier { get; set; }

        public float? RelicDropChanceBonus { get; set; }

        public float? MinDreadFloor { get; set; }

        public float? EnemyDamageMultiplier { get; set; }

        public float? EnemyXpMultiplier { get; set; }

        public int? CampfireRestGoldCost { get; set; }

        public float? BossGoldMultiplier { get; set; }
    }
}
