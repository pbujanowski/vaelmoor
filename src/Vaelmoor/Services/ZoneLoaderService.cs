using System.Diagnostics;
using System.Text.Json;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>
/// Immutable definition of one zone, loaded from <c>Data/Zones/zones.json</c>.
/// Values are pure data; the loader decides how to turn them into tiles and spawns.
/// </summary>
public sealed class ZoneDefinition
{
    public string Id { get; init; } = string.Empty;

    public ZoneKind Kind { get; init; }

    /// <summary>Path of the color-coded layout PNG, relative to the output directory.</summary>
    public string MapPath { get; init; } = string.Empty;

    /// <summary>Texture key of the walkable ground tile.</summary>
    public string GroundTextureKey { get; init; } = string.Empty;

    /// <summary>Texture key of the solid wall tile.</summary>
    public string WallTextureKey { get; init; } = string.Empty;

    /// <summary>Audio key of the zone ambient loop.</summary>
    public string AmbientAudioKey { get; init; } = string.Empty;

    /// <summary>Biomes this zone belongs to; an enemy must share one tag to spawn here.</summary>
    public IReadOnlyList<string> BiomeTags { get; init; } = Array.Empty<string>();

    /// <summary>Relative spawn weight of each enemy archetype; an absent or zero archetype never spawns.</summary>
    public IReadOnlyDictionary<EnemyArchetype, int> EnemyWeights { get; init; } =
        new Dictionary<EnemyArchetype, int>();

    /// <summary>True when the zone is a safe hub and never spawns enemies.</summary>
    public bool IsSafe => Kind == ZoneKind.Safe;
}

/// <summary>Meaning of one map pixel after the color key was resolved.</summary>
public enum ZoneTile
{
    /// <summary>Transparent pixel: no floor and no wall.</summary>
    Empty,

    /// <summary>Walkable floor tile (green, grey or any unlisted color).</summary>
    Floor,

    /// <summary>Solid wall tile (black).</summary>
    Wall,
}

/// <summary>Entity marker carried by a spawn pixel of the layout map.</summary>
public enum ZoneSpawnKind
{
    /// <summary>Blue: player or campfire spawn.</summary>
    Player,

    /// <summary>Red: enemy spawn.</summary>
    Enemy,

    /// <summary>Yellow: NPC or loot spawn.</summary>
    Npc,
}

/// <summary>One decoded spawn marker: its map pixel and its center in world pixels.</summary>
public readonly struct ZoneSpawnPoint
{
    public ZoneSpawnPoint(int pixelX, int pixelY, ZoneSpawnKind kind, Vector2 position)
    {
        PixelX = pixelX;
        PixelY = pixelY;
        Kind = kind;
        Position = position;
    }

    /// <summary>Column of the spawn pixel in the layout map.</summary>
    public int PixelX { get; }

    /// <summary>Row of the spawn pixel in the layout map.</summary>
    public int PixelY { get; }

    public ZoneSpawnKind Kind { get; }

    /// <summary>Center of the tile in world pixels.</summary>
    public Vector2 Position { get; }
}

/// <summary>
/// Result of reading one color-coded layout map: tile grid plus decoded spawn markers.
/// Tiles are stored row-major as <c>y * Width + x</c>. Creation never fails on bad content;
/// unknown colors simply become walkable floor.
/// </summary>
public sealed class ZoneMapLayout
{
    private readonly ZoneTile[] _tiles;
    private readonly ZoneSpawnPoint[] _spawns;

    internal ZoneMapLayout(int width, int height, int tileSize, ZoneTile[] tiles, ZoneSpawnPoint[] spawns)
    {
        Width = width;
        Height = height;
        TileSize = tileSize;
        _tiles = tiles;
        _spawns = spawns;
    }

    /// <summary>Layout used when the PNG map is missing or cannot be read.</summary>
    public static ZoneMapLayout Empty { get; } = new(
        0,
        0,
        ZoneLoaderService.MapTileSize,
        Array.Empty<ZoneTile>(),
        Array.Empty<ZoneSpawnPoint>());

