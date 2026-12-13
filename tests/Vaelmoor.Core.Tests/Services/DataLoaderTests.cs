using Vaelmoor.Components;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Core.Tests.Services;

public sealed class DataLoaderTests : IDisposable
{
    private readonly string _directory;

    public DataLoaderTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void DefaultLoadReadsShippedClasses()
    {
        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses();

        Assert.Equal(3, classes.Count);
        Assert.True(classes.ContainsKey("Vanguard"));
        Assert.True(classes.ContainsKey("Stalker"));
        Assert.True(classes.ContainsKey("WitchHunter"));
    }

    [Fact]
    public void ShippedClassesHaveRigidIdentitiesAndDefensiveStyles()
    {
        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses();

        ClassDefinition vanguard = classes["Vanguard"];
        ClassDefinition stalker = classes["Stalker"];
        ClassDefinition witchHunter = classes["WitchHunter"];

        Assert.Equal(DefensiveStyle.ParryBlock, vanguard.DefensiveStyle);
        Assert.Equal(DefensiveStyle.Shadowstep, stalker.DefensiveStyle);
        Assert.Equal(DefensiveStyle.SnapShotDodge, witchHunter.DefensiveStyle);

        Assert.True(vanguard.Strength > vanguard.Dexterity);
        Assert.True(vanguard.Vitality > stalker.Vitality);
        Assert.True(stalker.Dexterity > stalker.Strength);

        int witchHunterAttributeGap = Math.Abs(witchHunter.Strength - witchHunter.Dexterity);
        Assert.InRange(witchHunterAttributeGap, 0, 3);

        Assert.Contains("Sword", vanguard.WeaponAffinities);
        Assert.Contains("Shield", vanguard.WeaponAffinities);
        Assert.Contains("Dagger", stalker.WeaponAffinities);
        Assert.Contains("Bow", witchHunter.WeaponAffinities);
        Assert.Contains("Crossbow", witchHunter.WeaponAffinities);
    }

    [Fact]
    public void LookupIsCaseInsensitive()
    {
        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses();

        Assert.True(classes.TryGetValue("vAnGuArD", out ClassDefinition? vanguard));
        Assert.Equal("Vanguard", vanguard.Id);
    }

    [Fact]
    public void CreateStatsAppliesDefinitionAndStartsWithFullPools()
    {
        ClassDefinition definition = DataLoader.LoadClasses()["Stalker"];

        StatsComponent stats = DataLoader.CreateStats(definition);

        Assert.Equal("Stalker", stats.ClassId);
        Assert.Equal(DefensiveStyle.Shadowstep, stats.DefensiveStyle);
        Assert.Equal(1, stats.Level);
        Assert.Equal(0, stats.CurrentXP);
        Assert.Equal(definition.NextLevelXP, stats.NextLevelXP);
        Assert.Equal(definition.Strength, stats.Strength);
        Assert.Equal(definition.Dexterity, stats.Dexterity);
        Assert.Equal(definition.Vitality, stats.Vitality);
        Assert.Equal(definition.Endurance, stats.Endurance);
        Assert.Equal(definition.MaxHealth, stats.MaxHealth);
        Assert.Equal(definition.MaxHealth, stats.CurrentHealth);
        Assert.Equal(definition.MaxStamina, stats.MaxStamina);
        Assert.Equal(definition.MaxStamina, stats.CurrentStamina);
        Assert.Equal(definition.StaminaRegenRate, stats.StaminaRegenRate);
        Assert.Equal(0f, stats.CurrentDread);
    }

    [Fact]
    public void CreateStatsRejectsNullDefinition()
    {
        Assert.Throws<ArgumentNullException>(() => DataLoader.CreateStats(null!));
    }

    [Fact]
    public void LoadRejectsBlankDirectory()
    {
        Assert.Throws<ArgumentException>(() => DataLoader.LoadClasses(" "));
    }

