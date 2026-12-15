using System.Text.Json;

using Microsoft.Xna.Framework;

using Vaelmoor.Services;
using Vaelmoor.Tests.Services;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests;

/// <summary>
/// Loads every shipped JSON data file with its real loader and asserts that no foreign key is broken (T5.4):
/// drop tables resolve to items, quest targets and rewards exist, zone biome tags and asset keys match, the asset
/// manifest is consistent and both localization catalogues carry exactly the same keys.
/// </summary>
public sealed class DataIntegrityTests
{
    private static readonly string _dataDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName);

    private static readonly string _localizationDirectory =
        Path.Combine(_dataDirectory, "Localization");

    private static readonly Lazy<ShippedData> _shipped = new(ShippedData.Load);

    private static ShippedData Data => _shipped.Value;

    [Fact]
    public void EveryShippedDataFileLoadsWithoutAWarning()
    {
        Assert.Empty(Data.Warnings);
        Assert.NotEmpty(Data.Classes);
        Assert.NotEmpty(Data.Enemies);
        Assert.NotEmpty(Data.Items);
        Assert.NotEmpty(Data.DropTables);
        Assert.NotEmpty(Data.Quests);
        Assert.NotEmpty(Data.Zones);
        Assert.NotEqual(0, Data.Manifest.Count);
    }

    [Fact]
    public void EveryEnemyDropTableResolves()
    {
        foreach (EnemyDefinition enemy in Data.Enemies.Values)
        {
            Assert.False(string.IsNullOrWhiteSpace(enemy.DropTableId), $"Enemy '{enemy.Id}' has no drop table.");
            Assert.True(
                Data.DropTables.ContainsKey(enemy.DropTableId),
                $"Enemy '{enemy.Id}' points at unknown drop table '{enemy.DropTableId}'.");
        }
    }

    [Fact]
    public void EveryDropEntryReferencesAValidItem()
    {
        foreach (DropTableDefinition table in Data.DropTables.Values)
        {
            foreach (DropEntry entry in table.Drops)
            {
                Assert.True(
                    Data.Items.ContainsKey(entry.ItemId),
                    $"Drop table '{table.Id}' points at unknown item '{entry.ItemId}'.");
            }
        }
    }

    [Fact]
    public void EveryDropTableIsUsedByAnEnemy()
    {
        foreach (string tableId in Data.DropTables.Keys)
        {
            bool used = false;

            foreach (EnemyDefinition enemy in Data.Enemies.Values)
            {
                if (string.Equals(enemy.DropTableId, tableId, StringComparison.OrdinalIgnoreCase))
                {
                    used = true;
                    break;
                }
            }

            Assert.True(used, $"Drop table '{tableId}' is never referenced by an enemy.");
        }
    }

    [Fact]
    public void EveryItemClassRestrictionResolves()
    {
        foreach (ItemDefinition item in Data.Items.Values)
        {
            if (string.IsNullOrWhiteSpace(item.RequiredClass))
            {
                continue;
            }

            Assert.True(
                Data.Classes.ContainsKey(item.RequiredClass),
                $"Item '{item.Id}' requires unknown class '{item.RequiredClass}'.");
        }
    }

    [Fact]
    public void EveryItemLocalizationKeyExistsInBothLanguages()
    {
        Dictionary<string, string> english = ReadLocalization("en");
        Dictionary<string, string> polish = ReadLocalization("pl");

        foreach (ItemDefinition item in Data.Items.Values)
        {
            AssertKeyExists(english, item.NameKey, $"item '{item.Id}' name");
            AssertKeyExists(polish, item.NameKey, $"item '{item.Id}' name");
            AssertKeyExists(english, item.DescriptionKey, $"item '{item.Id}' description");
            AssertKeyExists(polish, item.DescriptionKey, $"item '{item.Id}' description");
        }
    }

    [Fact]
    public void EveryClassWeaponAffinityIsAWeaponThatExists()
    {
        foreach (ClassDefinition definition in Data.Classes.Values)
        {
            foreach (string affinity in definition.WeaponAffinities)
            {
                Assert.True(
                    Enum.TryParse(affinity, ignoreCase: true, out WeaponType weaponType) && Enum.IsDefined(weaponType),
                    $"Class '{definition.Id}' has unknown weapon affinity '{affinity}'.");

                bool exists = false;

                foreach (ItemDefinition item in Data.Items.Values)
                {
                    if (item.WeaponType == weaponType)
                    {
                        exists = true;
                        break;
                    }
                }

                Assert.True(exists, $"Class '{definition.Id}' affinity '{affinity}' matches no item.");
            }
        }
    }

    [Fact]
    public void EveryQuestTitleAndDescriptionIsLocalized()
    {
        Dictionary<string, string> english = ReadLocalization("en");
        Dictionary<string, string> polish = ReadLocalization("pl");

        foreach (QuestDefinition quest in Data.Quests.Values)
        {
            AssertKeyExists(english, quest.TitleKey, $"quest '{quest.Id}' title");
            AssertKeyExists(polish, quest.TitleKey, $"quest '{quest.Id}' title");
            AssertKeyExists(english, quest.DescriptionKey, $"quest '{quest.Id}' description");
            AssertKeyExists(polish, quest.DescriptionKey, $"quest '{quest.Id}' description");
        }
    }

    [Fact]
    public void EveryQuestTargetExists()
    {
        foreach (QuestDefinition quest in Data.Quests.Values)
        {
            foreach (QuestObjectiveDefinition objective in quest.Objectives)
            {
                if (objective.Type == QuestObjectiveType.CollectItem)
                {
                    Assert.True(
                        Data.Items.ContainsKey(objective.TargetId),
                        $"Quest '{quest.Id}' collects unknown item '{objective.TargetId}'.");
                    continue;
                }

                if (objective.Type == QuestObjectiveType.KillEnemy)
                {
                    Assert.True(
                        Data.Enemies.ContainsKey(objective.TargetId),
                        $"Quest '{quest.Id}' hunts unknown enemy '{objective.TargetId}'.");
                    continue;
                }

                Assert.True(
                    Enum.TryParse(objective.TargetId, ignoreCase: true, out EnemyArchetype archetype)
                    && Enum.IsDefined(archetype),
                    $"Quest '{quest.Id}' hunts unknown archetype '{objective.TargetId}'.");

                bool spawned = false;

                foreach (EnemyDefinition enemy in Data.Enemies.Values)
                {
                    if (enemy.Archetype == archetype)
                    {
                        spawned = true;
                        break;
                    }
                }

                Assert.True(spawned, $"Quest '{quest.Id}' hunts archetype '{archetype}', which no enemy uses.");
            }
        }
    }

    [Fact]
    public void EveryQuestRewardItemExists()
    {
        foreach (QuestDefinition quest in Data.Quests.Values)
        {
            foreach (string itemId in quest.Rewards.ItemIds)
            {
                Assert.True(
                    Data.Items.ContainsKey(itemId),
                    $"Quest '{quest.Id}' rewards unknown item '{itemId}'.");
            }
        }
    }

    [Fact]
    public void EveryEnemyHasABiomeTagThatAZoneUses()
    {
        foreach (EnemyDefinition enemy in Data.Enemies.Values)
        {
            Assert.NotEmpty(enemy.BiomeTags);
            bool used = false;

            foreach (string tag in enemy.BiomeTags)
            {
                foreach (ZoneDefinition zone in Data.Zones.Values)
                {
                    for (int i = 0; i < zone.BiomeTags.Count; i++)
                    {
                        if (string.Equals(zone.BiomeTags[i], tag, StringComparison.OrdinalIgnoreCase))
                        {
                            used = true;
                            break;
                        }
                    }

                    if (used)
                    {
                        break;
                    }
                }

                if (used)
                {
                    break;
                }
            }

            Assert.True(used, $"Enemy '{enemy.Id}' has no biome tag that any zone uses.");
        }
    }

    [Fact]
    public void EveryZoneAssetKeyResolvesInTheManifest()
    {
        foreach (ZoneDefinition zone in Data.Zones.Values)
        {
            AssertManifestKey(zone.GroundTextureKey, $"zone '{zone.Id}' ground texture");
            AssertManifestKey(zone.WallTextureKey, $"zone '{zone.Id}' wall texture");
            AssertManifestKey(zone.AmbientAudioKey, $"zone '{zone.Id}' ambience");
        }
    }

    [Fact]
    public void EveryEnemySpriteKeyResolvesInTheManifest()
    {
        foreach (EnemyDefinition enemy in Data.Enemies.Values)
        {
            AssertManifestKey(DataLoader.GetEnemyTextureKey(enemy.Id), $"enemy '{enemy.Id}' sprite");
        }
    }

    [Fact]
    public void EveryZoneEnemyWeightHasAMatchingEnemy()
    {
        foreach (ZoneDefinition zone in Data.Zones.Values)
        {
            foreach (KeyValuePair<EnemyArchetype, int> weight in zone.EnemyWeights)
            {
                if (weight.Value <= 0)
                {
                    continue;
                }

                bool matches = false;

                foreach (EnemyDefinition enemy in Data.Enemies.Values)
                {
                    if (enemy.Archetype != weight.Key)
                    {
                        continue;
                    }

                    for (int i = 0; i < enemy.BiomeTags.Count; i++)
                    {
                        for (int j = 0; j < zone.BiomeTags.Count; j++)
                        {
                            if (string.Equals(enemy.BiomeTags[i], zone.BiomeTags[j], StringComparison.OrdinalIgnoreCase))
                            {
                                matches = true;
                                break;
                            }
                        }

                        if (matches)
                        {
                            break;
                        }
                    }

                    if (matches)
                    {
                        break;
                    }
                }

                Assert.True(matches, $"Zone '{zone.Id}' weights archetype '{weight.Key}' but no enemy can spawn there.");
            }
        }
    }

    [Fact]
    public void EveryManifestEntryHasASupportedKindAndAPath()
    {
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);

        foreach (AssetEntry entry in Data.Manifest.Entries)
        {
            Assert.NotEqual(AssetKind.Unknown, entry.Kind);
            Assert.False(string.IsNullOrWhiteSpace(entry.Path));
            Assert.True(paths.Add(entry.Path), $"Asset path '{entry.Path}' is used by more than one key.");
        }
    }

    [Fact]
    public void BothLocalizationCataloguesCarryTheSameKeys()
    {
        Dictionary<string, string> english = ReadLocalization("en");
        Dictionary<string, string> polish = ReadLocalization("pl");

        foreach (string key in english.Keys)
        {
            Assert.True(polish.ContainsKey(key), $"Localization key '{key}' is missing from 'pl'.");
        }

        foreach (string key in polish.Keys)
        {
            Assert.True(english.ContainsKey(key), $"Localization key '{key}' is missing from 'en'.");
        }

        Assert.Equal(english.Count, polish.Count);
    }

    [Fact]
    public void EveryCombatTextTagIsLocalizedAndRenderable()
    {
        Dictionary<string, string> english = ReadLocalization("en");
        Dictionary<string, string> polish = ReadLocalization("pl");

        foreach (FloatingTextKind kind in Enum.GetValues<FloatingTextKind>())
        {
            string key = FloatingTextSystem.GetLocalizationKey(kind);

            if (kind == FloatingTextKind.Damage)
            {
                Assert.Equal(string.Empty, key);
                continue;
            }

            Assert.False(string.IsNullOrWhiteSpace(key), $"Tag '{kind}' has no localization key.");
            Assert.True(english.ContainsKey(key), $"Localization key '{key}' is missing from 'en'.");
            Assert.True(polish.ContainsKey(key), $"Localization key '{key}' is missing from 'pl'.");

            foreach (Dictionary<string, string> catalogue in new[] { english, polish })
            {
                string text = catalogue[key];
                Assert.False(string.IsNullOrWhiteSpace(text), $"Combat tag '{key}' is empty.");

                for (int i = 0; i < text.Length; i++)
                {
                    Assert.True(
                        FloatingTextSystem.CanRender(text[i]),
                        $"Combat tag '{key}' uses '{text[i]}', which the popup font cannot draw.");
                }
            }
        }
    }

    [Fact]
    public void EveryLocalizedValueIsNotEmpty()
    {
        foreach (string language in new[] { "en", "pl" })
        {
            Dictionary<string, string> strings = ReadLocalization(language);

            foreach (KeyValuePair<string, string> pair in strings)
            {
                Assert.False(
                    string.IsNullOrWhiteSpace(pair.Value),
                    $"Localization key '{pair.Key}' is empty in '{language}'.");
            }
        }
    }

    [Fact]
    public void EveryZoneMapHasItsAuthoredPixelGrid()
    {
        foreach (ZoneDefinition zone in Data.Zones.Values)
        {
            (int expectedWidth, int expectedHeight) = zone.Id switch
            {
                "VaelmoorCamp" => (20, 16),
                "CursedWoods" => (40, 25),
                "AshSwamp" => (35, 30),
                _ => throw new InvalidOperationException($"Zone '{zone.Id}' has no expected map grid."),
            };

            string path = ResolveMapPath(zone.MapPath);
            Assert.True(File.Exists(path), $"Zone map is missing: {path}");

            _ = PngMapReader.Read(path, out int width, out int height);

            Assert.Equal(expectedWidth, width);
            Assert.Equal(expectedHeight, height);
        }
    }

    [Fact]
    public void EveryZoneEntryPointLandsOnWalkableFloor()
    {
        foreach (ZoneDefinition zone in Data.Zones.Values)
        {
            ZoneMapLayout layout = LoadLayout(zone);

            foreach (KeyValuePair<string, Point> entry in zone.EntryPoints)
            {
                int x = entry.Value.X;
                int y = entry.Value.Y;

                Assert.True(
                    layout.Contains(x, y),
                    $"Zone '{zone.Id}' entry '{entry.Key}' ({x}, {y}) is outside the map.");
                Assert.True(
                    layout.IsWalkable(x, y),
                    $"Zone '{zone.Id}' entry '{entry.Key}' ({x}, {y}) is {layout.GetTile(x, y)}, not floor.");
            }
        }
    }

    [Fact]
    public void EveryZonePortalNpcAndCampfireStandsOnFloor()
    {
        foreach (ZoneDefinition zone in Data.Zones.Values)
        {
            ZoneMapLayout layout = LoadLayout(zone);

            foreach (ZonePortalDefinition portal in zone.Portals)
            {
                AssertFloor(layout, zone.Id, $"portal to '{portal.TargetZoneId}'", portal.TileX, portal.TileY);
            }

            foreach (ZoneNpcDefinition npc in zone.Npcs)
            {
                AssertFloor(layout, zone.Id, $"NPC '{npc.NpcId}'", npc.TileX, npc.TileY);
            }

            foreach (ZoneCampfireDefinition campfire in zone.Campfires)
            {
                AssertFloor(layout, zone.Id, $"campfire '{campfire.CampfireId}'", campfire.TileX, campfire.TileY);
            }
        }
    }

    [Fact]
    public void EveryZonePortalMatchesExactlyOneCyanPixel()
    {
        foreach (ZoneDefinition zone in Data.Zones.Values)
        {
            ZoneMapLayout layout = LoadLayout(zone);

            Assert.Equal(zone.Portals.Count, layout.CountSpawns(ZoneSpawnKind.Portal));

            foreach (ZonePortalDefinition portal in zone.Portals)
            {
                bool found = false;
                ReadOnlySpan<ZoneSpawnPoint> spawns = layout.Spawns;

                for (int i = 0; i < spawns.Length; i++)
                {
                    if (spawns[i].Kind == ZoneSpawnKind.Portal
                        && spawns[i].PixelX == portal.TileX
                        && spawns[i].PixelY == portal.TileY)
                    {
                        found = true;
                        break;
                    }
                }

                Assert.True(
                    found,
                    $"Zone '{zone.Id}' portal at ({portal.TileX}, {portal.TileY}) has no cyan pixel.");
            }
        }
    }

    [Fact]
    public void HostileZonesHaveEnemySpawnsAndSafeZonesHaveNone()
    {
        foreach (ZoneDefinition zone in Data.Zones.Values)
        {
            int enemies = LoadLayout(zone).CountSpawns(ZoneSpawnKind.Enemy);

            if (zone.IsSafe)
            {
                Assert.Equal(0, enemies);
                continue;
            }

            Assert.True(enemies >= 6, $"Hostile zone '{zone.Id}' only has {enemies} enemy spawns.");
        }
    }

    [Fact]
    public void TheEndgameSwampHasNoCampfireCheckpoint()
    {
        Assert.Empty(Data.Zones["AshSwamp"].Campfires);
        Assert.NotEmpty(Data.Zones["VaelmoorCamp"].Campfires);
        Assert.NotEmpty(Data.Zones["CursedWoods"].Campfires);
    }

    private static ZoneMapLayout LoadLayout(ZoneDefinition zone)
    {
        string path = ResolveMapPath(zone.MapPath);
        Assert.True(File.Exists(path), $"Zone map is missing: {path}");

        Color[] pixels = PngMapReader.Read(path, out int width, out int height);
        return ZoneLoaderService.ParseLayout(pixels, width, height);
    }

    private static string ResolveMapPath(string mapPath)
    {
        string direct = Path.Combine(AppContext.BaseDirectory, mapPath);

        if (File.Exists(direct))
        {
            return direct;
        }

        return Path.Combine(
            AppContext.BaseDirectory,
            AssetManager.ContentFolderName,
            AssetManifest.RawContentFolderName,
            mapPath);
    }

    private static void AssertFloor(ZoneMapLayout layout, string zoneId, string owner, int x, int y)
    {
        Assert.True(layout.Contains(x, y), $"Zone '{zoneId}' {owner} ({x}, {y}) is outside the map.");
        Assert.True(
            layout.IsWalkable(x, y),
            $"Zone '{zoneId}' {owner} ({x}, {y}) is {layout.GetTile(x, y)}, not floor.");
    }

    private static void AssertManifestKey(string key, string owner)
    {
        Assert.True(Data.Manifest.TryGet(key, out _), $"{owner} key '{key}' is missing from the manifest.");
    }

    private static void AssertKeyExists(Dictionary<string, string> strings, string key, string owner)
    {
        Assert.False(string.IsNullOrWhiteSpace(key), $"{owner} has no localization key.");

        foreach (string language in new[] { "en", "pl" })
        {
            Dictionary<string, string> catalogue = language == "en" ? strings : ReadLocalization(language);

            Assert.True(catalogue.ContainsKey(key), $"{owner} key '{key}' is missing from '{language}'.");
        }
    }

    private static Dictionary<string, string> ReadLocalization(string language)
    {
        string path = Path.Combine(_localizationDirectory, language + ".json");
        string json = File.ReadAllText(path);
        Dictionary<string, string>? strings = JsonSerializer.Deserialize<Dictionary<string, string>>(json);

        Assert.NotNull(strings);
        return strings;
    }

    private sealed class ShippedData
    {
        public required IReadOnlyDictionary<string, ClassDefinition> Classes { get; init; }

        public required IReadOnlyDictionary<string, EnemyDefinition> Enemies { get; init; }

        public required IReadOnlyDictionary<string, ItemDefinition> Items { get; init; }

        public required IReadOnlyDictionary<string, DropTableDefinition> DropTables { get; init; }

        public required IReadOnlyDictionary<string, QuestDefinition> Quests { get; init; }

        public required IReadOnlyDictionary<string, ZoneDefinition> Zones { get; init; }

        public required AssetManifest Manifest { get; init; }

        public required List<string> Warnings { get; init; }

        public static ShippedData Load()
        {
            List<string> warnings = new();

            return new ShippedData
            {
                Classes = DataLoader.LoadClasses(warnings.Add),
                Enemies = DataLoader.LoadEnemies(warnings.Add),
                Items = ItemLoader.LoadItems(warnings.Add),
                DropTables = DropTableLoader.LoadDropTables(warnings.Add),
                Quests = QuestLoader.LoadQuests(warnings.Add),
                Zones = ZoneLoaderService.LoadZones(warnings.Add),
                Manifest = AssetManifest.LoadFromDirectory(
                    Path.Combine(_dataDirectory, AssetManifest.AssetsFolderName),
                    warnings.Add),
                Warnings = warnings,
            };
        }
    }
}