    public int Width { get; }

    public int Height { get; }

    /// <summary>World size of one map pixel in pixels.</summary>
    public int TileSize { get; }

    /// <summary>True when the layout has no tiles at all.</summary>
    public bool IsEmpty => _tiles.Length == 0;

    /// <summary>Row-major tiles of the layout.</summary>
    public ReadOnlySpan<ZoneTile> Tiles => _tiles;

    /// <summary>Every decoded spawn marker, in row-major order.</summary>
    public ReadOnlySpan<ZoneSpawnPoint> Spawns => _spawns;

    public bool Contains(int x, int y)
    {
        return x >= 0 && y >= 0 && x < Width && y < Height;
    }

    /// <summary>Tile at the given map pixel, or <see cref="ZoneTile.Empty"/> outside the map.</summary>
    public ZoneTile GetTile(int x, int y)
    {
        return Contains(x, y) ? _tiles[(y * Width) + x] : ZoneTile.Empty;
    }

    /// <summary>True only for floor tiles inside the map.</summary>
    public bool IsWalkable(int x, int y)
    {
        return GetTile(x, y) == ZoneTile.Floor;
    }

    /// <summary>World center of the tile at the given map pixel, using the center-origin convention.</summary>
    public Vector2 GetTileCenter(int x, int y)
    {
        return new Vector2(
            ((x + 0.5f) * TileSize),
            ((y + 0.5f) * TileSize));
    }

