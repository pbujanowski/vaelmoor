using System.Diagnostics;
using System.Text;
using System.Text.Json;

using Vaelmoor.Models;

namespace Vaelmoor.Services;

/// <summary>
/// Loads a flat JSON string dictionary for one language.
/// A missing file, bad JSON or missing key never crashes the game; it logs one warning and uses a fallback.
/// <see cref="SetLanguage"/> swaps the strings in place and raises <see cref="Changed"/> once per real switch,
/// so screens that cached localized text can refresh it without polling (T7.3).
/// </summary>
public sealed class LocalizationService
{
    public const string DefaultLanguage = "en";

    private const string FileExtension = ".json";

    private readonly Dictionary<string, string> _strings;
    private readonly Action<string> _warningSink;
    private readonly string _localizationDirectory;
    private readonly Dictionary<PlayerFormatKey, string> _playerFormatCache = new();

    public LocalizationService(IReadOnlyDictionary<string, string> strings, string language = DefaultLanguage, Action<string>? warningSink = null)
        : this(strings, language, warningSink, string.Empty)
    {
    }

    private LocalizationService(IReadOnlyDictionary<string, string> strings, string language, Action<string>? warningSink, string localizationDirectory)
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
        _localizationDirectory = localizationDirectory;
    }

    /// <summary>Fires once per real language switch from <see cref="SetLanguage"/>; never fires for the same language.</summary>
    public event Action<LocalizationChangedEvent>? Changed;

    public string Language { get; private set; }

    public int Count => _strings.Count;

    /// <summary>
    /// Loads <c>Data/Localization/{language}.json</c> into this live instance and raises <see cref="Changed"/>
    /// once when the active language really changes. A file that cannot be read keeps the current strings, so the
    /// screen never goes blank (AGENTS.md fallback rule). Returns <see langword="true"/> when the language switched.
    /// </summary>
    public bool SetLanguage(string language)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);

        if (string.Equals(language, Language, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (_localizationDirectory.Length == 0)
        {
            _warningSink($"Cannot switch language to '{language}': this service was not loaded from a directory.");
            return false;
        }

        LocalizationService next = Load(_localizationDirectory, language, _warningSink);

        if (string.Equals(next.Language, Language, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string previousLanguage = Language;
        _strings.Clear();
        _playerFormatCache.Clear();

        foreach (KeyValuePair<string, string> pair in next._strings)
        {
            _strings[pair.Key] = pair.Value;
        }

        Language = next.Language;
        Changed?.Invoke(new LocalizationChangedEvent(Language, previousLanguage));
        return true;
    }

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
            return new LocalizationService(strings, language, warn, localizationDirectory);
        }

        if (!string.Equals(language, DefaultLanguage, StringComparison.OrdinalIgnoreCase)
            && TryLoadFile(Path.Combine(localizationDirectory, DefaultLanguage + FileExtension), warn, out strings))
        {
            warn($"Falling back to '{DefaultLanguage}' localization for '{language}'.");
            return new LocalizationService(strings, DefaultLanguage, warn, localizationDirectory);
        }

        return new LocalizationService(new Dictionary<string, string>(), language, warn, localizationDirectory);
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

    /// <summary>
    /// Formats a localized string for the player profile (T10.7). Substitutes <c>{playerName}</c> and resolves
    /// grammatical gender tags <c>{g:maleForm|femaleForm}</c>. Results are cached per key/name/gender and the cache
    /// clears on a language switch, so repeated calls in a frame allocate nothing.
    /// </summary>
    public string FormatForPlayer(string key, string playerName, CharacterGender gender)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        string name = playerName ?? string.Empty;
        CharacterGender normalizedGender = gender == CharacterGender.Female ? CharacterGender.Female : CharacterGender.Male;
        PlayerFormatKey cacheKey = new(key, name, normalizedGender);

        if (_playerFormatCache.TryGetValue(cacheKey, out string? cached))
        {
            return cached!;
        }

        string formatted = FormatPlayerText(Get(key), name, normalizedGender);
        _playerFormatCache[cacheKey] = formatted;
        return formatted;
    }

    private static string FormatPlayerText(string template, string playerName, CharacterGender gender)
    {
        if (template.Length == 0)
        {
            return string.Empty;
        }

        StringBuilder builder = new(template.Length + playerName.Length);
        int index = 0;

        while (index < template.Length)
        {
            char current = template[index];

            if (current == '{')
            {
                if (string.CompareOrdinal(template, index, "{playerName}", 0, 12) == 0)
                {
                    builder.Append(playerName);
                    index += 12;
                    continue;
                }

                if (index + 2 < template.Length && template[index + 1] == 'g' && template[index + 2] == ':')
                {
                    int close = template.IndexOf('}', index + 3);

                    if (close > index + 3)
                    {
                        int separator = template.IndexOf('|', index + 3, close - (index + 3));

                        if (separator >= 0)
                        {
                            int start = gender == CharacterGender.Female ? separator + 1 : index + 3;
                            int length = gender == CharacterGender.Female ? close - (separator + 1) : separator - (index + 3);
                            builder.Append(template, start, length);
                            index = close + 1;
                            continue;
                        }
                    }
                }
            }

            builder.Append(current);
            index++;
        }

        return builder.ToString();
    }

    private readonly record struct PlayerFormatKey(string Key, string PlayerName, CharacterGender Gender);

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
