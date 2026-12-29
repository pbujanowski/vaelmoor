using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class ZoneLoaderServiceTests : IDisposable
{
    private static readonly string[] _expectedForestTags = { "Forest", "Ruins" };
    private static readonly string[] _expectedMireTags = { "Mire" };
    private static readonly string[] _expectedForestCandidates = { "BanditArcher", "CultistAcolyte", "CursedStag", "DeserterBandit", "DireWolf" };

    private readonly string _directory;

    public ZoneLoaderServiceTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-zones-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void ShippedZonesDefineTheThreeCoreZones()
    {
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();

        Assert.Equal(7, zones.Count);
        Assert.Equal(ZoneKind.Safe, zones["VaelmoorCamp"].Kind);
        Assert.Equal(ZoneKind.Dark, zones["CursedWoods"].Kind);
        Assert.Equal(ZoneKind.Dark, zones["AshSwamp"].Kind);
        Assert.Equal(ZoneKind.Dark, zones["SunkenCatacombs"].Kind);
        Assert.Equal(ZoneKind.Dark, zones["CharredAbbey"].Kind);
        Assert.Equal(ZoneKind.Dark, zones["BlackmireBastion"].Kind);
        Assert.Equal("VoidShepherd", zones["BlackmireBastion"].BossEnemyId);

        foreach (ZoneDefinition zone in zones.Values)
        {
            Assert.EndsWith(".png", zone.MapPath, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.IsNullOrWhiteSpace(zone.GroundTextureKey));
            Assert.False(string.IsNullOrWhiteSpace(zone.WallTextureKey));
            Assert.False(string.IsNullOrWhiteSpace(zone.AmbientAudioKey));
            Assert.NotEmpty(zone.BiomeTags);
        }

        Assert.Equal("wall_camp", zones["VaelmoorCamp"].WallTextureKey);
        Assert.Equal("wall_woods", zones["CursedWoods"].WallTextureKey);
        Assert.Equal("wall_swamp", zones["AshSwamp"].WallTextureKey);
        Assert.Equal("wall_swamp", zones["SunkenCatacombs"].WallTextureKey);

        Assert.Empty(zones["VaelmoorCamp"].EnemyWeights);
        Assert.True(zones["CursedWoods"].EnemyWeights[EnemyArchetype.Beast] > 0);
        Assert.True(zones["AshSwamp"].EnemyWeights[EnemyArchetype.Monster] > 0);
    }

    [Fact]
    public void ShippedZoneMapsExistInTheOutputDirectory()
    {
        foreach (ZoneDefinition zone in ZoneLoaderService.LoadZones().Values)
        {
            string mapPath = Path.Combine(AppContext.BaseDirectory, zone.MapPath);

            if (!File.Exists(mapPath))
            {
                mapPath = Path.Combine(
                    AppContext.BaseDirectory,
                    AssetManager.ContentFolderName,
                    AssetManifest.RawContentFolderName,
                    zone.MapPath);
            }

            Assert.True(File.Exists(mapPath), $"Zone map is missing: {mapPath}");
        }
    }

    [Fact]
    public void ShippedZoneMapsLiveInTheRawContentFolderOnly()
    {
        foreach (ZoneDefinition zone in ZoneLoaderService.LoadZones().Values)
        {
            string rawPath = Path.Combine(
                AppContext.BaseDirectory,
                AssetManager.ContentFolderName,
                AssetManifest.RawContentFolderName,
                zone.MapPath);

            Assert.True(File.Exists(rawPath), $"Zone map '{zone.MapPath}' is missing from Content/Raw.");

            string legacyPath = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, zone.MapPath);

            Assert.False(
                File.Exists(legacyPath),
                $"Zone map '{zone.MapPath}' is duplicated under Data; T6.2 keeps the authored maps in Content/Raw only.");
        }
    }

    [Fact]
    public void LookupIsCaseInsensitive()
    {
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();

        Assert.True(zones.TryGetValue("cursedwoods", out ZoneDefinition? woods));
        Assert.Equal("CursedWoods", woods.Id);
    }

    [Fact]
    public void LoadRejectsBlankDirectory()
    {
        Assert.Throws<ArgumentException>(() => ZoneLoaderService.LoadZones(" "));
    }

    [Fact]
    public void MissingFileReturnsEmptyMapAndWarns()
    {
        List<string> warnings = new();

        IReadOnlyDictionary<string, ZoneDefinition> zones =
            ZoneLoaderService.LoadZones(Path.Combine(_directory, "absent"), warnings.Add);

        Assert.Empty(zones);
        Assert.Single(warnings);
        Assert.Contains(ZoneLoaderService.ZonesFileName, warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidJsonReturnsEmptyMapAndWarns()
    {
        WriteZonesFile("{ not json");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones(_directory, warnings.Add);

        Assert.Empty(zones);
        Assert.Single(warnings);
        Assert.Contains("invalid JSON", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void MissingZonesArrayReturnsEmptyMapAndWarns()
    {
        WriteZonesFile("{}");
        List<string> warnings = new();

        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones(_directory, warnings.Add);

        Assert.Empty(zones);
        Assert.Single(warnings);
        Assert.Contains("'zones'", warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"id\": \"\"", "missing 'id'")]
    [InlineData("\"kind\": \"Twilight\"", "unknown kind")]
    [InlineData("\"mapPath\": \"\"", "missing 'mapPath'")]
    [InlineData("\"groundTextureKey\": \"\"", "'groundTextureKey'")]
    [InlineData("\"wallTextureKey\": \"\"", "'groundTextureKey'")]
    [InlineData("\"ambientAudioKey\": \"\"", "missing 'ambientAudioKey'")]
    [InlineData("\"enemyWeights\": { \"Moonwalk\": 1 }", "unknown enemy archetype")]
    [InlineData("\"enemyWeights\": { \"Beast\": -1 }", "cannot be negative")]
    public void InvalidEntryIsSkippedAndWarns(string overrideProperty, string expectedWarning)
    {
        WriteZonesFile(
            $$"""
            {
              "zones": [
                {
                  "id": "CursedWoods",
                  "kind": "Dark",
                  "mapPath": "Data/Maps/cursed_woods.png",
                  "groundTextureKey": "zone/woods/ground",
                  "wallTextureKey": "world/wall",
                  "ambientAudioKey": "ambient/woods",
                  "biomeTags": [ "Forest" ],
                  "enemyWeights": { "Beast": 3 },
                  {{overrideProperty}}
                }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones(_directory, warnings.Add);

        Assert.Empty(zones);
        Assert.Single(warnings);
        Assert.Contains(expectedWarning, warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ValidZoneIsTrimmedAndCopiesTagsAndWeights()
    {
        WriteZonesFile(
            """
            {
              "zones": [
                {
                  "id": "  CursedWoods  ",
                  "kind": "dark",
                  "mapPath": "  Data/Maps/cursed_woods.png  ",
                  "groundTextureKey": "  zone/woods/ground  ",
                  "wallTextureKey": "  world/wall  ",
                  "ambientAudioKey": "  ambient/woods  ",
                  "biomeTags": [ "Forest", "Ruins" ],
                  "enemyWeights": { "beast": 3, "Human": 2, "Monster": 0 }
                }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones(_directory, warnings.Add);
        ZoneDefinition zone = Assert.Single(zones).Value;

        Assert.Equal("CursedWoods", zone.Id);
        Assert.Equal(ZoneKind.Dark, zone.Kind);
        Assert.Equal("Data/Maps/cursed_woods.png", zone.MapPath);
        Assert.Equal("zone/woods/ground", zone.GroundTextureKey);
        Assert.Equal("world/wall", zone.WallTextureKey);
        Assert.Equal("ambient/woods", zone.AmbientAudioKey);
        Assert.Equal(_expectedForestTags, zone.BiomeTags);
        Assert.Equal(3, zone.EnemyWeights[EnemyArchetype.Beast]);
        Assert.Equal(2, zone.EnemyWeights[EnemyArchetype.Human]);
        Assert.Equal(0, zone.EnemyWeights[EnemyArchetype.Monster]);
        Assert.Empty(warnings);
    }

    [Fact]
    public void DuplicateIdKeepsFirstZoneAndWarns()
    {
        WriteZonesFile(
            """
            {
              "zones": [
                { "id": "Camp", "kind": "Safe", "mapPath": "a.png", "groundTextureKey": "g", "wallTextureKey": "w", "ambientAudioKey": "a" },
                { "id": "camp", "kind": "Dark", "mapPath": "b.png", "groundTextureKey": "g", "wallTextureKey": "w", "ambientAudioKey": "a" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones(_directory, warnings.Add);

        Assert.Single(zones);
        Assert.Equal(ZoneKind.Safe, zones["Camp"].Kind);
        Assert.Single(warnings);
        Assert.Contains("duplicate zone", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ParseLayoutMapsColorsToTilesAndSpawns()
    {
        Color[] pixels =
        {
            Color.Black, new Color(52, 124, 52), new Color(220, 32, 32),
            new Color(40, 80, 255), new Color(240, 220, 32), Color.Transparent,
        };

        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(pixels, 3, 2);

        Assert.Equal(3, layout.Width);
        Assert.Equal(2, layout.Height);
        Assert.Equal(ZoneLoaderService.MapTileSize, layout.TileSize);
        Assert.Equal(ZoneTile.Wall, layout.GetTile(0, 0));
        Assert.Equal(ZoneTile.Floor, layout.GetTile(1, 0));
        Assert.Equal(ZoneTile.Floor, layout.GetTile(2, 0));
        Assert.Equal(ZoneTile.Floor, layout.GetTile(0, 1));
        Assert.Equal(ZoneTile.Empty, layout.GetTile(2, 1));

        Assert.False(layout.IsWalkable(0, 0));
        Assert.True(layout.IsWalkable(1, 0));
        Assert.False(layout.IsWalkable(2, 1));
        Assert.False(layout.IsWalkable(-1, 0));
        Assert.Equal(ZoneTile.Empty, layout.GetTile(9, 9));

        Assert.Equal(1, layout.CountSpawns(ZoneSpawnKind.Player));
        Assert.Equal(1, layout.CountSpawns(ZoneSpawnKind.Enemy));
        Assert.Equal(1, layout.CountSpawns(ZoneSpawnKind.Npc));

        Assert.True(layout.TryGetFirstSpawn(ZoneSpawnKind.Player, out ZoneSpawnPoint playerSpawn));
        Assert.Equal(0, playerSpawn.PixelX);
        Assert.Equal(1, playerSpawn.PixelY);
        Assert.Equal(new Vector2(32f, 96f), playerSpawn.Position);
        Assert.Equal(new Vector2(32f, 32f), layout.GetTileCenter(0, 0));
    }

    [Fact]
    public void UnlistedColorsBecomeWalkableFloor()
    {
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(new[] { new Color(120, 80, 120) }, 1, 1);

        Assert.Equal(ZoneTile.Floor, layout.GetTile(0, 0));
        Assert.Equal(0, layout.Spawns.Length);
    }

    [Fact]
    public void ParseLayoutUsesTheRequestedTileSize()
    {
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[] { new Color(220, 32, 32) }, 1, 1, tileSize: 48);

        Assert.Equal(48, layout.TileSize);
        Assert.Equal(new Vector2(24f, 24f), layout.GetTileCenter(0, 0));
    }

    [Fact]
    public void ParseLayoutRejectsBadDimensions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ZoneLoaderService.ParseLayout(new[] { Color.Black }, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ZoneLoaderService.ParseLayout(new[] { Color.Black }, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ZoneLoaderService.ParseLayout(new[] { Color.Black }, 1, 1, tileSize: 0));
        Assert.Throws<ArgumentException>(() => ZoneLoaderService.ParseLayout(new[] { Color.Black }, 2, 2));
    }

    [Fact]
    public void AlphaThresholdSeparatesEmptyFromFloor()
    {
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[] { new Color(0, 0, 0, 127), new Color(0, 0, 0, 128) },
            2,
            1);

        Assert.Equal(ZoneTile.Empty, layout.GetTile(0, 0));
        Assert.Equal(ZoneTile.Wall, layout.GetTile(1, 0));
    }

    [Fact]
    public void FirstBluePixelIsThePlayerSpawn()
    {
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[] { new Color(40, 80, 255), new Color(40, 80, 255) },
            2,
            1);

        Assert.Equal(2, layout.CountSpawns(ZoneSpawnKind.Player));
        Assert.True(layout.TryGetFirstSpawn(ZoneSpawnKind.Player, out ZoneSpawnPoint spawn));
        Assert.Equal(0, spawn.PixelX);
        Assert.Equal(new Vector2(32f, 32f), spawn.Position);
    }

    [Fact]
    public void ArchetypeWithZeroWeightIsNotEligible()
    {
        ZoneDefinition woods = CreateZone(
            "CursedWoods", ZoneKind.Dark, "Forest", new[] { (EnemyArchetype.Beast, 3), (EnemyArchetype.Monster, 0) });
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        Assert.True(ZoneLoaderService.IsEligibleForZone(woods, enemies["DireWolf"]));
        Assert.False(ZoneLoaderService.IsEligibleForZone(woods, enemies["MireGhoul"]));
        Assert.False(ZoneLoaderService.IsEligibleForZone(woods, enemies["DeserterBandit"]));
    }

    [Fact]
    public void EnemyWithoutMatchingBiomeTagIsNotEligible()
    {
        ZoneDefinition swamp = CreateZone(
            "AshSwamp", ZoneKind.Dark, "Mire", new[] { (EnemyArchetype.Beast, 1), (EnemyArchetype.Human, 1) });
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        Assert.True(ZoneLoaderService.IsEligibleForZone(swamp, enemies["DireWolf"]));
        Assert.False(ZoneLoaderService.IsEligibleForZone(swamp, enemies["DeserterBandit"]));
        Assert.False(ZoneLoaderService.IsEligibleForZone(swamp, enemies["BanditArcher"]));
    }

    [Fact]
    public void EmptyZoneBiomeTagsAcceptEveryBiome()
    {
        ZoneDefinition anyBiome = CreateZone(
            "Anywhere", ZoneKind.Dark, "Mire", new[] { (EnemyArchetype.Human, 1) });
        anyBiome = new ZoneDefinition
        {
            Id = anyBiome.Id,
            Kind = anyBiome.Kind,
            MapPath = anyBiome.MapPath,
            GroundTextureKey = anyBiome.GroundTextureKey,
            WallTextureKey = anyBiome.WallTextureKey,
            AmbientAudioKey = anyBiome.AmbientAudioKey,
            BiomeTags = Array.Empty<string>(),
            EnemyWeights = anyBiome.EnemyWeights,
        };
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        Assert.True(ZoneLoaderService.IsEligibleForZone(anyBiome, enemies["DeserterBandit"]));
        Assert.True(ZoneLoaderService.IsEligibleForZone(anyBiome, enemies["BanditArcher"]));
        Assert.False(ZoneLoaderService.IsEligibleForZone(anyBiome, enemies["DireWolf"]));
    }

    [Fact]
    public void SpawnCandidatesAreSortedById()
    {
        ZoneDefinition woods = CreateZone(
            "CursedWoods", ZoneKind.Dark, "Forest", new[] { (EnemyArchetype.Beast, 3), (EnemyArchetype.Human, 2) });

        List<EnemyDefinition> candidates = ZoneLoaderService.BuildSpawnCandidates(woods, DataLoader.LoadEnemies());

        Assert.Equal(_expectedForestCandidates, candidates.Select(enemy => enemy.Id));
    }

    [Fact]
    public void SpawnZoneRejectsNullZoneAndEnemies()
    {
        Assert.Throws<ArgumentNullException>(() => ZoneLoaderService.BuildSpawnCandidates(null!, DataLoader.LoadEnemies()));
        Assert.Throws<ArgumentNullException>(() => ZoneLoaderService.BuildSpawnCandidates(CreateZone("Camp", ZoneKind.Safe, "Camp", Array.Empty<(EnemyArchetype, int)>()), null!));
        Assert.Throws<ArgumentNullException>(() => ZoneLoaderService.CreateZoneComponent(null!));
    }

    [Fact]
    public void EmptyLayoutHasNoTiles()
    {
        ZoneMapLayout layout = ZoneMapLayout.Empty;

        Assert.True(layout.IsEmpty);
        Assert.Equal(0, layout.Tiles.Length);
        Assert.Equal(0, layout.Spawns.Length);
        Assert.False(layout.IsWalkable(0, 0));
    }

    [Fact]
    public void SafeZoneSpawnsWallsAndMarkersButNoEnemies()
    {
        ZoneDefinition camp = CreateZone("VaelmoorCamp", ZoneKind.Safe, "Camp", Array.Empty<(EnemyArchetype, int)>());
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[] { Color.Black, new Color(220, 32, 32), new Color(40, 80, 255), new Color(240, 220, 32) },
            2,
            2);
        EntityManager entities = new();

        ZoneSpawnResult result = ZoneLoaderService.SpawnZone(
            entities, camp, layout, DataLoader.LoadEnemies(), new Random(1));

        Assert.Equal(1, result.WallCount);
        Assert.Equal(0, result.EnemyCount);
        Assert.Equal(1, result.SkippedEnemySpawns);
        Assert.Equal(1, result.NpcCount);
        Assert.Equal(new Vector2(32f, 96f), result.PlayerSpawn);
        Assert.Equal(2, entities.Count);

        int wall = entities.GetPool<SpriteComponent>().Entities[0];
        Assert.True(entities.GetPool<ColliderComponent>().Get(wall).IsSolid);
    }

    [Fact]
    public void DarkZoneSpawnsOnlyBiomeMatchedEnemies()
    {
        ZoneDefinition woods = CreateZone(
            "CursedWoods", ZoneKind.Dark, "Forest", new[] { (EnemyArchetype.Beast, 3), (EnemyArchetype.Human, 2), (EnemyArchetype.Monster, 0) });
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[] { new Color(220, 32, 32), new Color(220, 32, 32), new Color(40, 80, 255) },
            3,
            1);
        EntityManager entities = new();

        ZoneSpawnResult result = ZoneLoaderService.SpawnZone(
            entities, woods, layout, DataLoader.LoadEnemies(), new Random(7));

        Assert.Equal(2, result.EnemyCount);
        Assert.Equal(0, result.SkippedEnemySpawns);
        Assert.Equal(0, result.WallCount);
        Assert.Equal(2, entities.Count);

        ReadOnlySpan<int> sprites = entities.GetPool<SpriteComponent>().Entities;

        for (int i = 0; i < sprites.Length; i++)
        {
            string key = entities.GetPool<SpriteComponent>().Get(sprites[i]).TextureKey;

            Assert.True(
                key == DataLoader.GetEnemyTextureKey("DireWolf")
                || key == DataLoader.GetEnemyTextureKey("DeserterBandit")
                || key == DataLoader.GetEnemyTextureKey("BanditArcher")
                || key == DataLoader.GetEnemyTextureKey("CursedStag")
                || key == DataLoader.GetEnemyTextureKey("CultistAcolyte"),
                $"Unexpected enemy spawned: {key}");
        }
    }

    [Fact]
    public void DarkZoneWithoutEligibleEnemiesWarnsAndSkipsSpawns()
    {
        ZoneDefinition woods = CreateZone(
            "CursedWoods", ZoneKind.Dark, "Forest", new[] { (EnemyArchetype.Monster, 1) });
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[] { new Color(220, 32, 32), new Color(220, 32, 32) },
            2,
            1);
        EntityManager entities = new();
        List<string> warnings = new();

        ZoneSpawnResult result = ZoneLoaderService.SpawnZone(
            entities, woods, layout, DataLoader.LoadEnemies(), new Random(1), warnings.Add);

        Assert.Equal(0, result.EnemyCount);
        Assert.Equal(2, result.SkippedEnemySpawns);
        Assert.Equal(0, entities.Count);
        Assert.Single(warnings);
        Assert.Contains("no enemy matches", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void SpawnIsDeterministicForTheSameSeed()
    {
        ZoneDefinition swamp = CreateZone(
            "AshSwamp", ZoneKind.Dark, "Mire", new[] { (EnemyArchetype.Monster, 3), (EnemyArchetype.Beast, 2) });
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[]
            {
                new Color(220, 32, 32), new Color(220, 32, 32), new Color(220, 32, 32), new Color(220, 32, 32),
            },
            4,
            1);
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        EntityManager first = new();
        EntityManager second = new();

        ZoneLoaderService.SpawnZone(first, swamp, layout, enemies, new Random(42));
        ZoneLoaderService.SpawnZone(second, swamp, layout, enemies, new Random(42));

        string[] firstKeys = ReadSpriteKeys(first);
        string[] secondKeys = ReadSpriteKeys(second);

        Assert.Equal(firstKeys, secondKeys);
        Assert.Equal(4, firstKeys.Length);
    }

    [Fact]
    public void WallsSitAtTileCentersAndCoverOneTile()
    {
        ZoneDefinition camp = CreateZone("VaelmoorCamp", ZoneKind.Safe, "Camp", Array.Empty<(EnemyArchetype, int)>());
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(new[] { Color.Black }, 1, 1, tileSize: 32);
        EntityManager entities = new();

        ZoneLoaderService.SpawnZone(entities, camp, layout, DataLoader.LoadEnemies());

        Assert.Equal(1, entities.Count);
        int wall = entities.GetPool<TransformComponent>().Entities[0];
        TransformComponent transform = entities.GetPool<TransformComponent>().Get(wall);
        ColliderComponent collider = entities.GetPool<ColliderComponent>().Get(wall);
        SpriteComponent sprite = entities.GetPool<SpriteComponent>().Get(wall);

        Assert.Equal(new Vector2(16f, 16f), transform.Position);
        Assert.Equal(32, collider.Bounds.Width);
        Assert.Equal(32, collider.Bounds.Height);
        Assert.Equal(new Point(32, 32), sprite.FrameSize);
        Assert.Equal("world/wall", sprite.TextureKey);
    }

    [Fact]
    public void SpawnZoneRejectsNullArguments()
    {
        ZoneDefinition camp = CreateZone("VaelmoorCamp", ZoneKind.Safe, "Camp", Array.Empty<(EnemyArchetype, int)>());
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        Assert.Throws<ArgumentNullException>(() => ZoneLoaderService.SpawnZone(null!, camp, ZoneMapLayout.Empty, enemies));
        Assert.Throws<ArgumentNullException>(() => ZoneLoaderService.SpawnZone(new EntityManager(), null!, ZoneMapLayout.Empty, enemies));
        Assert.Throws<ArgumentNullException>(() => ZoneLoaderService.SpawnZone(new EntityManager(), camp, null!, enemies));
        Assert.Throws<ArgumentNullException>(() => ZoneLoaderService.SpawnZone(new EntityManager(), camp, ZoneMapLayout.Empty, null!));
    }

    [Fact]
    public void CreateZoneComponentCopiesTheDefinition()
    {
        ZoneDefinition definition = CreateZone(
            "AshSwamp", ZoneKind.Dark, "Mire", new[] { (EnemyArchetype.Monster, 1) });

        ZoneComponent component = ZoneLoaderService.CreateZoneComponent(definition);

        Assert.Equal("AshSwamp", component.ZoneId);
        Assert.Equal(ZoneKind.Dark, component.Kind);
        Assert.False(component.IsSafe);
        Assert.Equal(definition.GroundTextureKey, component.GroundTextureKey);
        Assert.Equal(definition.WallTextureKey, component.WallTextureKey);
        Assert.Equal(definition.AmbientAudioKey, component.AmbientAudioKey);
        Assert.Equal(_expectedMireTags, component.BiomeTags);
    }

    [Fact]
    public void ShippedZonesDefineSixAuthoredEcologyShiftsWithValidTracesAndOmenKeys()
    {
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();
        IReadOnlyDictionary<string, BestiaryDefinition> bestiary = BestiaryLoader.LoadBestiary();
        string localizationDirectory = Path.Combine(
            AppContext.BaseDirectory,
            DataLoader.DataDirectoryName,
            "Localization");
        List<string> warnings = new();
        LocalizationService english = LocalizationService.Load(localizationDirectory, "en", warnings.Add);
        LocalizationService polish = LocalizationService.Load(localizationDirectory, "pl", warnings.Add);

        Assert.Equal(6, zones.Values.Count(zone => zone.Ecology is not null));
        Assert.Null(zones["VaelmoorCamp"].Ecology);

        string[] ecologyZones =
        {
            "CursedWoods", "AshSwamp", "SunkenCatacombs", "CharredAbbey", "BlackmireBastion", "TrialArena",
        };
        HashSet<string> omenKeys = new(StringComparer.Ordinal);

        foreach (string zoneId in ecologyZones)
        {
            ZoneDefinition zone = zones[zoneId];
            Assert.NotNull(zone.Ecology);
            ZoneEcologyShiftDefinition shift = zone.Ecology!.Shift;

            Assert.NotNull(shift.TransitionRule);
            Assert.NotEmpty(shift.SpawnTableDelta);
            Assert.Contains(shift.SpawnTableDelta, pair => pair.Value != 0);
            Assert.NotEmpty(shift.TraceProps);
            Assert.True(omenKeys.Add(shift.OmenKey), $"Duplicate ecology omen key '{shift.OmenKey}'.");

            string enOmen = english.Get(shift.OmenKey);
            string plOmen = polish.Get(shift.OmenKey);

            Assert.NotEqual(shift.OmenKey, enOmen);
            Assert.NotEqual(shift.OmenKey, plOmen);
            Assert.NotEqual(enOmen, plOmen);
            Assert.True(enOmen.Length >= 80);
            Assert.True(plOmen.Length >= 80);
            Assert.True(CountSentenceEndings(enOmen) >= 2);
            Assert.True(CountSentenceEndings(plOmen) >= 2);

            foreach (ZonePropDefinition trace in shift.TraceProps)
            {
                Assert.True(Enum.IsDefined(trace.Kind), $"Zone '{zoneId}' ecology trace has invalid prop kind.");
                Assert.False(string.IsNullOrWhiteSpace(trace.ArchetypeId));
                Assert.True(
                    bestiary.ContainsKey(trace.ArchetypeId),
                    $"Zone '{zoneId}' ecology trace teaches unknown bestiary archetype '{trace.ArchetypeId}'.");
                Assert.True(trace.TileX >= 0 && trace.TileY >= 0);
            }
        }

        Assert.Empty(warnings);
    }

    [Fact]
    public void UnknownEcologyFactionEntriesAreIgnoredWithWarnings()
    {
        WriteZonesFile(
            """
            {
              "zones": [
                {
                  "id": "CursedWoods",
                  "kind": "Dark",
                  "mapPath": "Data/Maps/cursed_woods.png",
                  "groundTextureKey": "zone/woods/ground",
                  "wallTextureKey": "world/wall",
                  "ambientAudioKey": "ambient/woods",
                  "biomeTags": [ "Forest" ],
                  "enemyWeights": { "Beast": 2 },
                  "ecology": {
                    "baseline": { "dominantFaction": "Moonwalk" },
                    "shift": {
                      "dominantFaction": "Moonwalk",
                      "spawnTableDelta": { "Moonwalk": 10, "beast": 5 },
                      "traceProps": [
                        { "kind": "CorpseClue", "x": 1, "y": 1, "archetypeId": "DireWolf" }
                      ],
                      "omenKey": "ecology.cursedWoods.omen",
                      "transitionRule": { "type": "runSeedRoll", "chancePercent": 100 }
                    }
                  }
                }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones(_directory, warnings.Add);
        ZoneDefinition zone = zones["CursedWoods"];

        Assert.NotNull(zone.Ecology);
        Assert.Null(zone.Ecology!.BaselineDominantFaction);
        Assert.Null(zone.Ecology.Shift.DominantFaction);
        Assert.False(zone.Ecology.Shift.SpawnTableDelta.ContainsKey(EnemyArchetype.Monster));
        Assert.Equal(5, zone.Ecology.Shift.SpawnTableDelta[EnemyArchetype.Beast]);
        Assert.Single(zone.Ecology.Shift.TraceProps);
        Assert.Contains(warnings, warning => warning.Contains("unknown ecology faction 'Moonwalk'", StringComparison.Ordinal));
    }

    [Fact]
    public void EcologyShiftDeltaAppliesAndSpawnsTracePropsThroughWorldPropSpawner()
    {
        ZoneDefinition zone = WithEcology(
            CreateZone("CursedWoods", ZoneKind.Dark, "Forest", new[] { (EnemyArchetype.Beast, 100), (EnemyArchetype.Human, 0) }),
            new EnemyArchetype?[] { EnemyArchetype.Beast },
            new Dictionary<EnemyArchetype, int>
            {
                [EnemyArchetype.Beast] = -100,
                [EnemyArchetype.Human] = 100,
            },
            new[] { new ZonePropDefinition(WorldPropKind.CorpseClue, 0, 0, archetypeId: "DeserterBandit") },
            new ZoneEcologyTransitionRule { Kind = ZoneEcologyTransitionKind.KillFaction, Faction = EnemyArchetype.Human, Count = 1 });

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        Dictionary<EnemyArchetype, int> baselineWeights = ZoneLoaderService.BuildSpawnWeights(zone, ecologyShiftActive: false);
        Dictionary<EnemyArchetype, int> shiftedWeights = ZoneLoaderService.BuildSpawnWeights(zone, ecologyShiftActive: true);

        Assert.Equal(100, baselineWeights[EnemyArchetype.Beast]);
        Assert.Equal(0, baselineWeights[EnemyArchetype.Human]);
        Assert.Equal(0, shiftedWeights[EnemyArchetype.Beast]);
        Assert.Equal(100, shiftedWeights[EnemyArchetype.Human]);

        List<EnemyDefinition> baselineCandidates = ZoneLoaderService.BuildSpawnCandidates(zone, enemies, ecologyShiftActive: false);
        List<EnemyDefinition> shiftedCandidates = ZoneLoaderService.BuildSpawnCandidates(zone, enemies, ecologyShiftActive: true);
        Assert.Contains(baselineCandidates, enemy => enemy.Archetype == EnemyArchetype.Beast);
        Assert.DoesNotContain(baselineCandidates, enemy => enemy.Archetype == EnemyArchetype.Human);
        Assert.Contains(shiftedCandidates, enemy => enemy.Archetype == EnemyArchetype.Human);
        Assert.DoesNotContain(shiftedCandidates, enemy => enemy.Archetype == EnemyArchetype.Beast);

        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[] { new Color(120, 80, 120), new Color(120, 80, 120), new Color(220, 32, 32), new Color(40, 80, 255) },
            4,
            1);
        EntityManager baselineEntities = new();
        ZoneSpawnResult baselineResult = ZoneLoaderService.SpawnZone(
            baselineEntities, zone, layout, enemies, new Random(3));

        Assert.Equal(1, baselineResult.EnemyCount);
        Assert.Equal(0, baselineResult.PropCount);
        Assert.DoesNotContain(
            ReadSpriteKeys(baselineEntities),
            key => key == DataLoader.GetEnemyTextureKey("DeserterBandit") || key == DataLoader.GetEnemyTextureKey("BanditArcher"));

        EntityManager shiftedEntities = new();
        ZoneSpawnResult shiftedResult = ZoneLoaderService.SpawnZone(
            shiftedEntities, zone, layout, enemies, new Random(3), ecologyShiftActive: true);

        Assert.Equal(1, shiftedResult.EnemyCount);
        Assert.Equal(1, shiftedResult.PropCount);
        Assert.Contains(
            ReadSpriteKeys(shiftedEntities),
            key => key == DataLoader.GetEnemyTextureKey("DeserterBandit")
                || key == DataLoader.GetEnemyTextureKey("BanditArcher")
                || key == DataLoader.GetEnemyTextureKey("CultistAcolyte"));
        ReadOnlySpan<int> propEntities = shiftedEntities.GetPool<WorldPropComponent>().Entities;
        Assert.Equal(1, propEntities.Length);
        WorldPropComponent trace = shiftedEntities.GetPool<WorldPropComponent>().Get(propEntities[0]);
        Assert.Equal(WorldPropKind.CorpseClue, trace.Kind);
        Assert.Equal("DeserterBandit", trace.ArchetypeId);
    }

    [Fact]
    public void EcologyTransitionRulesUseKillsBossFlagsAndDeterministicRunSeed()
    {
        ZoneDefinition rollZone = WithEcology(
            CreateZone("RollZone", ZoneKind.Dark, "Forest", new[] { (EnemyArchetype.Beast, 1) }),
            new EnemyArchetype?[] { EnemyArchetype.Beast },
            new Dictionary<EnemyArchetype, int> { [EnemyArchetype.Beast] = 10 },
            Array.Empty<ZonePropDefinition>(),
            new ZoneEcologyTransitionRule { Kind = ZoneEcologyTransitionKind.RunSeedRoll, ChancePercent = 50 });
        ZoneDefinition killZone = WithEcology(
            CreateZone("KillZone", ZoneKind.Dark, "Forest", new[] { (EnemyArchetype.Beast, 1) }),
            new EnemyArchetype?[] { EnemyArchetype.Beast },
            new Dictionary<EnemyArchetype, int> { [EnemyArchetype.Beast] = 10 },
            Array.Empty<ZonePropDefinition>(),
            new ZoneEcologyTransitionRule
            {
                Kind = ZoneEcologyTransitionKind.KillFaction,
                Faction = EnemyArchetype.Human,
                Count = 2,
            });
        ZoneDefinition clearZone = WithEcology(
            CreateZone("ClearZone", ZoneKind.Dark, "Forest", new[] { (EnemyArchetype.Beast, 1) }),
            new EnemyArchetype?[] { EnemyArchetype.Monster },
            new Dictionary<EnemyArchetype, int> { [EnemyArchetype.Monster] = 10 },
            Array.Empty<ZonePropDefinition>(),
            new ZoneEcologyTransitionRule { Kind = ZoneEcologyTransitionKind.ClearZone });
        clearZone = new ZoneDefinition
        {
            Id = clearZone.Id,
            Kind = clearZone.Kind,
            MapPath = clearZone.MapPath,
            GroundTextureKey = clearZone.GroundTextureKey,
            WallTextureKey = clearZone.WallTextureKey,
            AmbientAudioKey = clearZone.AmbientAudioKey,
            BiomeTags = clearZone.BiomeTags,
            EnemyWeights = clearZone.EnemyWeights,
            BossEnemyId = "CryptWarden",
            Ecology = clearZone.Ecology,
        };

        int passingSeed = Enumerable.Range(0, 500).First(seed => ZoneEcologyService.GetRunSeedRoll(rollZone.Id, seed) < 50);
        int failingSeed = Enumerable.Range(0, 500).First(seed => ZoneEcologyService.GetRunSeedRoll(rollZone.Id, seed) >= 50);
        Assert.Equal(ZoneEcologyService.GetRunSeedRoll(rollZone.Id, passingSeed), ZoneEcologyService.GetRunSeedRoll(rollZone.Id, passingSeed));
        Assert.NotEqual(passingSeed, failingSeed);

        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(
            entities,
            events,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, EnemyDefinition>(StringComparer.OrdinalIgnoreCase));
        using ZoneEcologyService ecology = new(entities, new Dictionary<string, ZoneDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            [rollZone.Id] = rollZone,
            [killZone.Id] = killZone,
            [clearZone.Id] = clearZone,
        }, events, quests);
        using QuestService questLifetime = quests;

        ecology.ResetRun(passingSeed);
        ecology.EvaluateZone(rollZone);
        Assert.True(ecology.IsShiftActive(rollZone.Id));
        ecology.ResetRun(failingSeed);
        ecology.EvaluateZone(rollZone);
        Assert.False(ecology.IsShiftActive(rollZone.Id));
        ecology.EvaluateZone(rollZone);
        Assert.False(ecology.IsShiftActive(rollZone.Id));

        int firstBandit = entities.CreateEntity();
        entities.AddComponent(firstBandit, new FactionComponent(Faction.HostileBandit));
        events.Publish(new EntityDiedEvent(firstBandit, EntityManager.InvalidEntity));
        ecology.EvaluateZone(killZone);
        Assert.False(ecology.IsShiftActive(killZone.Id));
        int secondBandit = entities.CreateEntity();
        entities.AddComponent(secondBandit, new FactionComponent(Faction.HostileBandit));
        events.Publish(new EntityDiedEvent(secondBandit, EntityManager.InvalidEntity));
        ecology.EvaluateZone(killZone);
        Assert.True(ecology.IsShiftActive(killZone.Id));

        ecology.EvaluateZone(clearZone);
        Assert.False(ecology.IsShiftActive(clearZone.Id));
        quests.SetWorldFlag(TrialOfAshService.BossDefeatedFlag("CryptWarden"));
        ecology.EvaluateZone(clearZone);
        Assert.True(ecology.IsShiftActive(clearZone.Id));
    }

    [Fact]
    public void EcologyStateSurvivesSaveRoundTripAndResetsForNewRun()
    {
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();
        string saveDirectory = Path.Combine(_directory, "ecology-saves");
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(
            entities,
            events,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, EnemyDefinition>(StringComparer.OrdinalIgnoreCase));
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        using ZoneEcologyService ecology = new(entities, zones, events, quests);
        using SaveService save = new(entities, quests, inventory, saveDirectory, ecology: ecology);

        ecology.RunSeed = 12345;
        ecology.SetShiftActive("CursedWoods", active: true);
        int player = CreatePlayer(entities);
        Assert.True(save.Save(player, "VaelmoorCamp"));

        EntityManager loadedEntities = new();
        EventBus loadedEvents = new();
        QuestService loadedQuests = new(
            loadedEntities,
            loadedEvents,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, EnemyDefinition>(StringComparer.OrdinalIgnoreCase));
        InventoryService loadedInventory = new(
            loadedEntities,
            new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        using ZoneEcologyService loadedEcology = new(loadedEntities, zones, loadedEvents, loadedQuests);
        using SaveService loadedSave = new(loadedEntities, loadedQuests, loadedInventory, saveDirectory, ecology: loadedEcology);
        SaveData? data = loadedSave.Load();
        Assert.NotNull(data);
        int loadedPlayer = CreatePlayer(loadedEntities);

        Assert.True(loadedSave.Apply(loadedPlayer, data!));
        Assert.Equal(12345, loadedEcology.RunSeed);
        Assert.True(loadedEcology.IsShiftActive("CursedWoods"));
        Assert.False(loadedEcology.IsShiftActive("AshSwamp"));
        Assert.Equal("shift", data.ZoneEcologyStates["CursedWoods"]);

        loadedEcology.ResetRun(777);
        Assert.False(loadedEcology.IsShiftActive("CursedWoods"));
        Assert.Equal(777, loadedEcology.RunSeed);

        SaveData nextCycle = Assert.IsType<SaveData>(loadedSave.CreateNewGamePlusSave(data));
        Assert.Empty(nextCycle.ZoneEcologyStates);
        Assert.NotEqual(data.EcologyRunSeed, nextCycle.EcologyRunSeed);
    }

    [Fact]
    public void ShippedSetPiecesDefineThreeDistinctEncountersWithValidIdsAndLocalization()
    {
        List<string> warnings = new();
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones(warnings.Add);
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(warnings.Add);
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(warnings.Add);
        IReadOnlyDictionary<string, BestiaryDefinition> bestiary = BestiaryLoader.LoadBestiary(warnings.Add);
        string localizationDirectory = Path.Combine(
            AppContext.BaseDirectory,
            DataLoader.DataDirectoryName,
            "Localization");
        LocalizationService english = LocalizationService.Load(localizationDirectory, "en", warnings.Add);
        LocalizationService polish = LocalizationService.Load(localizationDirectory, "pl", warnings.Add);
        Assert.Empty(warnings);

        string[] setPieceZones = { "AshSwamp", "SunkenCatacombs", "BlackmireBastion" };
        Assert.Equal(3, zones.Values.Count(zone => zone.SetPiece is not null));

        HashSet<ZoneSetPieceTriggerKind> triggerKinds = new();
        HashSet<string> factionSignatures = new(StringComparer.Ordinal);
        HashSet<string> setPieceIds = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> titleKeys = new(StringComparer.Ordinal);
        HashSet<string> loreKeys = new(StringComparer.Ordinal);

        foreach (string zoneId in setPieceZones)
        {
            ZoneDefinition zone = zones[zoneId];
            ZoneSetPieceDefinition piece = Assert.IsType<ZoneSetPieceDefinition>(zone.SetPiece);
            Assert.True(setPieceIds.Add(piece.Id), $"Duplicate set-piece id '{piece.Id}'.");
            Assert.True(piece.OneShot);
            Assert.InRange(piece.MaxSpawns, 1, ZoneLoaderService.MaxSetPieceSpawns);
            Assert.True(piece.MaxSpawns <= piece.Spawns.Count);
            Assert.NotEmpty(piece.Spawns);
            Assert.True(triggerKinds.Add(piece.TriggerKind), $"Trigger kind '{piece.TriggerKind}' is duplicated.");
            Assert.True(titleKeys.Add(piece.TitleKey), $"Duplicate title key '{piece.TitleKey}'.");
            Assert.True(loreKeys.Add(piece.LoreKey), $"Duplicate lore key '{piece.LoreKey}'.");
            Assert.StartsWith("setpiece.", piece.TitleKey, StringComparison.Ordinal);
            Assert.StartsWith("setpiece.", piece.LoreKey, StringComparison.Ordinal);
            Assert.True(piece.Reward.Xp > 0);

            if (piece.TriggerKind != ZoneSetPieceTriggerKind.ZoneEntry)
            {
                Assert.True(piece.TriggerTileX >= 0 && piece.TriggerTileY >= 0);
                Assert.True(piece.TriggerRadius > 0f);
            }

            HashSet<string> factions = new(StringComparer.Ordinal);

            foreach (ZoneSetPieceSpawnDefinition spawn in piece.Spawns)
            {
                Assert.True(enemies.TryGetValue(spawn.EnemyId, out EnemyDefinition? enemy), $"Unknown enemy '{spawn.EnemyId}'.");
                Assert.False(DataLoader.IsBossEnemyId(spawn.EnemyId), $"Set-piece '{piece.Id}' duplicates a boss '{spawn.EnemyId}'.");
                Assert.NotEqual(zone.BossEnemyId, spawn.EnemyId, StringComparer.OrdinalIgnoreCase);
                Assert.True(spawn.TileX >= 0 && spawn.TileY >= 0);
                factions.Add(enemy!.Archetype.ToString());
            }

            string signature = string.Join(",", factions.OrderBy(value => value, StringComparer.Ordinal));
            Assert.True(factionSignatures.Add(signature), $"Zone '{zoneId}' repeats the faction mix '{signature}'.");

            foreach (ZoneSetPieceItemRewardDefinition reward in piece.Reward.Items)
            {
                Assert.True(items.ContainsKey(reward.ItemId), $"Unknown reward item '{reward.ItemId}'.");
                Assert.True(reward.Quantity > 0);
            }

            foreach (ZonePropDefinition prop in zone.Props)
            {
                Assert.True(Enum.IsDefined(prop.Kind), $"Zone '{zoneId}' has invalid prop kind '{prop.Kind}'.");
                Assert.True(prop.TileX >= 0 && prop.TileY >= 0);

                if (!string.IsNullOrWhiteSpace(prop.ArchetypeId))
                {
                    Assert.True(bestiary.ContainsKey(prop.ArchetypeId), $"Zone '{zoneId}' prop teaches unknown archetype '{prop.ArchetypeId}'.");
                }
            }

            string enTitle = english.Get(piece.TitleKey);
            string plTitle = polish.Get(piece.TitleKey);
            string enLore = english.Get(piece.LoreKey);
            string plLore = polish.Get(piece.LoreKey);

            Assert.NotEqual(piece.TitleKey, enTitle);
            Assert.NotEqual(piece.TitleKey, plTitle);
            Assert.NotEqual(enTitle, plTitle);
            Assert.NotEqual(piece.LoreKey, enLore);
            Assert.NotEqual(piece.LoreKey, plLore);
            Assert.NotEqual(enLore, plLore);
            Assert.True(enTitle.Length >= 8);
            Assert.True(plTitle.Length >= 8);
            Assert.True(enLore.Length >= 100);
            Assert.True(plLore.Length >= 100);
            Assert.True(CountSentenceEndings(enLore) >= 2);
            Assert.True(CountSentenceEndings(plLore) >= 2);

            foreach (string text in new[] { enTitle, plTitle, enLore, plLore })
            {
                Assert.DoesNotContain("TODO", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("placeholder", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("lorem", text, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.Equal(3, triggerKinds.Count);
        Assert.Equal(3, factionSignatures.Count);
        Assert.Contains(zones["SunkenCatacombs"].Props, prop =>
            prop.Kind == WorldPropKind.CorpseClue
            && prop.TileX == zones["SunkenCatacombs"].SetPiece!.TriggerTileX
            && prop.TileY == zones["SunkenCatacombs"].SetPiece!.TriggerTileY);
    }

    [Fact]
    public void SetPieceLoaderCapsSpawnsAndSkipsUnknownTriggerTypes()
    {
        WriteZonesFile(
            """
            {
              "zones": [
                {
                  "id": "AshSwamp",
                  "kind": "Dark",
                  "mapPath": "Maps/ash_swamp.png",
                  "groundTextureKey": "zone_swamp_ground",
                  "wallTextureKey": "wall_swamp",
                  "ambientAudioKey": "ambient_swamp",
                  "biomeTags": [ "Mire" ],
                  "enemyWeights": { "Beast": 1 },
                  "setPiece": {
                    "id": "TooMany",
                    "titleKey": "setpiece.ashSwampChorus.title",
                    "loreKey": "setpiece.ashSwampChorus.lore",
                    "trigger": { "type": "proximity", "x": 2, "y": 2 },
                    "oneShot": true,
                    "maxSpawns": 99,
                    "spawns": [
                      { "enemyId": "DireWolf", "x": 1, "y": 1 },
                      { "enemyId": "DireWolf", "x": 2, "y": 1 },
                      { "enemyId": "DireWolf", "x": 3, "y": 1 },
                      { "enemyId": "DireWolf", "x": 4, "y": 1 },
                      { "enemyId": "DireWolf", "x": 5, "y": 1 },
                      { "enemyId": "DireWolf", "x": 6, "y": 1 },
                      { "enemyId": "DireWolf", "x": 7, "y": 1 }
                    ],
                    "reward": { "xp": 10, "gold": 1, "items": [] }
                  }
                }
              ]
            }
            """);
        List<string> warnings = new();
        ZoneSetPieceDefinition piece = Assert.IsType<ZoneSetPieceDefinition>(
            ZoneLoaderService.LoadZones(_directory, warnings.Add)["AshSwamp"].SetPiece);
        Assert.Empty(warnings);
        Assert.Equal(ZoneLoaderService.MaxSetPieceSpawns, piece.MaxSpawns);
        Assert.Equal(7, piece.Spawns.Count);
        Assert.Equal(ZoneLoaderService.DefaultSetPieceProximityRadius, piece.TriggerRadius);

        WriteZonesFile(
            """
            {
              "zones": [
                {
                  "id": "AshSwamp",
                  "kind": "Dark",
                  "mapPath": "Maps/ash_swamp.png",
                  "groundTextureKey": "zone_swamp_ground",
                  "wallTextureKey": "wall_swamp",
                  "ambientAudioKey": "ambient_swamp",
                  "biomeTags": [ "Mire" ],
                  "enemyWeights": { "Beast": 1 },
                  "setPiece": {
                    "id": "BadTrigger",
                    "titleKey": "setpiece.ashSwampChorus.title",
                    "loreKey": "setpiece.ashSwampChorus.lore",
                    "trigger": { "type": "teleport" },
                    "spawns": [ { "enemyId": "DireWolf", "x": 1, "y": 1 } ]
                  }
                }
              ]
            }
            """);
        List<string> invalidWarnings = new();
        ZoneDefinition invalid = ZoneLoaderService.LoadZones(_directory, invalidWarnings.Add)["AshSwamp"];
        Assert.Null(invalid.SetPiece);
        Assert.Contains(invalidWarnings, warning => warning.Contains("unknown trigger type 'teleport'", StringComparison.Ordinal));
    }

    [Fact]
    public void SetPieceFiresOnceRespectsSpawnCapAndGrantsRewardOnce()
    {
        Dictionary<string, EnemyDefinition> enemies = new(StringComparer.OrdinalIgnoreCase);
        IReadOnlyDictionary<string, EnemyDefinition> shippedEnemies = DataLoader.LoadEnemies();

        foreach (KeyValuePair<string, EnemyDefinition> pair in shippedEnemies)
        {
            enemies[pair.Key] = pair.Value;
        }

        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(
            entities,
            events,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            enemies);
        ProgressionSystem progression = new(entities, events, enemies, CreateSkillCatalog());

        try
        {
            ZoneSetPieceDefinition piece = new()
            {
                Id = "TestTrap",
                TitleKey = "setpiece.ashSwampChorus.title",
                LoreKey = "setpiece.ashSwampChorus.lore",
                TriggerKind = ZoneSetPieceTriggerKind.Proximity,
                TriggerTileX = 2,
                TriggerTileY = 2,
                TriggerRadius = 80f,
                OneShot = true,
                MaxSpawns = 2,
                Spawns = new[]
                {
                    new ZoneSetPieceSpawnDefinition { EnemyId = "DireWolf", TileX = 3, TileY = 2 },
                    new ZoneSetPieceSpawnDefinition { EnemyId = "MireGhoul", TileX = 4, TileY = 2, Elite = true },
                    new ZoneSetPieceSpawnDefinition { EnemyId = "SwampLurker", TileX = 5, TileY = 2 },
                },
                Reward = new ZoneSetPieceRewardDefinition
                {
                    Xp = 25,
                    Gold = 11,
                    Items = new[] { new ZoneSetPieceItemRewardDefinition { ItemId = "HealingDraught", Quantity = 2 } },
                },
            };
            Dictionary<string, ZoneDefinition> zones = new(StringComparer.OrdinalIgnoreCase)
            {
                ["TestZone"] = CreateSetPieceZone("TestZone", piece),
            };
            ZoneSetPieceService service = new(entities, zones, enemies, items, events, null, quests);
            int triggeredEvents = 0;
            events.Subscribe<ZoneSetPieceTriggeredEvent>(evt =>
            {
                triggeredEvents++;
                Assert.Equal("TestZone", evt.ZoneId);
                Assert.Equal("TestTrap", evt.SetPieceId);
                Assert.Equal(piece.TitleKey, evt.TitleKey);
                Assert.Equal(piece.LoreKey, evt.LoreKey);
            });

            int player = CreateSetPiecePlayer(entities, new Vector2(2.5f * 64f, 2.5f * 64f), "TestZone");
            service.Update(0.016f);

            Assert.True(service.IsTriggered("TestZone"));
            Assert.Equal(1, service.TriggeredCount);
            Assert.Equal("TestTrap", service.LastTriggeredSetPieceId);
            Assert.Equal(2, service.LastSpawnedCount);
            Assert.Equal(2, entities.GetPool<FactionComponent>().Entities.Length);
            Assert.Equal(1, triggeredEvents);
            Assert.Equal(11, entities.GetPool<InventoryComponent>().Get(player).Gold);
            Assert.Equal(25, entities.GetPool<StatsComponent>().Get(player).CurrentXP);
            Assert.Contains(
                entities.GetPool<InventoryComponent>().Get(player).Items,
                slot => slot.ItemId == "HealingDraught" && slot.Quantity == 2);
            int eliteCount = 0;
            ReadOnlySpan<int> enemyEntities = entities.GetPool<StatsComponent>().Entities;

            foreach (int entity in enemyEntities)
            {
                if (entities.GetPool<StatsComponent>().Get(entity).IsElite)
                {
                    eliteCount++;
                }
            }

            Assert.Equal(1, eliteCount);

            service.Update(0.016f);
            Assert.False(service.Trigger(player, "TestZone"));
            Assert.Equal(1, service.TriggeredCount);
            Assert.Equal(2, entities.GetPool<FactionComponent>().Entities.Length);
            Assert.Equal(1, triggeredEvents);
            Assert.Equal(11, entities.GetPool<InventoryComponent>().Get(player).Gold);
            Assert.Equal(25, entities.GetPool<StatsComponent>().Get(player).CurrentXP);

            quests.ResetProgress();
            Assert.False(service.IsTriggered("TestZone"));
            service.Update(0.016f);

            Assert.Equal(2, service.TriggeredCount);
            Assert.Equal(4, entities.GetPool<FactionComponent>().Entities.Length);
            Assert.Equal(22, entities.GetPool<InventoryComponent>().Get(player).Gold);
            Assert.Equal(50, entities.GetPool<StatsComponent>().Get(player).CurrentXP);
            Assert.Contains(
                entities.GetPool<InventoryComponent>().Get(player).Items,
                slot => slot.ItemId == "HealingDraught" && slot.Quantity == 4);
        }
        finally
        {
            progression.Dispose();
            quests.Dispose();
        }
    }

    [Fact]
    public void SetPieceInteractionNeedsFacingAndInteractPressWhileZoneEntryFiresOnUpdate()
    {
        Dictionary<string, EnemyDefinition> enemies = new(StringComparer.OrdinalIgnoreCase);
        IReadOnlyDictionary<string, EnemyDefinition> shippedEnemies = DataLoader.LoadEnemies();

        foreach (KeyValuePair<string, EnemyDefinition> pair in shippedEnemies)
        {
            enemies[pair.Key] = pair.Value;
        }

        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(
            entities,
            events,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            enemies);
        MutableInputSource source = new();
        InputService input = new(source);
        ZoneSetPieceDefinition interactionPiece = new()
        {
            Id = "InteractTrap",
            TitleKey = "setpiece.sunkenCatacombsOssuary.title",
            LoreKey = "setpiece.sunkenCatacombsOssuary.lore",
            TriggerKind = ZoneSetPieceTriggerKind.Interaction,
            TriggerTileX = 2,
            TriggerTileY = 2,
            TriggerRadius = 72f,
            OneShot = true,
            MaxSpawns = 1,
            Spawns = new[] { new ZoneSetPieceSpawnDefinition { EnemyId = "DireWolf", TileX = 3, TileY = 2 } },
        };
        ZoneSetPieceDefinition entryPiece = new()
        {
            Id = "EntryTrap",
            TitleKey = "setpiece.blackmireBastionGatehouse.title",
            LoreKey = "setpiece.blackmireBastionGatehouse.lore",
            TriggerKind = ZoneSetPieceTriggerKind.ZoneEntry,
            OneShot = true,
            MaxSpawns = 1,
            Spawns = new[] { new ZoneSetPieceSpawnDefinition { EnemyId = "BoneShieldbearer", TileX = 4, TileY = 4 } },
        };
        Dictionary<string, ZoneDefinition> zones = new(StringComparer.OrdinalIgnoreCase)
        {
            ["InteractZone"] = CreateSetPieceZone("InteractZone", interactionPiece),
            ["EntryZone"] = CreateSetPieceZone("EntryZone", entryPiece),
        };
        ZoneSetPieceService service = new(entities, zones, enemies, null, events, input, quests);

        try
        {
            CreateSetPiecePlayer(entities, new Vector2(1.5f * 64f, 2.5f * 64f), "InteractZone", Vector2.UnitY);
            source.Keyboard = new KeyboardState();
            input.Update();
            service.Update(0.016f);
            Assert.False(service.IsTriggered("InteractZone"));

            source.Keyboard = new KeyboardState(Keys.E);
            input.Update();
            service.Update(0.016f);
            Assert.False(service.IsTriggered("InteractZone"));

            source.Keyboard = new KeyboardState();
            input.Update();
            entities.GetPool<TransformComponent>().Get(entities.GetPool<PlayerTagComponent>().Entities[0]).FacingDirection = Vector2.UnitX;
            source.Keyboard = new KeyboardState(Keys.E);
            input.Update();
            service.Update(0.016f);
            Assert.True(service.IsTriggered("InteractZone"));

            CreateSetPiecePlayer(entities, new Vector2(9f * 64f, 9f * 64f), "EntryZone");
            source.Keyboard = new KeyboardState();
            input.Update();
            service.Update(0.016f);
            Assert.True(service.IsTriggered("EntryZone"));
        }
        finally
        {
            quests.Dispose();
        }
    }

    [Fact]
    public void TriggeredSetPiecePersistsThroughSaveAndLoadAndClearsForNewRun()
    {
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems();
        string saveDirectory = Path.Combine(_directory, "setpiece-saves");
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(
            entities,
            events,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            enemies);
        InventoryService inventory = new(entities, items);
        ZoneSetPieceService setPieces = new(entities, zones, enemies, items, events, null, quests);
        int player = CreateSetPiecePlayer(entities, new Vector2(100f, 100f), "AshSwamp");
        Assert.True(setPieces.Trigger(player, "AshSwamp"));
        Assert.True(setPieces.IsTriggered("AshSwamp"));
        using SaveService save = new(entities, quests, inventory, saveDirectory);
        Assert.True(save.Save(player, "AshSwamp"));

        EntityManager loadedEntities = new();
        EventBus loadedEvents = new();
        QuestService loadedQuests = new(
            loadedEntities,
            loadedEvents,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, EnemyDefinition>(StringComparer.OrdinalIgnoreCase));
        InventoryService loadedInventory = new(
            loadedEntities,
            new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        ZoneSetPieceService loadedSetPieces = new(loadedEntities, zones, enemies, items, loadedEvents, null, loadedQuests);
        using SaveService loadedSave = new(loadedEntities, loadedQuests, loadedInventory, saveDirectory);
        SaveData? data = loadedSave.Load();
        Assert.NotNull(data);
        int loadedPlayer = CreateSetPiecePlayer(loadedEntities, Vector2.Zero, "AshSwamp");

        Assert.True(loadedSave.Apply(loadedPlayer, data!));
        Assert.True(loadedSetPieces.IsTriggered("AshSwamp"));
        Assert.False(loadedSetPieces.IsTriggered("SunkenCatacombs"));
        Assert.False(loadedSetPieces.IsTriggered("BlackmireBastion"));
        Assert.Contains(
            ZoneSetPieceService.GetFlag("AshSwamp", zones["AshSwamp"].SetPiece!.Id),
            data!.WorldFlags);

        loadedQuests.ResetProgress();
        Assert.False(loadedSetPieces.IsTriggered("AshSwamp"));
        quests.Dispose();
        loadedQuests.Dispose();
    }

    private static SkillCatalog CreateSkillCatalog()
    {
        return new SkillCatalog(
            new Dictionary<string, SkillDefinition>(StringComparer.OrdinalIgnoreCase),
            new LevelingDefinition
            {
                AttributePointsPerLevel = 2,
                SkillPointsPerLevel = 1,
                HealthPerLevel = 8f,
                StaminaPerLevel = 5f,
                HealthPerAttributePoint = 6f,
                StaminaPerAttributePoint = 4f,
                StaminaRegenPerEndurancePoint = 0.5f,
                NextLevelXpMultiplier = 1.5f,
                MaxLevel = 30,
                HealOnLevelUp = true,
            });
    }

    private static ZoneDefinition CreateSetPieceZone(string id, ZoneSetPieceDefinition piece)
    {
        return new ZoneDefinition
        {
            Id = id,
            Kind = ZoneKind.Dark,
            MapPath = "Maps/ash_swamp.png",
            GroundTextureKey = "zone_swamp_ground",
            WallTextureKey = "wall_swamp",
            AmbientAudioKey = "ambient_swamp",
            BiomeTags = new[] { "Mire" },
            EnemyWeights = new Dictionary<EnemyArchetype, int>
            {
                [EnemyArchetype.Beast] = 1,
                [EnemyArchetype.Human] = 1,
                [EnemyArchetype.Monster] = 1,
            },
            SetPiece = piece,
        };
    }

    private static int CreateSetPiecePlayer(
        EntityManager entities,
        Vector2 position,
        string zoneId,
        Vector2? facing = null)
    {
        int player = CreatePlayer(entities);
        entities.GetPool<TransformComponent>().Get(player).Position = position;

        if (facing.HasValue)
        {
            entities.GetPool<TransformComponent>().Get(player).FacingDirection = facing.Value;
        }

        entities.AddComponent(player, ZoneLoaderService.CreateZoneComponent(new ZoneDefinition
        {
            Id = zoneId,
            Kind = ZoneKind.Dark,
            MapPath = "Maps/ash_swamp.png",
            GroundTextureKey = "zone_swamp_ground",
            WallTextureKey = "wall_swamp",
            AmbientAudioKey = "ambient_swamp",
            BiomeTags = _expectedMireTags,
        }));
        entities.AddComponent(player, new InventoryComponent());
        return player;
    }

    private sealed class MutableInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }

        public MouseState Mouse { get; set; }

        public GamePadState GamePad { get; set; }

        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = Keyboard,
                Mouse = Mouse,
                GamePad = GamePad,
            };
        }
    }

    private static int CreatePlayer(EntityManager entities)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            Level = 1,
            NextLevelXP = 100,
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 80f,
            MaxStamina = 80f,
            StaminaRegenRate = 16f,
        });
        entities.AddComponent(player, new SkillComponent());
        return player;
    }

    private static ZoneDefinition WithEcology(
        ZoneDefinition zone,
        EnemyArchetype?[] baselineFactions,
        Dictionary<EnemyArchetype, int> delta,
        IReadOnlyList<ZonePropDefinition> traces,
        ZoneEcologyTransitionRule rule)
    {
        return new ZoneDefinition
        {
            Id = zone.Id,
            Kind = zone.Kind,
            MapPath = zone.MapPath,
            GroundTextureKey = zone.GroundTextureKey,
            WallTextureKey = zone.WallTextureKey,
            AmbientAudioKey = zone.AmbientAudioKey,
            BiomeTags = zone.BiomeTags,
            EnemyWeights = zone.EnemyWeights,
            Ecology = new ZoneEcologyDefinition
            {
                BaselineDominantFaction = baselineFactions.Length > 0 ? baselineFactions[0] : null,
                Shift = new ZoneEcologyShiftDefinition
                {
                    DominantFaction = baselineFactions.Length > 1 ? baselineFactions[1] : baselineFactions.Length > 0 ? baselineFactions[0] : null,
                    SpawnTableDelta = delta,
                    TraceProps = traces,
                    OmenKey = "ecology." + zone.Id + ".omen",
                    TransitionRule = rule,
                },
            },
        };
    }

    [Fact]
    public void ShippedAffixesStayWithinCombatBaselineBoundsAndCoverNonBossRoles()
    {
        IReadOnlyDictionary<string, EliteAffixDefinition> affixes = AffixLoader.LoadAffixes();

        Assert.Equal(3, affixes.Count);
        Assert.Contains(affixes, pair => pair.Key == "Ashen");
        Assert.Contains(affixes, pair => pair.Key == "Frenzied");
        Assert.Contains(affixes, pair => pair.Key == "Leeching");

        HashSet<EnemyRole> covered = new();

        foreach (EliteAffixDefinition affix in affixes.Values)
        {
            Assert.Equal(new[] { AffixLoader.EliteTag }, affix.Tags);
            Assert.NotEmpty(affix.Roles);
            Assert.DoesNotContain(EnemyRole.Boss, affix.Roles);
            Assert.InRange(affix.Chance, 0.0001f, 1f);
            Assert.InRange(affix.HealthMultiplier, AffixLoader.MinHealthMultiplier, AffixLoader.MaxHealthMultiplier);
            Assert.InRange(affix.DamageMultiplier, AffixLoader.MinDamageMultiplier, AffixLoader.MaxDamageMultiplier);
            Assert.InRange(affix.WindupMultiplier, AffixLoader.MinWindupMultiplier, AffixLoader.MaxWindupMultiplier);
            Assert.InRange(affix.RecoveryMultiplier, AffixLoader.MinRecoveryMultiplier, AffixLoader.MaxRecoveryMultiplier);
            Assert.InRange(affix.MoveSpeedMultiplier, AffixLoader.MinMoveSpeedMultiplier, AffixLoader.MaxMoveSpeedMultiplier);
            Assert.InRange(affix.BonusComboHits, 0, AffixLoader.MaxBonusComboHits);
            Assert.InRange(affix.LeechPercent, 0f, AffixLoader.MaxLeechPercent);
            Assert.InRange(affix.LeechCap, 0f, AffixLoader.MaxLeechCap);

            foreach (EnemyRole role in affix.Roles)
            {
                covered.Add(role);
            }
        }

        foreach (EnemyRole role in Enum.GetValues<EnemyRole>())
        {
            if (role != EnemyRole.Boss)
            {
                Assert.Contains(role, covered);
            }
        }

        // Each affix trades one clear axis instead of pure stat filler.
        Assert.True(affixes["Ashen"].RecoveryMultiplier > 1f && affixes["Ashen"].MoveSpeedMultiplier < 1f);
        Assert.True(affixes["Frenzied"].WindupMultiplier < 1f && affixes["Frenzied"].HealthMultiplier < 1f);
        Assert.True(affixes["Leeching"].LeechPercent > 0f && affixes["Leeching"].LeechCap > 0f);
    }

    [Fact]
    public void MakeEliteAppliesAffixModifiersAndTintOnce()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        EnemyDefinition ghoul = enemies["MireGhoul"];
        EliteAffixDefinition ashen = AffixLoader.LoadAffixes()["Ashen"];
        EntityManager entities = new();
        int enemy = DataLoader.SpawnEnemy(entities, ghoul, new Vector2(100f, 100f));
        float baseHealth = ghoul.MaxHealth;
        float baseWindup = ghoul.WindupDuration;
        float baseRecovery = ghoul.RecoveryDuration;
        float baseSpeed = ghoul.MoveSpeed;

        DataLoader.MakeElite(entities, enemy, ashen);

        StatsComponent stats = entities.GetPool<StatsComponent>().Get(enemy);
        AIComponent ai = entities.GetPool<AIComponent>().Get(enemy);

        Assert.True(stats.IsElite);
        Assert.Equal(baseHealth * DataLoader.EliteHealthMultiplier * ashen.HealthMultiplier, stats.MaxHealth, 3);
        Assert.Equal(stats.MaxHealth, stats.CurrentHealth, 3);
        Assert.Equal(ashen.DamageMultiplier, stats.AllDamageMultiplier, 3);
        Assert.Equal(baseWindup * ashen.WindupMultiplier, ai.BaseWindupDuration, 3);
        Assert.Equal(baseRecovery * ashen.RecoveryMultiplier, ai.BaseRecoveryDuration, 3);
        Assert.Equal(baseSpeed * ashen.MoveSpeedMultiplier, entities.GetPool<VelocityComponent>().Get(enemy).BaseSpeed, 3);
        Assert.Equal(ashen.Tint, entities.GetPool<SpriteComponent>().Get(enemy).Tint);

        Assert.True(entities.HasComponent<EliteAffixComponent>(enemy));
        EliteAffixComponent component = entities.GetPool<EliteAffixComponent>().Get(enemy);
        Assert.Equal("Ashen", component.AffixId);
        Assert.Equal(ashen.NameKey, component.NameKey);
    }

    [Fact]
    public void LeechHealIsCappedPerHitAndAtMaxHealth()
    {
        EliteAffixDefinition leeching = AffixLoader.LoadAffixes()["Leeching"];
        EliteAffixComponent component = new()
        {
            AffixId = leeching.Id,
            LeechPercent = leeching.LeechPercent,
            LeechCap = leeching.LeechCap,
        };

        // 35% of 100 would be 35, but the per-hit cap is 12% of max health.
        Assert.Equal(12f, AffixLoader.ComputeLeechHeal(100f, 100f, in component), 3);
        Assert.Equal(1.75f, AffixLoader.ComputeLeechHeal(5f, 100f, in component), 3);
        Assert.Equal(0f, AffixLoader.ComputeLeechHeal(0f, 100f, in component), 3);
        Assert.Equal(0f, AffixLoader.ComputeLeechHeal(10f, 0f, in component), 3);
    }

    [Fact]
    public void EliteAffixSelectionIsDeterministicForTheSameSeed()
    {
        ZoneDefinition swamp = CreateZone(
            "AshSwamp", ZoneKind.Dark, "Mire", new[] { (EnemyArchetype.Monster, 3), (EnemyArchetype.Beast, 2) });
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[]
            {
                new Color(220, 32, 32), new Color(220, 32, 32), new Color(220, 32, 32),
                new Color(220, 32, 32), new Color(220, 32, 32), new Color(220, 32, 32),
            },
            6,
            1);
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        EntityManager first = new();
        EntityManager second = new();

        ZoneLoaderService.SpawnZone(first, swamp, layout, enemies, new Random(26));
        ZoneLoaderService.SpawnZone(second, swamp, layout, enemies, new Random(26));

        Assert.Equal(ReadAffixIds(first), ReadAffixIds(second));
        Assert.Contains(ReadAffixIds(first), id => id.Length > 0);

        // At most one affix per elite and only elites carry one.
        ReadOnlySpan<int> eliteIds = first.GetPool<StatsComponent>().Entities;
        for (int i = 0; i < eliteIds.Length; i++)
        {
            bool elite = first.GetPool<StatsComponent>().Get(eliteIds[i]).IsElite;
            bool affixed = first.HasComponent<EliteAffixComponent>(eliteIds[i]);
            Assert.Equal(elite, affixed);

            if (elite)
            {
                Assert.False(first.HasComponent<BossComponent>(eliteIds[i]));
            }
        }
    }

    [Fact]
    public void BossesAreNeverAffixed()
    {
        IReadOnlyDictionary<string, EliteAffixDefinition> affixes = AffixLoader.LoadAffixes();

        Assert.Null(ZoneLoaderService.SelectAffix(EnemyRole.Boss, affixes, new Random(1)));

        ZoneDefinition zone = CreateZone(
            "AshSwamp", ZoneKind.Dark, "Mire", new[] { (EnemyArchetype.Monster, 1) });
        zone = new ZoneDefinition
        {
            Id = zone.Id,
            Kind = zone.Kind,
            MapPath = zone.MapPath,
            GroundTextureKey = zone.GroundTextureKey,
            WallTextureKey = zone.WallTextureKey,
            AmbientAudioKey = zone.AmbientAudioKey,
            BiomeTags = new[] { "Mire" },
            EnemyWeights = zone.EnemyWeights,
            BossEnemyId = "TheMireSovereign",
        };
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[]
            {
                new Color(220, 32, 32), new Color(220, 32, 32), new Color(220, 32, 32), new Color(220, 32, 32),
            },
            4,
            1);
        EntityManager entities = new();

        ZoneLoaderService.SpawnZone(entities, zone, layout, DataLoader.LoadEnemies(), new Random(9));

        ReadOnlySpan<int> bossIds = entities.GetPool<BossComponent>().Entities;
        Assert.Equal(1, bossIds.Length);
        Assert.False(entities.HasComponent<EliteAffixComponent>(bossIds[0]));

        ReadOnlySpan<int> affixed = entities.GetPool<EliteAffixComponent>().Entities;
        for (int i = 0; i < affixed.Length; i++)
        {
            Assert.False(entities.HasComponent<BossComponent>(affixed[i]));
        }
    }

    [Fact]
    public void UnknownAffixTagsAreIgnoredSafelyWithWarning()
    {
        File.WriteAllText(Path.Combine(_directory, AffixLoader.AffixesFileName),
            """
            {
              "affixes": [
                { "id": "Moonlit", "nameKey": "a.n", "descKey": "a.d", "flavorKey": "a.f", "chance": 0.3, "tags": [ "Elite" ], "roles": [ "Moonwalker" ] },
                { "id": "BossBane", "nameKey": "a.n", "descKey": "a.d", "flavorKey": "a.f", "chance": 0.3, "tags": [ "Elite" ], "roles": [ "Boss" ] },
                { "id": "NotElite", "nameKey": "a.n", "descKey": "a.d", "flavorKey": "a.f", "chance": 0.3, "tags": [ "Mob" ], "roles": [ "Bruiser" ] },
                { "id": "Ashen", "nameKey": "affix.ashen.name", "descKey": "affix.ashen.desc", "flavorKey": "affix.ashen.flavor", "chance": 0.3, "tags": [ "Elite" ], "roles": [ "Bruiser" ], "healthMultiplier": 99, "tint": [ 300, 10, 10 ] }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, EliteAffixDefinition> affixes =
            AffixLoader.LoadAffixes(_directory, warnings.Add);

        EliteAffixDefinition ashen = Assert.Single(affixes).Value;
        Assert.Equal("Ashen", ashen.Id);
        Assert.Equal(AffixLoader.MaxHealthMultiplier, ashen.HealthMultiplier);
        Assert.Equal(255, ashen.Tint.R);
        Assert.Equal(3, warnings.Count);
        Assert.Contains(warnings, warning => warning.Contains("Moonwalker", StringComparison.Ordinal));
        Assert.Contains(warnings, warning => warning.Contains("Boss", StringComparison.Ordinal));
    }

    [Fact]
    public void ShippedAffixProseResolvesInEnglishAndPolishWithAuthoredFlavor()
    {
        IReadOnlyDictionary<string, EliteAffixDefinition> affixes = AffixLoader.LoadAffixes();
        string localizationDirectory = Path.Combine(
            AppContext.BaseDirectory,
            DataLoader.DataDirectoryName,
            "Localization");
        List<string> warnings = new();
        LocalizationService english = LocalizationService.Load(localizationDirectory, "en", warnings.Add);
        LocalizationService polish = LocalizationService.Load(localizationDirectory, "pl", warnings.Add);

        foreach (EliteAffixDefinition affix in affixes.Values)
        {
            string enName = english.Get(affix.NameKey);
            string plName = polish.Get(affix.NameKey);
            string enDesc = english.Get(affix.DescKey);
            string plDesc = polish.Get(affix.DescKey);
            string enFlavor = english.Get(affix.FlavorKey);
            string plFlavor = polish.Get(affix.FlavorKey);

            Assert.NotEqual(affix.NameKey, enName);
            Assert.NotEqual(affix.NameKey, plName);
            Assert.NotEqual(affix.DescKey, enDesc);
            Assert.NotEqual(affix.DescKey, plDesc);
            Assert.NotEqual(affix.FlavorKey, enFlavor);
            Assert.NotEqual(affix.FlavorKey, plFlavor);
            Assert.NotEqual(enName, plName);
            Assert.NotEqual(enFlavor, plFlavor);
            Assert.True(CountSentenceEndings(enFlavor) >= 2, $"Affix '{affix.Id}' English flavor needs authored sentences.");
            Assert.True(CountSentenceEndings(plFlavor) >= 2, $"Affix '{affix.Id}' Polish flavor needs authored sentences.");
        }

        Assert.Empty(warnings);
    }

    private static string[] ReadAffixIds(EntityManager entities)
    {
        ReadOnlySpan<int> affixed = entities.GetPool<EliteAffixComponent>().Entities;
        string[] ids = new string[affixed.Length];

        for (int i = 0; i < affixed.Length; i++)
        {
            ids[i] = entities.GetPool<EliteAffixComponent>().Get(affixed[i]).AffixId;
        }

        Array.Sort(ids, StringComparer.Ordinal);
        return ids;
    }

    private static int CountSentenceEndings(string text)
    {
        int count = 0;

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '.' || text[i] == '!' || text[i] == '?')
            {
                count++;
            }
        }

        return count;
    }

    private static ZoneDefinition CreateZone(
        string id,
        ZoneKind kind,
        string biomeTag,
        IReadOnlyList<(EnemyArchetype Archetype, int Weight)> weights)
    {
        Dictionary<EnemyArchetype, int> enemyWeights = new();

        for (int i = 0; i < weights.Count; i++)
        {
            enemyWeights.Add(weights[i].Archetype, weights[i].Weight);
        }

        return new ZoneDefinition
        {
            Id = id,
            Kind = kind,
            MapPath = "Data/Maps/zone.png",
            GroundTextureKey = "zone/ground",
            WallTextureKey = "world/wall",
            AmbientAudioKey = "ambient/zone",
            BiomeTags = new[] { biomeTag },
            EnemyWeights = enemyWeights,
        };
    }

    private static string[] ReadSpriteKeys(EntityManager entities)
    {
        ReadOnlySpan<int> sprites = entities.GetPool<SpriteComponent>().Entities;
        string[] keys = new string[sprites.Length];

        for (int i = 0; i < sprites.Length; i++)
        {
            keys[i] = entities.GetPool<SpriteComponent>().Get(sprites[i]).TextureKey;
        }

        return keys;
    }

    private void WriteZonesFile(string json)
    {
        File.WriteAllText(Path.Combine(_directory, ZoneLoaderService.ZonesFileName), json);
    }
}
