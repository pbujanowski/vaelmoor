using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class SkillLoaderTests : IDisposable
{
    private readonly string _directory;

    public SkillLoaderTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-skills-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void DefaultLoadReadsShippedSkills()
    {
        SkillCatalog catalog = SkillLoader.LoadSkills();

        Assert.Equal(15, catalog.Skills.Count);
        Assert.True(catalog.Skills.ContainsKey("ShieldBash"));
        Assert.True(catalog.Skills.ContainsKey("LanternWard"));
        Assert.True(catalog.Skills.ContainsKey("IronResolve"));
        Assert.True(catalog.Skills.ContainsKey("ShadowVeil"));
        Assert.True(catalog.Skills.ContainsKey("VenomEdge"));
        Assert.True(catalog.Skills.ContainsKey("NightEyes"));
        Assert.True(catalog.Skills.ContainsKey("PinnedDown"));
        Assert.True(catalog.Skills.ContainsKey("LanternFlare"));
        Assert.True(catalog.Skills.ContainsKey("SilveredTips"));
        Assert.True(catalog.Skills.ContainsKey("VanguardBulwark"));
        Assert.True(catalog.Skills.ContainsKey("VanguardRiposte"));
        Assert.True(catalog.Skills.ContainsKey("StalkerLongShadow"));
        Assert.True(catalog.Skills.ContainsKey("StalkerBleedingStrikes"));
        Assert.True(catalog.Skills.ContainsKey("WitchHunterSnapCombo"));
        Assert.True(catalog.Skills.ContainsKey("WitchHunterRangedUtility"));
        Assert.Equal(3, catalog.ExclusiveGroups.Count);
    }

    [Fact]
    public void ShippedSkillsAreTiedToTheirClasses()
    {
        SkillCatalog catalog = SkillLoader.LoadSkills();

        Assert.Equal("Vanguard", catalog.Skills["ShieldBash"].ClassId);
        Assert.Equal("Vanguard", catalog.Skills["LanternWard"].ClassId);
        Assert.Equal("Vanguard", catalog.Skills["IronResolve"].ClassId);
        Assert.Equal("Stalker", catalog.Skills["ShadowVeil"].ClassId);
        Assert.Equal("Stalker", catalog.Skills["VenomEdge"].ClassId);
        Assert.Equal("Stalker", catalog.Skills["NightEyes"].ClassId);
        Assert.Equal("WitchHunter", catalog.Skills["PinnedDown"].ClassId);
        Assert.Equal("WitchHunter", catalog.Skills["LanternFlare"].ClassId);
        Assert.Equal("WitchHunter", catalog.Skills["SilveredTips"].ClassId);
    }

    [Fact]
    public void ShippedSkillKindsAndRanksAreValid()
    {
        SkillCatalog catalog = SkillLoader.LoadSkills();

        Assert.Equal(SkillKind.Passive, catalog.Skills["ShieldBash"].Kind);
        Assert.Equal(SkillKind.Passive, catalog.Skills["LanternWard"].Kind);
        Assert.Equal(SkillKind.Passive, catalog.Skills["IronResolve"].Kind);
        Assert.Equal(SkillKind.Passive, catalog.Skills["ShadowVeil"].Kind);
        Assert.Equal(SkillKind.Passive, catalog.Skills["VenomEdge"].Kind);
        Assert.Equal(SkillKind.Passive, catalog.Skills["NightEyes"].Kind);
        Assert.Equal(SkillKind.Passive, catalog.Skills["PinnedDown"].Kind);
        Assert.Equal(SkillKind.Active, catalog.Skills["LanternFlare"].Kind);
        Assert.Equal(SkillKind.Passive, catalog.Skills["SilveredTips"].Kind);

        Assert.Equal(2, catalog.Skills["ShieldBash"].MaxRank);
        Assert.Equal(1, catalog.Skills["LanternWard"].MaxRank);
        Assert.Equal(2, catalog.Skills["IronResolve"].MaxRank);
        Assert.Equal(2, catalog.Skills["ShadowVeil"].MaxRank);
        Assert.Equal(2, catalog.Skills["VenomEdge"].MaxRank);
        Assert.Equal(1, catalog.Skills["NightEyes"].MaxRank);
        Assert.Equal(2, catalog.Skills["PinnedDown"].MaxRank);
        Assert.Equal(1, catalog.Skills["LanternFlare"].MaxRank);
        Assert.Equal(2, catalog.Skills["SilveredTips"].MaxRank);
        Assert.Equal("LanternFlare", catalog.Skills["LanternFlare"].ActiveAbilityId);
    }

    [Fact]
    public void ShippedSkillsExposeTheirPassiveModifiers()
    {
        SkillCatalog catalog = SkillLoader.LoadSkills();

        Assert.Empty(catalog.Skills["ShieldBash"].Modifiers);
        Assert.Empty(catalog.Skills["ShadowVeil"].Modifiers);
        Assert.Empty(catalog.Skills["SilveredTips"].Modifiers);
    }

    [Fact]
    public void ShippedLevelingRulesAreLoaded()
    {
        LevelingDefinition leveling = SkillLoader.LoadSkills().Leveling;

        Assert.Equal(2, leveling.AttributePointsPerLevel);
        Assert.Equal(1, leveling.SkillPointsPerLevel);
        Assert.Equal(8f, leveling.HealthPerLevel);
        Assert.Equal(5f, leveling.StaminaPerLevel);
        Assert.Equal(6f, leveling.HealthPerAttributePoint);
        Assert.Equal(4f, leveling.StaminaPerAttributePoint);
        Assert.Equal(0.5f, leveling.StaminaRegenPerEndurancePoint);
        Assert.Equal(1.5f, leveling.NextLevelXpMultiplier);
        Assert.Equal(30, leveling.MaxLevel);
        Assert.True(leveling.HealOnLevelUp);
    }

    [Fact]
    public void ShippedSkillsHaveLocalizedNamesAndDescriptions()
    {
        SkillCatalog catalog = SkillLoader.LoadSkills();
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, "Data", "Localization");

        AssertShippedSkillKeysAreLocalized(catalog, localizationDirectory, "en");
        AssertShippedSkillKeysAreLocalized(catalog, localizationDirectory, "pl");
    }

    [Fact]
    public void LookupIsCaseInsensitive()
    {
        SkillCatalog catalog = SkillLoader.LoadSkills();

        Assert.True(catalog.Skills.TryGetValue("sHiElDbAsH", out SkillDefinition? skill));
        Assert.Equal("ShieldBash", skill.Id);
    }

    [Fact]
    public void LoadRejectsBlankDirectory()
    {
        Assert.Throws<ArgumentException>(() => SkillLoader.LoadSkills(" "));
    }

    [Fact]
    public void MissingFileReturnsEmptyCatalogAndDefaultLeveling()
    {
        List<string> warnings = new();

        SkillCatalog catalog = SkillLoader.LoadSkills(Path.Combine(_directory, "absent"), warnings.Add);

        Assert.Empty(catalog.Skills);
        Assert.Same(LevelingDefinition.Default, catalog.Leveling);
        Assert.Single(warnings);
        Assert.Contains(SkillLoader.SkillsFileName, warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidJsonReturnsEmptyCatalogAndWarns()
    {
        WriteSkillsFile("{ not json");
        List<string> warnings = new();

        SkillCatalog catalog = SkillLoader.LoadSkills(_directory, warnings.Add);

        Assert.Empty(catalog.Skills);
        Assert.Single(warnings);
        Assert.Contains("invalid JSON", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void NullRootReturnsEmptyCatalogAndWarns()
    {
        WriteSkillsFile("null");
        List<string> warnings = new();

        SkillCatalog catalog = SkillLoader.LoadSkills(_directory, warnings.Add);

        Assert.Empty(catalog.Skills);
        Assert.Single(warnings);
    }

    [Fact]
    public void MissingSkillsArrayReturnsEmptyCatalogAndWarns()
    {
        WriteSkillsFile("{}");
        List<string> warnings = new();

        SkillCatalog catalog = SkillLoader.LoadSkills(_directory, warnings.Add);

        Assert.Empty(catalog.Skills);
        Assert.Single(warnings);
        Assert.Contains("'skills'", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void EmptySkillsArrayLoadsWithoutWarnings()
    {
        WriteSkillsFile("""{ "skills": [] }""");
        List<string> warnings = new();

        SkillCatalog catalog = SkillLoader.LoadSkills(_directory, warnings.Add);

        Assert.Empty(catalog.Skills);
        Assert.Empty(warnings);
    }

    [Fact]
    public void NullEntryIsSkipped()
    {
        WriteSkillsFile("""{ "skills": [ null ] }""");
        List<string> warnings = new();

        SkillCatalog catalog = SkillLoader.LoadSkills(_directory, warnings.Add);

        Assert.Empty(catalog.Skills);
        Assert.Single(warnings);
        Assert.Contains("null", warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "id": "", "nameKey": "n", "descriptionKey": "d", "classId": "Vanguard", "kind": "Passive", "maxRank": 1 }""", "missing 'id'")]
    [InlineData("""{ "id": "A", "nameKey": "", "descriptionKey": "d", "classId": "Vanguard", "kind": "Passive", "maxRank": 1 }""", "missing 'nameKey'")]
    [InlineData("""{ "id": "A", "nameKey": "n", "descriptionKey": "", "classId": "Vanguard", "kind": "Passive", "maxRank": 1 }""", "missing 'descriptionKey'")]
    [InlineData("""{ "id": "A", "nameKey": "n", "descriptionKey": "d", "classId": "", "kind": "Passive", "maxRank": 1 }""", "missing 'classId'")]
    [InlineData("""{ "id": "A", "nameKey": "n", "descriptionKey": "d", "classId": "Vanguard", "kind": "Spell", "maxRank": 1 }""", "unknown kind")]
    [InlineData("""{ "id": "A", "nameKey": "n", "descriptionKey": "d", "classId": "Vanguard", "kind": "Passive", "maxRank": 0 }""", "'maxRank' must be positive")]
    [InlineData("""{ "id": "A", "nameKey": "n", "descriptionKey": "d", "classId": "Vanguard", "kind": "Active", "maxRank": 1 }""", "active skill needs an 'activeAbilityId'")]
    public void InvalidSkillEntryIsSkipped(string entry, string expectedWarning)
    {
        WriteSkillsFile($$"""{ "skills": [ {{entry}} ] }""");
        List<string> warnings = new();

        SkillCatalog catalog = SkillLoader.LoadSkills(_directory, warnings.Add);

        Assert.Empty(catalog.Skills);
        Assert.Single(warnings);
        Assert.Contains(expectedWarning, warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "stat": "Luck", "valuePerRank": 1 }""", "unknown modifier stat")]
    [InlineData("""{ "stat": "MoveSpeedPercent", "valuePerRank": -1 }""", "cannot reduce speed")]
    public void InvalidModifierSkipsTheWholeSkill(string modifier, string expectedWarning)
    {
        WriteSkillsFile($$"""
            {
              "skills": [
                {
                  "id": "Broken",
                  "nameKey": "n",
                  "descriptionKey": "d",
                  "classId": "Vanguard",
                  "kind": "Passive",
                  "maxRank": 1,
                  "modifiers": [ {{modifier}} ]
                }
              ]
            }
            """);
        List<string> warnings = new();

        SkillCatalog catalog = SkillLoader.LoadSkills(_directory, warnings.Add);

        Assert.Empty(catalog.Skills);
        Assert.Single(warnings);
        Assert.Contains(expectedWarning, warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void SkillWithoutModifiersIsAccepted()
    {
        WriteSkillsFile("""
            {
              "skills": [
                {
                  "id": "Utility",
                  "nameKey": "n",
                  "descriptionKey": "d",
                  "classId": "Stalker",
                  "kind": "Passive",
                  "maxRank": 1
                }
              ]
            }
            """);
        List<string> warnings = new();

        SkillCatalog catalog = SkillLoader.LoadSkills(_directory, warnings.Add);

        Assert.Single(catalog.Skills);
        Assert.Empty(catalog.Skills["Utility"].Modifiers);
        Assert.Empty(warnings);
    }

    [Fact]
    public void DuplicateIdKeepsTheFirstDefinition()
    {
        WriteSkillsFile("""
            {
              "skills": [
                { "id": "Stealth", "nameKey": "first", "descriptionKey": "d", "classId": "Stalker", "kind": "Passive", "maxRank": 1 },
                { "id": "stealth", "nameKey": "second", "descriptionKey": "d", "classId": "Stalker", "kind": "Passive", "maxRank": 9 }
              ]
            }
            """);
        List<string> warnings = new();

        SkillCatalog catalog = SkillLoader.LoadSkills(_directory, warnings.Add);

        Assert.Single(catalog.Skills);
        Assert.Equal("first", catalog.Skills["Stealth"].NameKey);
        Assert.Single(warnings);
        Assert.Contains("duplicate", warnings[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CaseInsensitiveEnumsAreParsed()
    {
        WriteSkillsFile("""
            {
              "skills": [
                {
                  "id": "Lowercase",
                  "nameKey": "n",
                  "descriptionKey": "d",
                  "classId": "Vanguard",
                  "kind": "active",
                  "maxRank": 1,
                  "activeAbilityId": "Bash",
                  "modifiers": [ { "stat": "maxhealth", "valuePerRank": 5 } ]
                }
              ]
            }
            """);

        SkillCatalog catalog = SkillLoader.LoadSkills(_directory);

        Assert.Equal(SkillKind.Active, catalog.Skills["Lowercase"].Kind);
        Assert.Equal(SkillStat.MaxHealth, catalog.Skills["Lowercase"].Modifiers[0].Stat);
    }

    [Fact]
    public void MissingLevelingBlockUsesDefaults()
    {
        WriteSkillsFile("""{ "skills": [] }""");

        LevelingDefinition leveling = SkillLoader.LoadSkills(_directory).Leveling;

        Assert.Equal(LevelingDefinition.Default.AttributePointsPerLevel, leveling.AttributePointsPerLevel);
        Assert.Equal(LevelingDefinition.Default.NextLevelXpMultiplier, leveling.NextLevelXpMultiplier);
    }

    [Fact]
    public void InvalidLevelingFieldsFallBackIndividually()
    {
        WriteSkillsFile("""
            {
              "leveling": {
                "attributePointsPerLevel": -1,
                "skillPointsPerLevel": -2,
                "healthPerLevel": -3,
                "staminaPerLevel": -4,
                "healthPerAttributePoint": -5,
                "staminaPerAttributePoint": -6,
                "staminaRegenPerEndurancePoint": -7,
                "nextLevelXpMultiplier": 0.5,
                "maxLevel": 0
              },
              "skills": []
            }
            """);
        List<string> warnings = new();

        LevelingDefinition leveling = SkillLoader.LoadSkills(_directory, warnings.Add).Leveling;

        Assert.Equal(LevelingDefinition.Default.AttributePointsPerLevel, leveling.AttributePointsPerLevel);
        Assert.Equal(LevelingDefinition.Default.SkillPointsPerLevel, leveling.SkillPointsPerLevel);
        Assert.Equal(LevelingDefinition.Default.HealthPerLevel, leveling.HealthPerLevel);
        Assert.Equal(LevelingDefinition.Default.StaminaPerLevel, leveling.StaminaPerLevel);
        Assert.Equal(LevelingDefinition.Default.HealthPerAttributePoint, leveling.HealthPerAttributePoint);
        Assert.Equal(LevelingDefinition.Default.StaminaPerAttributePoint, leveling.StaminaPerAttributePoint);
        Assert.Equal(LevelingDefinition.Default.StaminaRegenPerEndurancePoint, leveling.StaminaRegenPerEndurancePoint);
        Assert.Equal(LevelingDefinition.Default.NextLevelXpMultiplier, leveling.NextLevelXpMultiplier);
        Assert.Equal(LevelingDefinition.Default.MaxLevel, leveling.MaxLevel);
        Assert.Equal(9, warnings.Count);
    }

    [Fact]
    public void LevelingBlockOverridesDefaults()
    {
        WriteSkillsFile("""
            {
              "leveling": {
                "attributePointsPerLevel": 4,
                "skillPointsPerLevel": 2,
                "healthPerLevel": 12,
                "staminaPerLevel": 6,
                "healthPerAttributePoint": 9,
                "staminaPerAttributePoint": 7,
                "staminaRegenPerEndurancePoint": 0.25,
                "nextLevelXpMultiplier": 2,
                "maxLevel": 10,
                "healOnLevelUp": false
              },
              "skills": []
            }
            """);

        LevelingDefinition leveling = SkillLoader.LoadSkills(_directory).Leveling;

        Assert.Equal(4, leveling.AttributePointsPerLevel);
        Assert.Equal(2, leveling.SkillPointsPerLevel);
        Assert.Equal(12f, leveling.HealthPerLevel);
        Assert.Equal(6f, leveling.StaminaPerLevel);
        Assert.Equal(9f, leveling.HealthPerAttributePoint);
        Assert.Equal(7f, leveling.StaminaPerAttributePoint);
        Assert.Equal(0.25f, leveling.StaminaRegenPerEndurancePoint);
        Assert.Equal(2f, leveling.NextLevelXpMultiplier);
        Assert.Equal(10, leveling.MaxLevel);
        Assert.False(leveling.HealOnLevelUp);
    }

    [Fact]
    public void SkillCatalogRejectsNullArguments()
    {
        Dictionary<string, SkillDefinition> skills = new();

        Assert.Throws<ArgumentNullException>(() => new SkillCatalog(null!, LevelingDefinition.Default));
        Assert.Throws<ArgumentNullException>(() => new SkillCatalog(skills, null!));
    }

    private static void AssertShippedSkillKeysAreLocalized(SkillCatalog catalog, string directory, string language)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(directory, language + ".json")));

        foreach (SkillDefinition skill in catalog.Skills.Values)
        {
            Assert.True(document.RootElement.TryGetProperty(skill.NameKey, out _), $"Missing localization key '{skill.NameKey}' in {language}.json.");
            Assert.True(document.RootElement.TryGetProperty(skill.DescriptionKey, out _), $"Missing localization key '{skill.DescriptionKey}' in {language}.json.");
        }
    }

    private void WriteSkillsFile(string json)
    {
        File.WriteAllText(Path.Combine(_directory, SkillLoader.SkillsFileName), json);
    }
}
