using System.Diagnostics;
using System.Text.Json;

namespace Vaelmoor.Services;

public static class BestiaryLoader
{
    public const string BestiaryFileName = "bestiary.json";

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
        ArgumentException.ThrowIfNullOrWhiteSpace(bestiaryDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, BestiaryDefinition> entries = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(bestiaryDirectory, BestiaryFileName);

        if (!File.Exists(path))
        {
            warn($"Bestiary data file not found: {path}");
            return entries;
        }

        BestiaryFileDto? file = ReadFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return entries;
        }

        BestiaryDefinitionDto[]? items = file?.Bestiary ?? file?.Entries;

        if (items is null)
        {
            warn(file is null
                ? $"Bestiary data file is empty or null: {path}"
                : $"Bestiary data file has no 'bestiary'/'entries' array: {path}");

            return entries;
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

        return entries;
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
            BackstabDamageBonus = MathF.Max(dto.BackstabDamageBonus, 0f),
            DreadGainMultiplier = dto.DreadGainMultiplier > 0f ? dto.DreadGainMultiplier : 1f,
            GuardBreakBonus = MathF.Max(dto.GuardBreakBonus, 0f),
        };

        return true;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[BestiaryLoader] " + message);
    }

    private sealed class BestiaryFileDto
    {
        public BestiaryDefinitionDto[]? Bestiary { get; set; }

        public BestiaryDefinitionDto[]? Entries { get; set; }
    }

    private sealed class BestiaryDefinitionDto
    {
        public string? Id { get; set; }

        public string? LoreTextKey { get; set; }

        public string? LightReactionKey { get; set; }

        public float BackstabDamageBonus { get; set; }

        public float DreadGainMultiplier { get; set; }

        public float GuardBreakBonus { get; set; }
    }
}
