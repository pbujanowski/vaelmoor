using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class ItemLoaderTests : IDisposable
{
    private readonly string _directory;

    public ItemLoaderTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-items-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void DefaultLoadReadsShippedItems()
    {
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();

        Assert.Equal(37, items.Count);
        Assert.False(items.ContainsKey("CorruptedIron"));
        Assert.True(items.ContainsKey("AbbeySeal"));
        Assert.True(items.ContainsKey("BrazierWick"));
        Assert.True(items.ContainsKey("CinderCenser"));
        Assert.True(items.ContainsKey("VoidIdol"));
        Assert.False(items.ContainsKey("BloodChalice"));
        Assert.True(items.ContainsKey("SwampHeart"));
        Assert.True(items.ContainsKey("MireheartRelic"));
        Assert.True(items.ContainsKey("RustyBlade"));
        Assert.True(items.ContainsKey("HunterLongbow"));
        Assert.True(items.ContainsKey("IronShield"));
        Assert.True(items.ContainsKey("Lantern"));
        Assert.True(items.ContainsKey("VanguardCuirass"));
        Assert.True(items.ContainsKey("HealingDraught"));
        Assert.True(items.ContainsKey("BeastHide"));
        Assert.True(items.ContainsKey("WatchmanHalberd"));
        Assert.True(items.ContainsKey("ShadowfangKris"));
        Assert.True(items.ContainsKey("BlessedRepeater"));
        Assert.True(items.ContainsKey("WardenChainmail"));
        Assert.True(items.ContainsKey("BogwalkerBoots"));
        Assert.True(items.ContainsKey("LanternOil"));
        Assert.True(items.ContainsKey("SedativeTincture"));
        Assert.True(items.ContainsKey("Whetstone"));
    }

    [Fact]
    public void ShippedItemsCoverEveryDropTableItem()
    {
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();
        IReadOnlyDictionary<string, RelicDefinition> relics = RelicLoader.LoadRelics();
        IReadOnlyDictionary<string, DropTableDefinition> tables = DropTableLoader.LoadDropTables();

        foreach (DropTableDefinition table in tables.Values)
        {
            foreach (DropEntry entry in table.Drops)
            {
                Assert.True(
                    items.ContainsKey(entry.ItemId) || relics.ContainsKey(entry.ItemId),
                    $"Drop table '{table.Id}' references unknown item or relic '{entry.ItemId}'.");
            }
        }
    }

    [Fact]
    public void ShippedWeaponFamiliesAreValid()
    {
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();

        Assert.Equal(WeaponType.Sword, items["RustyBlade"].WeaponType);
        Assert.Equal(WeaponType.Dagger, items["StalkerDagger"].WeaponType);
        Assert.Equal(WeaponType.Shield, items["IronShield"].WeaponType);
        Assert.Equal(WeaponType.Lantern, items["Lantern"].WeaponType);

        Assert.True(items["HunterLongbow"].IsTwoHanded);
        Assert.True(items["WitchHunterCrossbow"].IsTwoHanded);
        Assert.False(items["RustyBlade"].IsTwoHanded);
        Assert.False(items["IronShield"].IsTwoHanded);
    }

    [Fact]
    public void ShippedItemsHaveLocalizedNamesAndDescriptions()
    {
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, "Data", "Localization");

        AssertShippedItemKeysAreLocalized(items, localizationDirectory, "en");
        AssertShippedItemKeysAreLocalized(items, localizationDirectory, "pl");
    }

    [Fact]
    public void LookupIsCaseInsensitive()
    {
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();

        Assert.True(items.TryGetValue("rUsTyBlAdE", out ItemDefinition? rustyBlade));
        Assert.Equal("RustyBlade", rustyBlade.Id);
    }

    [Fact]
    public void LoadRejectsBlankDirectory()
    {
        Assert.Throws<ArgumentException>(() => ItemLoader.LoadItems(" "));
    }

    [Fact]
    public void MissingFileReturnsEmptyMapAndWarnsOnce()
    {
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items =
            ItemLoader.LoadItems(Path.Combine(_directory, "absent"), warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains(ItemLoader.ItemsFileName, warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidJsonReturnsEmptyMapAndWarns()
    {
        WriteItemsFile("{ not json");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains("invalid JSON", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void MissingItemsArrayReturnsEmptyMapAndWarns()
    {
        WriteItemsFile("{}");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains("'items'", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyItemsArrayLoadsWithoutWarnings()
    {
        WriteItemsFile("""{ "items": [] }""");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Empty(warnings);
    }

    [Fact]
    public void NullJsonRootReturnsEmptyMapAndWarns()
    {
        WriteItemsFile("null");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains("empty or null", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void NullItemEntryIsSkippedAndWarns()
    {
        WriteItemsFile(
            """
            {
              "items": [
                null,
                { "id": "Lantern", "nameKey": "item.lantern.name", "descriptionKey": "item.lantern.description", "type": "OffHand", "weaponType": "Lantern" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Single(items);
        Assert.Single(warnings);
        Assert.Contains("null item entry", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void MissingIdSkipsEntryAndWarns()
    {
        WriteItemsFile(
            """
            {
              "items": [
                { "nameKey": "item.lantern.name", "descriptionKey": "item.lantern.description", "type": "OffHand", "weaponType": "Lantern" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains("missing 'id'", warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nameKey")]
    [InlineData("descriptionKey")]
    public void MissingLocalizationKeySkipsItem(string missingField)
    {
        string nameKey = missingField == "nameKey" ? string.Empty : "\"nameKey\": \"item.test.name\",";
        string descriptionKey = missingField == "descriptionKey" ? string.Empty : "\"descriptionKey\": \"item.test.description\",";

        WriteItemsFile(
            $$"""
            {
              "items": [
                { "id": "Test", {{nameKey}} {{descriptionKey}} "type": "QuestItem" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains(missingField, warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownItemTypeSkipsItem()
    {
        WriteItemsFile(
            """
            {
              "items": [
                { "id": "Test", "nameKey": "item.test.name", "descriptionKey": "item.test.description", "type": "Relic" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains("unknown item type", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownWeaponTypeSkipsItem()
    {
        WriteItemsFile(
            """
            {
              "items": [
                { "id": "Test", "nameKey": "item.test.name", "descriptionKey": "item.test.description", "type": "Weapon", "weaponType": "Halberd" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains("unknown weapon type", warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Weapon", "Shield")]
    [InlineData("Weapon", "Lantern")]
    [InlineData("OffHand", "Sword")]
    [InlineData("Armor", "Sword")]
    [InlineData("QuestItem", "Bow")]
    public void WeaponTypeMustMatchTheItemType(string type, string weaponType)
    {
        WriteItemsFile(
            $$"""
            {
              "items": [
                { "id": "Test", "nameKey": "item.test.name", "descriptionKey": "item.test.description", "type": "{{type}}", "weaponType": "{{weaponType}}" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains("not valid for item type", warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1, 0, 0, 0, 0)]
    [InlineData(0, -1, 0, 0, 0)]
    [InlineData(0, 0, -1, 0, 0)]
    [InlineData(0, 0, 0, -1, 0)]
    [InlineData(0, 0, 0, 0, -1)]
    public void NegativeValuesSkipItem(float damage, float defense, float restoreHealth, float restoreStamina, float reduceDread)
    {
        WriteItemsFile(
            $$"""
            {
              "items": [
                {
                  "id": "Test",
                  "nameKey": "item.test.name",
                  "descriptionKey": "item.test.description",
                  "type": "Consumable",
                  "damage": {{damage}},
                  "defense": {{defense}},
                  "restoreHealth": {{restoreHealth}},
                  "restoreStamina": {{restoreStamina}},
                  "reduceDread": {{reduceDread}}
                }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains("cannot be negative", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ConsumableWithoutEffectIsSkipped()
    {
        WriteItemsFile(
            """
            {
              "items": [
                { "id": "Empty", "nameKey": "item.test.name", "descriptionKey": "item.test.description", "type": "Consumable" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains("at least one positive effect", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void NonConsumableWithEffectIsSkipped()
    {
        WriteItemsFile(
            """
            {
              "items": [
                { "id": "Sword", "nameKey": "item.test.name", "descriptionKey": "item.test.description", "type": "Weapon", "weaponType": "Sword", "restoreHealth": 10 }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Empty(items);
        Assert.Single(warnings);
        Assert.Contains("only consumables", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateIdKeepsFirstDefinitionAndWarns()
    {
        WriteItemsFile(
            """
            {
              "items": [
                { "id": "Lantern", "nameKey": "item.lantern.name", "descriptionKey": "item.lantern.description", "type": "OffHand", "weaponType": "Lantern", "defense": 1 },
                { "id": "Lantern", "nameKey": "item.other.name", "descriptionKey": "item.other.description", "type": "OffHand", "weaponType": "Lantern", "defense": 99 }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(_directory, warnings.Add);

        Assert.Single(items);
        Assert.Equal(1f, items["Lantern"].Defense);
        Assert.Single(warnings);
        Assert.Contains("duplicate item", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ValidDefinitionIsTrimmedAndKeepsEveryField()
    {
        WriteItemsFile(
            """
            {
              "items": [
                {
                  "id": "  TestSword  ",
                  "nameKey": "  item.testSword.name  ",
                  "descriptionKey": "  item.testSword.description  ",
                  "type": "weapon",
                  "weaponType": "sword",
                  "damage": 12.5,
                  "defense": 1.5,
                  "requiredClass": "  Vanguard  "
                }
              ]
            }
            """);

        ItemDefinition sword = Assert.Single(ItemLoader.LoadItems(_directory)).Value;

        Assert.Equal("TestSword", sword.Id);
        Assert.Equal("item.testSword.name", sword.NameKey);
        Assert.Equal("item.testSword.description", sword.DescriptionKey);
        Assert.Equal(ItemType.Weapon, sword.Type);
        Assert.Equal(WeaponType.Sword, sword.WeaponType);
        Assert.Equal(12.5f, sword.Damage);
        Assert.Equal(1.5f, sword.Defense);
        Assert.Equal("Vanguard", sword.RequiredClass);
        Assert.False(sword.IsTwoHanded);
    }

    [Fact]
    public void MissingRequiredClassMeansEveryClassMayEquip()
    {
        WriteItemsFile(
            """
            {
              "items": [
                { "id": "Lantern", "nameKey": "item.lantern.name", "descriptionKey": "item.lantern.description", "type": "OffHand", "weaponType": "Lantern" }
              ]
            }
            """);

        ItemDefinition lantern = Assert.Single(ItemLoader.LoadItems(_directory)).Value;

        Assert.Equal(string.Empty, lantern.RequiredClass);
    }

    [Fact]
    public void ConsumableKeepsEveryEffect()
    {
        WriteItemsFile(
            """
            {
              "items": [
                {
                  "id": "Elixir",
                  "nameKey": "item.elixir.name",
                  "descriptionKey": "item.elixir.description",
                  "type": "Consumable",
                  "restoreHealth": 30,
                  "restoreStamina": 20,
                  "reduceDread": 10
                }
              ]
            }
            """);

        ItemDefinition elixir = Assert.Single(ItemLoader.LoadItems(_directory)).Value;

        Assert.Equal(30f, elixir.RestoreHealth);
        Assert.Equal(20f, elixir.RestoreStamina);
        Assert.Equal(10f, elixir.ReduceDread);
    }

    private static void AssertShippedItemKeysAreLocalized(
        IReadOnlyDictionary<string, ItemDefinition> items,
        string localizationDirectory,
        string language)
    {
        List<string> warnings = new();
        LocalizationService localization = LocalizationService.Load(localizationDirectory, language, warnings.Add);

        foreach (ItemDefinition item in items.Values)
        {
            Assert.NotEqual(item.NameKey, localization.Get(item.NameKey));
            Assert.NotEqual(item.DescriptionKey, localization.Get(item.DescriptionKey));
        }

        Assert.Empty(warnings);
    }

    private void WriteItemsFile(string json)
    {
        File.WriteAllText(Path.Combine(_directory, ItemLoader.ItemsFileName), json);
    }
}
