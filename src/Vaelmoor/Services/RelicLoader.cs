using System.Diagnostics;
using System.Text.Json;

namespace Vaelmoor.Services;

public static class RelicLoader
{
    public const string RelicsFileName = "relics.json";

    private const string RelicsFolderName = "Items";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static IReadOnlyDictionary<string, RelicDefinition> LoadRelics(Action<string>? warningSink = null)
    {
        return LoadRelics(Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, RelicsFolderName), warningSink);
    }

    public static IReadOnlyDictionary<string, RelicDefinition> LoadRelics(string itemsDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemsDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, RelicDefinition> entries = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(itemsDirectory, RelicsFileName);

        if (!File.Exists(path))
        {
            warn($"Relic data file not found: {path}");
            return entries;
        }

        RelicFileDto? file = ReadFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return entries;
        }

        RelicDefinitionDto[]? items = file?.Relics;

        if (items is null)
        {
            warn(file is null
                ? $"Relic data file is empty or null: {path}"
                : $"Relic data file has no 'relics' array: {path}");

            return entries;
        }

        for (int i = 0; i < items.Length; i++)
        {
            RelicDefinitionDto? dto = items[i];

            if (dto is null)
            {
                warn($"Skipping null relic entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreate(dto, i, path, warn, out RelicDefinition definition))
            {
                continue;
            }

            if (!entries.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate relic '{definition.Id}' in {path}; the first wins.");
            }
        }

        return entries;
    }

    private static RelicFileDto? ReadFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<RelicFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Relic data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Relic data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Relic data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static bool TryCreate(RelicDefinitionDto dto, int index, string path, Action<string> warn, out RelicDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping relic entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.NameKey))
        {
            warn($"Skipping relic '{dto.Id}' in {path}: missing 'nameKey'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.DescriptionKey))
        {
            warn($"Skipping relic '{dto.Id}' in {path}: missing 'descriptionKey'.");
            return false;
        }

        definition = new RelicDefinition
        {
            Id = dto.Id.Trim(),
            NameKey = dto.NameKey.Trim(),
            DescriptionKey = dto.DescriptionKey.Trim(),
            IconKey = dto.IconKey?.Trim() ?? string.Empty,
            SpriteKey = dto.SpriteKey?.Trim() ?? string.Empty,
            BlessingKey = dto.BlessingKey?.Trim() ?? string.Empty,
            CurseKey = dto.CurseKey?.Trim() ?? string.Empty,
            FlavorKey = dto.FlavorKey?.Trim() ?? string.Empty,
            MovementSpeedMultiplier = dto.MovementSpeedMultiplier > 0f ? dto.MovementSpeedMultiplier : 1f,
            BackstepStaminaCostMultiplier = dto.BackstepStaminaCostMultiplier > 0f ? dto.BackstepStaminaCostMultiplier : 1f,
            TrapsVisibleInDarkness = dto.TrapsVisibleInDarkness,
            CanBlock = dto.CanBlock,
            CanParry = dto.CanParry,
            ParryStaminaRestore = MathF.Max(dto.ParryStaminaRestore, 0f),
            ParryHeal = MathF.Max(dto.ParryHeal, 0f),
            IncomingDamageMultiplier = dto.IncomingDamageMultiplier > 0f ? dto.IncomingDamageMultiplier : 1f,
            LanternFuelConsumptionMultiplier = dto.LanternFuelConsumptionMultiplier > 0f ? dto.LanternFuelConsumptionMultiplier : 1f,
            LanternBurnsNearby = dto.LanternBurnsNearby,
            DreadGainMultiplierWhenExtinguished = dto.DreadGainMultiplierWhenExtinguished > 0f ? dto.DreadGainMultiplierWhenExtinguished : 1f,
            MeleeDamageMultiplier = dto.MeleeDamageMultiplier > 0f ? dto.MeleeDamageMultiplier : 1f,
            InstantGuardBreakOnStaggered = dto.InstantGuardBreakOnStaggered,
            WindupDurationMultiplier = dto.WindupDurationMultiplier > 0f ? dto.WindupDurationMultiplier : 1f,
            LanternLitDamageMultiplier = dto.LanternLitDamageMultiplier > 0f ? dto.LanternLitDamageMultiplier : 1f,
            LanternUnlitDamageMultiplier = dto.LanternUnlitDamageMultiplier > 0f ? dto.LanternUnlitDamageMultiplier : 1f,
            DreadDamageMultiplierBonus = MathF.Max(dto.DreadDamageMultiplierBonus, 0f),
            CatalystPowerMultiplier = dto.CatalystPowerMultiplier > 0f ? dto.CatalystPowerMultiplier : 1f,
        };

        return true;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[RelicLoader] " + message);
    }

    private sealed class RelicFileDto
    {
        public RelicDefinitionDto[]? Relics { get; set; }
    }

    private sealed class RelicDefinitionDto
    {
        public string? Id { get; set; }

        public string? NameKey { get; set; }

        public string? DescriptionKey { get; set; }

        public string? IconKey { get; set; }

        public string? SpriteKey { get; set; }

        public string? BlessingKey { get; set; }

        public string? CurseKey { get; set; }

        public string? FlavorKey { get; set; }

        public float MovementSpeedMultiplier { get; set; }

        public float BackstepStaminaCostMultiplier { get; set; }

        public bool TrapsVisibleInDarkness { get; set; }

        public bool CanBlock { get; set; } = true;

        public bool CanParry { get; set; } = true;

        public float ParryStaminaRestore { get; set; }

        public float ParryHeal { get; set; }

        public float IncomingDamageMultiplier { get; set; }

        public float LanternFuelConsumptionMultiplier { get; set; }

        public bool LanternBurnsNearby { get; set; }

        public float DreadGainMultiplierWhenExtinguished { get; set; }

        public float MeleeDamageMultiplier { get; set; }

        public bool InstantGuardBreakOnStaggered { get; set; }

        public float WindupDurationMultiplier { get; set; }

        public float LanternLitDamageMultiplier { get; set; }

        public float LanternUnlitDamageMultiplier { get; set; }

        public float DreadDamageMultiplierBonus { get; set; }

        public float CatalystPowerMultiplier { get; set; }
    }
}