    [Fact]
    public void MissingFileReturnsEmptyMapAndWarnsOnce()
    {
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes =
            DataLoader.LoadClasses(Path.Combine(_directory, "absent"), warnings.Add);

        Assert.Empty(classes);
        Assert.Single(warnings);
        Assert.Contains(DataLoader.ClassesFileName, warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidJsonReturnsEmptyMapAndWarns()
    {
        WriteClassesFile("{ not json");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Empty(classes);
        Assert.Single(warnings);
        Assert.Contains("invalid JSON", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void MissingClassesArrayReturnsEmptyMapAndWarns()
    {
        WriteClassesFile("{}");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Empty(classes);
        Assert.Single(warnings);
        Assert.Contains("'classes'", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyClassesArrayLoadsWithoutWarnings()
    {
        WriteClassesFile("""{ "classes": [] }""");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Empty(classes);
        Assert.Empty(warnings);
    }

    [Fact]
    public void UnknownDefensiveStyleSkipsOnlyThatClass()
    {
        WriteClassesFile(
            """
            {
              "classes": [
                { "id": "Broken", "defensiveStyle": "Moonwalk", "maxHealth": 100, "maxStamina": 100, "nextLevelXP": 100 },
                { "id": "Vanguard", "defensiveStyle": "ParryBlock", "maxHealth": 100, "maxStamina": 100, "nextLevelXP": 100 }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Single(classes);
        Assert.True(classes.ContainsKey("Vanguard"));
        Assert.Single(warnings);
        Assert.Contains("Moonwalk", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void MissingIdSkipsEntryAndWarns()
    {
        WriteClassesFile(
            """
            {
              "classes": [
                { "defensiveStyle": "ParryBlock", "maxHealth": 100, "maxStamina": 100, "nextLevelXP": 100 }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Empty(classes);
        Assert.Single(warnings);
        Assert.Contains("missing 'id'", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void WhitespaceOnlyIdSkipsEntryAndWarns()
    {
        WriteClassesFile(
            """
            {
              "classes": [
                { "id": "   ", "defensiveStyle": "ParryBlock", "maxHealth": 100, "maxStamina": 100, "nextLevelXP": 100 }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Empty(classes);
        Assert.Single(warnings);
        Assert.Contains("missing 'id'", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void NonArrayClassesValueIsTreatedAsInvalidJson()
    {
        WriteClassesFile("""{ "classes": 42 }""");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Empty(classes);
        Assert.Single(warnings);
        Assert.Contains("invalid JSON", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void NullJsonRootReturnsEmptyMapAndWarns()
    {
        WriteClassesFile("null");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Empty(classes);
        Assert.Single(warnings);
        Assert.Contains("empty or null", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void NullClassEntryIsSkippedAndWarns()
    {
        WriteClassesFile(
            """
            {
              "classes": [
                null,
                { "id": "Vanguard", "defensiveStyle": "ParryBlock", "maxHealth": 100, "maxStamina": 100, "nextLevelXP": 100 }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Single(classes);
        Assert.Single(warnings);
        Assert.Contains("null class entry", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateIdKeepsFirstDefinitionAndWarns()
    {
        WriteClassesFile(
            """
            {
              "classes": [
                { "id": "Vanguard", "defensiveStyle": "ParryBlock", "strength": 10, "maxHealth": 100, "maxStamina": 100, "nextLevelXP": 100 },
                { "id": "Vanguard", "defensiveStyle": "Shadowstep", "strength": 99, "maxHealth": 100, "maxStamina": 100, "nextLevelXP": 100 }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Single(classes);
        Assert.Equal(10, classes["Vanguard"].Strength);
        Assert.Equal(DefensiveStyle.ParryBlock, classes["Vanguard"].DefensiveStyle);
        Assert.Single(warnings);
        Assert.Contains("duplicate class", warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 100, 10, 100)]
    [InlineData(100, 0, 10, 100)]
    [InlineData(100, 100, -1, 100)]
    [InlineData(100, 100, 10, 0)]
    public void InvalidRuntimeValuesSkipClass(float maxHealth, float maxStamina, float staminaRegenRate, int nextLevelXP)
    {
        WriteClassesFile(
            $$"""
            {
              "classes": [
                {
                  "id": "Broken",
                  "defensiveStyle": "ParryBlock",
                  "maxHealth": {{maxHealth}},
                  "maxStamina": {{maxStamina}},
                  "staminaRegenRate": {{staminaRegenRate}},
                  "nextLevelXP": {{nextLevelXP}}
                }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        Assert.Empty(classes);
        Assert.Single(warnings);
        Assert.Contains("Skipping class 'Broken'", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ValidDefinitionIsTrimmedAndCopiesWeaponAffinities()
    {
        WriteClassesFile(
            """
            {
              "classes": [
                {
                  "id": "  Stalker  ",
                  "defensiveStyle": "shadowstep",
                  "weaponAffinities": [ "Dagger" ],
                  "strength": 9,
                  "dexterity": 17,
                  "vitality": 10,
                  "endurance": 14,
                  "maxHealth": 110,
                  "maxStamina": 130,
                  "staminaRegenRate": 24,
                  "nextLevelXP": 100
                }
              ]
            }
            """);

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory);

        ClassDefinition stalker = Assert.Single(classes).Value;
        Assert.Equal("Stalker", stalker.Id);
        Assert.Equal(DefensiveStyle.Shadowstep, stalker.DefensiveStyle);
        Assert.Equal("Dagger", Assert.Single(stalker.WeaponAffinities));
        Assert.Equal(9, stalker.Strength);
        Assert.Equal(17, stalker.Dexterity);
        Assert.Equal(110f, stalker.MaxHealth);
        Assert.Equal(130f, stalker.MaxStamina);
        Assert.Equal(24f, stalker.StaminaRegenRate);
        Assert.Equal(100, stalker.NextLevelXP);
    }

    [Fact]
    public void ZeroStaminaRegenIsAccepted()
    {
        WriteClassesFile(
            """
            {
              "classes": [
                {
                  "id": "Focused",
                  "defensiveStyle": "ParryBlock",
                  "maxHealth": 100,
                  "maxStamina": 100,
                  "staminaRegenRate": 0,
                  "nextLevelXP": 100
                }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ClassDefinition> classes = DataLoader.LoadClasses(_directory, warnings.Add);

        ClassDefinition focused = Assert.Single(classes).Value;
        Assert.Equal(0f, focused.StaminaRegenRate);
        Assert.Empty(warnings);
    }

    [Fact]
    public void MissingWeaponAffinitiesBecomesEmptyList()
    {
        WriteClassesFile(
            """
            {
              "classes": [
                { "id": "Vanguard", "defensiveStyle": "ParryBlock", "maxHealth": 100, "maxStamina": 100, "nextLevelXP": 100 }
              ]
            }
            """);

        ClassDefinition vanguard = DataLoader.LoadClasses(_directory)["Vanguard"];

        Assert.Empty(vanguard.WeaponAffinities);
    }

    private void WriteClassesFile(string json)
    {
        File.WriteAllText(Path.Combine(_directory, DataLoader.ClassesFileName), json);
    }
}