    /// <summary>Number of spawn markers of the given kind.</summary>
    public int CountSpawns(ZoneSpawnKind kind)
    {
        int count = 0;

        for (int i = 0; i < _spawns.Length; i++)
        {
            if (_spawns[i].Kind == kind)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>First spawn marker of the given kind, in row-major order.</summary>
    public bool TryGetFirstSpawn(ZoneSpawnKind kind, out ZoneSpawnPoint spawn)
    {
        for (int i = 0; i < _spawns.Length; i++)
        {
            if (_spawns[i].Kind == kind)
            {
                spawn = _spawns[i];
                return true;
            }
        }

        spawn = default;
        return false;
    }
}

/// <summary>What <see cref="ZoneLoaderService.SpawnZone"/> created.</summary>
public sealed class ZoneSpawnResult
{
    public ZoneSpawnResult(
        int wallCount,
        int enemyCount,
        int npcCount,
        int skippedEnemySpawns,
        Vector2? playerSpawn)
    {
        WallCount = wallCount;
        EnemyCount = enemyCount;
        NpcCount = npcCount;
        SkippedEnemySpawns = skippedEnemySpawns;
        PlayerSpawn = playerSpawn;
    }

    public static ZoneSpawnResult Empty { get; } = new(0, 0, 0, 0, null);

    /// <summary>Solid wall entities created from black pixels.</summary>
    public int WallCount { get; }

    /// <summary>Enemy entities spawned from red pixels.</summary>
    public int EnemyCount { get; }

    /// <summary>NPC marker entities spawned from yellow pixels.</summary>
    public int NpcCount { get; }

    /// <summary>Red pixels that produced no enemy: safe zone or no eligible archetype.</summary>
    public int SkippedEnemySpawns { get; }

    /// <summary>First blue pixel of the map, or <c>null</c> when the map has none.</summary>
    public Vector2? PlayerSpawn { get; }
}

/// <summary>
/// Loads data-driven zones from <c>Data/Zones/zones.json</c>, turns a small color-coded PNG layout map
/// into a tile grid and spawn markers, and spawns walls, enemies and NPC markers from it.
/// A missing file, invalid JSON, malformed entry or unreadable map is reported through the warning sink
/// and skipped; loading never throws because of user data (AGENTS.md fallback rule).
/// </summary>
public static class ZoneLoaderService
{
    public const string ZonesFileName = "zones.json";

    /// <summary>World size of one map pixel in pixels; matches the 64x64 sprite grid.</summary>
    public const int MapTileSize = 64;

    /// <summary>Sprite key of an NPC or loot spawn marker; the renderer falls back to a greybox.</summary>
    public const string NpcTextureKey = "npc/marker";

    /// <summary>Collider size of the placeholder NPC marker entity.</summary>
    public const int NpcColliderSize = 24;

    private const string ZonesFolderName = "Zones";

    private const byte TransparentAlphaThreshold = 128;

    private const int BlackChannelThreshold = 32;

    private const int ColorChannelMargin = 64;

    private const int StrongChannelValue = 96;

    private const int YellowChannelThreshold = 160;

    private const int YellowMaxBlue = 96;

    private static readonly Comparison<EnemyDefinition> _candidateComparison =
        static (first, second) => string.CompareOrdinal(first.Id, second.Id);

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads the shipped zones from <c>{AppContext.BaseDirectory}/Data/Zones/zones.json</c>.</summary>
    public static IReadOnlyDictionary<string, ZoneDefinition> LoadZones(Action<string>? warningSink = null)
    {
        return LoadZones(Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, ZonesFolderName), warningSink);
    }

    /// <summary>
    /// Loads all valid zones from <c>{zonesDirectory}/zones.json</c>, keyed by <see cref="ZoneDefinition.Id"/>
    /// using a case-insensitive comparer. Invalid entries are skipped with a warning.
    /// </summary>
    public static IReadOnlyDictionary<string, ZoneDefinition> LoadZones(string zonesDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zonesDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, ZoneDefinition> zones = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(zonesDirectory, ZonesFileName);

        if (!File.Exists(path))
        {
            warn($"Zone data file not found: {path}");
            return zones;
        }

        ZoneFileDto? file = ReadZoneFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return zones;
        }

        if (file?.Zones is null)
        {
            warn(file is null
                ? $"Zone data file is empty or null: {path}"
                : $"Zone data file has no 'zones' array: {path}");

            return zones;
        }

        for (int i = 0; i < file.Zones.Length; i++)
        {
            ZoneDefinitionDto? dto = file.Zones[i];

            if (dto is null)
            {
                warn($"Skipping null zone entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreateDefinition(dto, i, path, warn, out ZoneDefinition definition))
            {
                continue;
            }

            if (!zones.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate zone '{definition.Id}' in {path}; the first definition wins.");
            }
        }

        return zones;
    }

    /// <summary>Builds the runtime <see cref="ZoneComponent"/> of a zone definition.</summary>
    public static ZoneComponent CreateZoneComponent(ZoneDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        string[] biomeTags = new string[definition.BiomeTags.Count];

        for (int i = 0; i < biomeTags.Length; i++)
        {
            biomeTags[i] = definition.BiomeTags[i] ?? string.Empty;
        }

        return new ZoneComponent(
            definition.Id,
            definition.Kind,
            definition.GroundTextureKey,
            definition.WallTextureKey,
            definition.AmbientAudioKey,
            biomeTags);
    }

    /// <summary>
    /// Reads the pixels of a color-coded layout PNG with <c>GetData&lt;Color&gt;()</c> and parses them.
    /// The caller owns the texture; a null texture is rejected.
    /// </summary>
    public static ZoneMapLayout ParseLayout(Texture2D texture, int tileSize = MapTileSize)
    {
        ArgumentNullException.ThrowIfNull(texture);

        Color[] pixels = new Color[texture.Width * texture.Height];
        texture.GetData(pixels);
        return ParseLayout(pixels, texture.Width, texture.Height, tileSize);
    }

    /// <summary>
    /// Parses one color per map pixel. Black is a wall, blue an actor spawn, red an enemy spawn,
    /// yellow an NPC spawn, transparent nothing, and every other color a walkable floor tile.
    /// Tiles are one tile per pixel and every tile is <paramref name="tileSize"/> world pixels wide.
    /// </summary>
    public static ZoneMapLayout ParseLayout(
        ReadOnlySpan<Color> pixels,
        int width,
        int height,
        int tileSize = MapTileSize)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "Map width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "Map height must be positive.");
        }

        if (tileSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tileSize), tileSize, "Tile size must be positive.");
        }

        int pixelCount = width * height;

        if (pixels.Length < pixelCount)
        {
            throw new ArgumentException(
                $"The pixel buffer holds {pixels.Length} pixels but the map needs {pixelCount}.",
                nameof(pixels));
        }

        ZoneTile[] tiles = new ZoneTile[pixelCount];
        List<ZoneSpawnPoint> spawns = new();

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int index = (y * width) + x;
                ClassifyPixel(pixels[index], out ZoneTile tile, out ZoneSpawnKind? spawnKind);
                tiles[index] = tile;

                if (spawnKind is ZoneSpawnKind kind)
                {
                    Vector2 center = new(
                        ((x + 0.5f) * tileSize),
                        ((y + 0.5f) * tileSize));

                    spawns.Add(new ZoneSpawnPoint(x, y, kind, center));
                }
            }
        }

        return new ZoneMapLayout(width, height, tileSize, tiles, spawns.ToArray());
    }

    /// <summary>
    /// Spawns the zone from its layout: black pixels become solid wall tiles, red pixels become
    /// enemies that match the zone biomes and archetype weights, and yellow pixels become NPC markers.
    /// A safe zone never spawns an enemy. Blue pixels only report the player spawn position.
    /// </summary>
    public static ZoneSpawnResult SpawnZone(
        EntityManager entities,
        ZoneDefinition zone,
        ZoneMapLayout layout,
        IReadOnlyDictionary<string, EnemyDefinition> enemies,
        Random? random = null,
        Action<string>? warningSink = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(enemies);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        int wallCount = 0;
        int npcCount = 0;
        int enemyCount = 0;
        int skippedEnemySpawns = 0;
        Vector2? playerSpawn = null;

        ReadOnlySpan<ZoneTile> tiles = layout.Tiles;

        for (int i = 0; i < tiles.Length; i++)
        {
            if (tiles[i] != ZoneTile.Wall)
            {
                continue;
            }

            int x = i % layout.Width;
            int y = i / layout.Width;
            SpawnWall(entities, zone, layout.GetTileCenter(x, y), layout.TileSize);
            wallCount++;
        }

        List<EnemyDefinition>? candidates = null;

        if (!zone.IsSafe && layout.CountSpawns(ZoneSpawnKind.Enemy) > 0)
        {
            candidates = BuildSpawnCandidates(zone, enemies);

            if (candidates.Count == 0)
            {
                warn($"Zone '{zone.Id}' has enemy spawns but no enemy matches its biomes or archetype weights; enemies are skipped.");
            }
        }

        Random rng = random ?? new Random(GetZoneSeed(zone.Id));
        ReadOnlySpan<ZoneSpawnPoint> spawns = layout.Spawns;

        for (int i = 0; i < spawns.Length; i++)
        {
            ZoneSpawnPoint spawn = spawns[i];

            switch (spawn.Kind)
            {
                case ZoneSpawnKind.Player:
                    playerSpawn ??= spawn.Position;
                    break;

                case ZoneSpawnKind.Enemy:
                    if (zone.IsSafe || candidates is null || candidates.Count == 0)
                    {
                        skippedEnemySpawns++;
                        break;
                    }

                    EnemyDefinition definition = PickWeighted(candidates, zone, rng);
                    DataLoader.SpawnEnemy(entities, definition, spawn.Position);
                    enemyCount++;
                    break;

                case ZoneSpawnKind.Npc:
                    SpawnNpcMarker(entities, spawn.Position);
                    npcCount++;
                    break;
            }
        }

        return new ZoneSpawnResult(wallCount, enemyCount, npcCount, skippedEnemySpawns, playerSpawn);
    }

    /// <summary>
    /// Enemy definitions that may spawn in the zone: the archetype has a positive weight and the enemy
    /// shares at least one biome tag with the zone. An empty zone tag list accepts every biome.
    /// The list is sorted by id, so the weighted pick is deterministic.
    /// </summary>
    public static List<EnemyDefinition> BuildSpawnCandidates(
        ZoneDefinition zone,
        IReadOnlyDictionary<string, EnemyDefinition> enemies)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(enemies);

        List<EnemyDefinition> candidates = new();

        foreach (KeyValuePair<string, EnemyDefinition> pair in enemies)
        {
            EnemyDefinition definition = pair.Value;

            if (definition is not null && IsEligibleForZone(zone, definition))
            {
                candidates.Add(definition);
            }
        }

        candidates.Sort(_candidateComparison);
        return candidates;
    }

    /// <summary>True when the zone weight of the enemy archetype is positive and the biome tags overlap.</summary>
    public static bool IsEligibleForZone(ZoneDefinition zone, EnemyDefinition enemy)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(enemy);

        if (!zone.EnemyWeights.TryGetValue(enemy.Archetype, out int weight) || weight <= 0)
        {
            return false;
        }

        return SharesBiomeTag(zone.BiomeTags, enemy.BiomeTags);
    }

    private static bool SharesBiomeTag(IReadOnlyList<string> zoneTags, IReadOnlyList<string> enemyTags)
    {
        if (zoneTags.Count == 0 || enemyTags.Count == 0)
        {
            return zoneTags.Count == 0;
        }

        for (int i = 0; i < zoneTags.Count; i++)
        {
            for (int j = 0; j < enemyTags.Count; j++)
            {
                if (string.Equals(zoneTags[i], enemyTags[j], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static EnemyDefinition PickWeighted(List<EnemyDefinition> candidates, ZoneDefinition zone, Random random)
    {
        int totalWeight = 0;

        for (int i = 0; i < candidates.Count; i++)
        {
            totalWeight += zone.EnemyWeights[candidates[i].Archetype];
        }

        int roll = random.Next(totalWeight);

        for (int i = 0; i < candidates.Count; i++)
        {
            roll -= zone.EnemyWeights[candidates[i].Archetype];

            if (roll < 0)
            {
                return candidates[i];
            }
        }

        return candidates[candidates.Count - 1];
    }

    private static void SpawnWall(EntityManager entities, ZoneDefinition zone, Vector2 center, int size)
    {
        int wall = entities.CreateEntity();

        entities.AddComponent(wall, new TransformComponent(center));
        entities.AddComponent(wall, new ColliderComponent(size, size, isSolid: true));
        entities.AddComponent(wall, new SpriteComponent(
            zone.WallTextureKey,
            new Point(size, size),
            Color.White));
    }

    private static void SpawnNpcMarker(EntityManager entities, Vector2 center)
    {
        int npc = entities.CreateEntity();

        entities.AddComponent(npc, new TransformComponent(center));
        entities.AddComponent(npc, new ColliderComponent(NpcColliderSize, NpcColliderSize, isSolid: false));
        entities.AddComponent(npc, new SpriteComponent(NpcTextureKey));
    }

    private static int GetZoneSeed(string zoneId)
    {
        uint hash = 2166136261u;

        for (int i = 0; i < zoneId.Length; i++)
        {
            hash ^= zoneId[i];
            hash *= 16777619u;
        }

        return (int)(hash & 0x7FFFFFFF);
    }

    private static void ClassifyPixel(Color color, out ZoneTile tile, out ZoneSpawnKind? spawnKind)
    {
        spawnKind = null;
        int red = color.R;
        int green = color.G;
        int blue = color.B;

        if (color.A < TransparentAlphaThreshold)
        {
            tile = ZoneTile.Empty;
            return;
        }

        if (red < BlackChannelThreshold && green < BlackChannelThreshold && blue < BlackChannelThreshold)
        {
            tile = ZoneTile.Wall;
            return;
        }

        tile = ZoneTile.Floor;

        if (blue > red + ColorChannelMargin && blue > green + ColorChannelMargin && blue > StrongChannelValue)
        {
            spawnKind = ZoneSpawnKind.Player;
        }
        else if (red > green + ColorChannelMargin && red > blue + ColorChannelMargin && red > StrongChannelValue)
        {
            spawnKind = ZoneSpawnKind.Enemy;
        }
        else if (red > YellowChannelThreshold && green > YellowChannelThreshold && blue < YellowMaxBlue)
        {
            spawnKind = ZoneSpawnKind.Npc;
        }
    }

    private static bool TryCreateDefinition(
        ZoneDefinitionDto dto,
        int index,
        string path,
        Action<string> warn,
        out ZoneDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping zone entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        string id = dto.Id.Trim();

        if (!Enum.TryParse(dto.Kind, ignoreCase: true, out ZoneKind kind) || !Enum.IsDefined(kind))
        {
            warn($"Skipping zone '{id}' in {path}: unknown kind '{dto.Kind}'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.MapPath))
        {
            warn($"Skipping zone '{id}' in {path}: missing 'mapPath'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.GroundTextureKey) || string.IsNullOrWhiteSpace(dto.WallTextureKey))
        {
            warn($"Skipping zone '{id}' in {path}: 'groundTextureKey' and 'wallTextureKey' are required.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.AmbientAudioKey))
        {
            warn($"Skipping zone '{id}' in {path}: missing 'ambientAudioKey'.");
            return false;
        }

        if (!TryCopyEnemyWeights(dto.EnemyWeights, id, path, warn, out Dictionary<EnemyArchetype, int> weights))
        {
            return false;
        }

        definition = new ZoneDefinition
        {
            Id = id,
            Kind = kind,
            MapPath = dto.MapPath.Trim(),
            GroundTextureKey = dto.GroundTextureKey.Trim(),
            WallTextureKey = dto.WallTextureKey.Trim(),
            AmbientAudioKey = dto.AmbientAudioKey.Trim(),
            BiomeTags = CopyTags(dto.BiomeTags),
            EnemyWeights = weights,
        };

        return true;
    }

    private static bool TryCopyEnemyWeights(
        Dictionary<string, int>? source,
        string zoneId,
        string path,
        Action<string> warn,
        out Dictionary<EnemyArchetype, int> weights)
    {
        weights = new Dictionary<EnemyArchetype, int>();

        if (source is null)
        {
            return true;
        }

        foreach (KeyValuePair<string, int> pair in source)
        {
            if (!Enum.TryParse(pair.Key, ignoreCase: true, out EnemyArchetype archetype)
                || !Enum.IsDefined(archetype))
            {
                warn($"Skipping zone '{zoneId}' in {path}: unknown enemy archetype '{pair.Key}' in 'enemyWeights'.");
                return false;
            }

            if (pair.Value < 0)
            {
                warn($"Skipping zone '{zoneId}' in {path}: enemy weight for '{pair.Key}' cannot be negative.");
                return false;
            }

            if (!weights.TryAdd(archetype, pair.Value))
            {
                warn($"Skipping zone '{zoneId}' in {path}: duplicate enemy archetype '{pair.Key}' in 'enemyWeights'.");
                return false;
            }
        }

        return true;
    }

    private static string[] CopyTags(string[]? source)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<string>();
        }

        string[] copy = new string[source.Length];

        for (int i = 0; i < source.Length; i++)
        {
            copy[i] = source[i] ?? string.Empty;
        }

        return copy;
    }

    private static ZoneFileDto? ReadZoneFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<ZoneFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Zone data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Zone data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Zone data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[ZoneLoaderService] " + message);
    }

    private sealed class ZoneFileDto
    {
        public ZoneDefinitionDto?[]? Zones { get; set; }
    }

    private sealed class ZoneDefinitionDto
    {
        public string? Id { get; set; }

        public string? Kind { get; set; }

        public string? MapPath { get; set; }

        public string? GroundTextureKey { get; set; }

        public string? WallTextureKey { get; set; }

        public string? AmbientAudioKey { get; set; }

        public string[]? BiomeTags { get; set; }

        public Dictionary<string, int>? EnemyWeights { get; set; }
    }
}
