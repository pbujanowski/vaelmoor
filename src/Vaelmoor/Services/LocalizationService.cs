using System.Diagnostics;
using System.Text.Json;

namespace Vaelmoor.Services;

/// <summary>
/// Loads a flat JSON string dictionary for one language.
/// A missing file, bad JSON or missing key never crashes the game; it logs one warning and uses a fallback.
/// </summary>
public sealed class LocalizationService
{
    public const string DefaultLanguage = "en";

    private const string FileExtension = ".json";

    private readonly Dictionary<string, string> _strings;
    private readonly Action<string> _warningSink;

    public LocalizationService(IReadOnlyDictionary<string, string> strings, string language = DefaultLanguage, Action<string>? warningSink = null)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentException.ThrowIfNullOrWhiteSpace(language);

        _strings = new Dictionary<string, string>(strings.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> pair in strings)
        {
            _strings[pair.Key] = pair.Value;
        }

        Language = language;
        _warningSink = warningSink ?? DefaultWarningSink;
    }

    public string Language { get; }

    public int Count => _strings.Count;

    /// <summary>
    /// Loads <c>Data/Localization/{language}.json</c>. If that file is unavailable, falls back to <see cref="DefaultLanguage"/>.
    /// </summary>
    public static LocalizationService Load(string localizationDirectory, string language = DefaultLanguage, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localizationDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(language);

        Action<string> warn = warningSink ?? DefaultWarningSink;

        if (TryLoadFile(Path.Combine(localizationDirectory, language + FileExtension), warn, out Dictionary<string, string> strings))
        {
            return new LocalizationService(strings, language, warn);
        }

        if (!string.Equals(language, DefaultLanguage, StringComparison.OrdinalIgnoreCase)
            && TryLoadFile(Path.Combine(localizationDirectory, DefaultLanguage + FileExtension), warn, out strings))
        {
            warn($"Falling back to '{DefaultLanguage}' localization for '{language}'.");
            return new LocalizationService(strings, DefaultLanguage, warn);
        }

        return new LocalizationService(new Dictionary<string, string>(), language, warn);
    }

    /// <summary>Returns the localized text, or the key itself (with a warning) when it is missing.</summary>
    public string Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (_strings.TryGetValue(key, out string? value) && value is not null)
        {
            return value;
        }

        _warningSink($"Missing localization key '{key}' for language '{Language}'.");
        return key;
    }

    private static bool TryLoadFile(string path, Action<string> warn, out Dictionary<string, string> strings)
    {
        strings = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!File.Exists(path))
        {
            warn($"Localization file not found: {path}");
            return false;
        }

        try
        {
            string json = File.ReadAllText(path);
            Dictionary<string, string>? parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);

            if (parsed is null)
            {
                warn($"Localization file is empty or not an object: {path}");
                return false;
            }

            foreach (KeyValuePair<string, string> pair in parsed)
            {
                strings[pair.Key] = pair.Value;
            }

            return true;
        }
        catch (JsonException exception)
        {
            warn($"Localization file has invalid JSON ({path}): {exception.Message}");
            return false;
        }
        catch (IOException exception)
        {
            warn($"Localization file could not be read ({path}): {exception.Message}");
            return false;
        }
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[LocalizationService] " + message);
    }
}
