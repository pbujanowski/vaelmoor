using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;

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
