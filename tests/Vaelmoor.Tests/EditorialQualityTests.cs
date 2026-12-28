using System.Text.Json;
using System.Text.RegularExpressions;

using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests;

/// <summary>
/// T23.4 editorial gates: shipped bestiary, items, quests and lore notes must carry authored
/// two-sentence prose in both locales, keep stable IDs aligned with shipped data, and avoid
/// retired naming drift.
/// </summary>
public sealed class EditorialQualityTests
{
    private static readonly string _localizationDirectory =
        Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");

    private static readonly Regex _polishDiacritic = new(@"[ąćęłńóśźżĄĆĘŁŃÓŚŹŻ]", RegexOptions.Compiled);

    private static readonly Regex _pascalCaseId = new(@"^[A-Z][A-Za-z0-9]*$", RegexOptions.Compiled);

    private static readonly Regex _englishLightLink = new(@"lantern|light|flame|dark|shadow", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex _polishLightLink = new(@"latarn|świat|płomie|ogień|ogn|ciemn|cien", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] _retiredPolishNames = { "Czarnomorska", "Pusty Pasterz", "Popielnym Trzęsawisku" };

    private static Dictionary<string, string> ReadLocalization(string language)
    {
        string json = File.ReadAllText(Path.Combine(_localizationDirectory, language + ".json"));
        return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();
    }

    private static void AssertAuthoredProse(Dictionary<string, string> catalogue, string key, string label)
    {
        Assert.True(catalogue.TryGetValue(key, out string? value), $"Missing localization key '{key}' for {label}.");
        Assert.False(string.IsNullOrWhiteSpace(value), $"Empty localization value for '{key}'.");
        Assert.True(Regex.Count(value!, @"[.!?]") >= 2, $"{label} '{key}' needs at least two sentences.");
    }

    [Fact]
    public void BestiaryIdsMatchShippedEnemiesAndLocalizationKeysFollowConvention()
    {
        BestiaryCatalog catalog = BestiaryLoader.LoadCatalog();
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();
        Dictionary<string, string> english = ReadLocalization("en");
        Dictionary<string, string> polish = ReadLocalization("pl");

        Assert.NotEmpty(catalog.Entries);

        foreach (BestiaryDefinition entry in catalog.Entries.Values)
        {
            Assert.True(enemies.ContainsKey(entry.Id), $"Bestiary id '{entry.Id}' has no matching shipped enemy.");
            string slug = char.ToLowerInvariant(entry.Id[0]) + entry.Id[1..];
            string noThe = slug.StartsWith("the", StringComparison.Ordinal) && slug.Length > 3 && char.IsUpper(slug[3])
                ? char.ToLowerInvariant(slug[3]) + slug[4..]
                : slug;
            string[] loreCandidates = { $"bestiary.{slug}.lore", $"bestiary.{noThe}.lore" };
            string[] lightCandidates = { $"bestiary.{slug}.light", $"bestiary.{noThe}.light" };
            Assert.Contains(entry.LoreTextKey, loreCandidates);
            Assert.Contains(entry.LightReactionKey, lightCandidates);
            Assert.True(english.ContainsKey(entry.LoreTextKey), $"Missing English key '{entry.LoreTextKey}'.");
            Assert.True(polish.ContainsKey(entry.LoreTextKey), $"Missing Polish key '{entry.LoreTextKey}'.");
            Assert.True(english.ContainsKey(entry.LightReactionKey), $"Missing English key '{entry.LightReactionKey}'.");
            Assert.True(polish.ContainsKey(entry.LightReactionKey), $"Missing Polish key '{entry.LightReactionKey}'.");
        }

        foreach (BestiaryZoneRewardDefinition reward in catalog.ZoneRewards)
        {
            Assert.True(zones.ContainsKey(reward.ZoneId), $"Zone reward '{reward.BoonId}' names unknown zone '{reward.ZoneId}'.");

            foreach (string archetypeId in reward.ArchetypeIds)
            {
                Assert.True(catalog.Entries.ContainsKey(archetypeId), $"Zone reward '{reward.BoonId}' names unknown bestiary id '{archetypeId}'.");
                Assert.True(enemies.ContainsKey(archetypeId), $"Zone reward '{reward.BoonId}' names unknown enemy id '{archetypeId}'.");
            }
        }
    }

    [Fact]
    public void BestiaryLoreAndLightCarryAuthoredProseWithLanternLinkInBothLocales()
    {
        BestiaryCatalog catalog = BestiaryLoader.LoadCatalog();
        Dictionary<string, string> english = ReadLocalization("en");
        Dictionary<string, string> polish = ReadLocalization("pl");

        foreach (BestiaryDefinition entry in catalog.Entries.Values)
        {
            AssertAuthoredProse(english, entry.LoreTextKey, "English bestiary lore");
            AssertAuthoredProse(polish, entry.LoreTextKey, "Polish bestiary lore");
            AssertAuthoredProse(english, entry.LightReactionKey, "English bestiary light");
            AssertAuthoredProse(polish, entry.LightReactionKey, "Polish bestiary light");
            Assert.NotEqual(english[entry.LoreTextKey], polish[entry.LoreTextKey]);
            Assert.NotEqual(english[entry.LightReactionKey], polish[entry.LightReactionKey]);
            Assert.True(_englishLightLink.IsMatch(english[entry.LightReactionKey]), $"English light hint for '{entry.Id}' must state its lantern/dark reaction.");
            Assert.True(_polishLightLink.IsMatch(polish[entry.LightReactionKey]), $"Polish light hint for '{entry.Id}' must state its lantern/dark reaction.");
            Assert.True(_polishDiacritic.IsMatch(polish[entry.LoreTextKey]), $"Polish lore for '{entry.Id}' is missing diacritics.");
            Assert.True(_polishDiacritic.IsMatch(polish[entry.LightReactionKey]), $"Polish light hint for '{entry.Id}' is missing diacritics.");
        }
    }

    [Fact]
    public void EveryItemDescriptionCarriesAuthoredProseInBothLocales()
    {
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();
        Dictionary<string, string> english = ReadLocalization("en");
        Dictionary<string, string> polish = ReadLocalization("pl");

        Assert.NotEmpty(items);

        foreach (ItemDefinition item in items.Values)
        {
            AssertAuthoredProse(english, item.DescriptionKey, $"English item '{item.Id}' description");
            AssertAuthoredProse(polish, item.DescriptionKey, $"Polish item '{item.Id}' description");
            Assert.NotEqual(english[item.DescriptionKey], polish[item.DescriptionKey]);
            Assert.True(_polishDiacritic.IsMatch(polish[item.DescriptionKey]), $"Polish item '{item.Id}' description is missing diacritics.");
        }
    }

    [Fact]
    public void EveryQuestIdIsPascalCaseAndItsProseCarriesAuthoredVoice()
    {
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        Dictionary<string, string> english = ReadLocalization("en");
        Dictionary<string, string> polish = ReadLocalization("pl");

        Assert.NotEmpty(quests);

        foreach (QuestDefinition quest in quests.Values)
        {
            Assert.True(_pascalCaseId.IsMatch(quest.Id), $"Quest id '{quest.Id}' must be PascalCase.");

            string[] proseKeys = { quest.DescriptionKey, quest.IntroDialogueKey, quest.InProgressDialogueKey, quest.TurnInDialogueKey, quest.IdleChatterKey };

            foreach (string key in proseKeys)
            {
                AssertAuthoredProse(english, key, $"English quest '{quest.Id}' prose");
                AssertAuthoredProse(polish, key, $"Polish quest '{quest.Id}' prose");
                Assert.NotEqual(english[key], polish[key]);
                Assert.True(_polishDiacritic.IsMatch(polish[key]), $"Polish quest '{quest.Id}' prose '{key}' is missing diacritics.");
            }

            foreach (QuestBranchDefinition branch in quest.Branches)
            {
                AssertAuthoredProse(english, branch.ChoicePromptKey, $"English branch '{branch.BranchId}' prompt");
                AssertAuthoredProse(polish, branch.ChoicePromptKey, $"Polish branch '{branch.BranchId}' prompt");
            }
        }
    }

    [Fact]
    public void LoreNotesCarryAuthoredProseWithDiacriticsAndAvoidRetiredNames()
    {
        Dictionary<string, string> english = ReadLocalization("en");
        Dictionary<string, string> polish = ReadLocalization("pl");

        string[] loreBodies = english.Keys
            .Where(key => key.StartsWith("lore.", StringComparison.Ordinal) && key.EndsWith(".body", StringComparison.Ordinal))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(6, loreBodies.Length);

        foreach (string bodyKey in loreBodies)
        {
            string baseKey = bodyKey[..^".body".Length];
            AssertAuthoredProse(english, bodyKey, "English lore note");
            AssertAuthoredProse(polish, bodyKey, "Polish lore note");
            Assert.NotEqual(english[bodyKey], polish[bodyKey]);
            Assert.True(_polishDiacritic.IsMatch(polish[bodyKey]), $"Polish lore note '{bodyKey}' is missing diacritics.");
            Assert.Equal(english[bodyKey], english[baseKey]);
            Assert.Equal(polish[bodyKey], polish[baseKey]);
            Assert.True(english.ContainsKey(baseKey + ".title"));
            Assert.True(polish.ContainsKey(baseKey + ".title"));
        }

        foreach (string retired in _retiredPolishNames)
        {
            Assert.DoesNotContain(polish.Values, value => value.Contains(retired, StringComparison.OrdinalIgnoreCase));
        }
    }
}
