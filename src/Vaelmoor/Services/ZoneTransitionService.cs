using System.Diagnostics;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>One non-solid decor sprite drawn in the floor pass above the ground tiles (T15.5).</summary>
public readonly struct FloorDecorSprite
{
    public FloorDecorSprite(string textureKey, Vector2 position)
    {
        TextureKey = textureKey ?? string.Empty;
        Position = position;
    }

    /// <summary>Texture key of the scatter sprite, for example <c>decor_woods_roots</c>.</summary>
    public string TextureKey { get; }

    /// <summary>Center-origin world position of the tile the scatter belongs to.</summary>
    public Vector2 Position { get; }
}

/// <summary>
/// Ground drawing data of the active zone: the decoded tile grid, the texture key of the walkable floor
/// and the deterministic non-solid ground scatter. <see cref="Systems.RenderSystem"/> draws the visible
/// floor tiles and scatter from here before the Y-sorted entities, so a zone never needs one entity per
/// ground tile.
/// </summary>
public sealed class ZoneFloorLayer
{
    public ZoneFloorLayer(ZoneMapLayout layout, string groundTextureKey, FloorDecorSprite[]? decor = null)
    {
        Layout = layout ?? throw new ArgumentNullException(nameof(layout));
        GroundTextureKey = groundTextureKey ?? string.Empty;
        Decor = decor ?? Array.Empty<FloorDecorSprite>();
    }

    public ZoneMapLayout Layout { get; }

    /// <summary>Texture key of the walkable ground tile, for example <c>zone_woods_ground</c>.</summary>
    public string GroundTextureKey { get; }

    /// <summary>Non-solid ground scatter drawn above the floor tiles and beneath all sorted entities (T15.5).</summary>
    public FloorDecorSprite[] Decor { get; }
}

/// <summary>
/// Loads one zone at a time and resets the world between zones (T6.1).
/// <para>
/// <see cref="ClearZoneEntities"/> destroys every entity except the player, using a caller-owned scratch list, so a
/// transition does not allocate in steady state. <see cref="LoadZone"/> then reads the zone layout PNG (or falls back
/// to a walkable box when the file is missing), spawns walls, enemies, NPCs, campfires and portals through
/// <see cref="ZoneLoaderService"/>, places the player at the named entry point and publishes
/// <see cref="ZoneChangedEvent"/> for the ambience and the HUD (AGENTS.md event-driven rule).
/// </para>
/// </summary>
public sealed class ZoneTransitionService
{
    /// <summary>Width in tiles of the walkable fallback layout used when a map PNG cannot be read.</summary>
    public const int FallbackWidth = 20;

    /// <summary>Height in tiles of the walkable fallback layout used when a map PNG cannot be read.</summary>
    public const int FallbackHeight = 15;

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly IReadOnlyDictionary<string, ZoneDefinition> _zones;
    private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;
    private readonly Func<ZoneDefinition, ZoneMapLayout?>? _layoutLoader;
    private readonly Action<string> _warn;
    private readonly QuestService? _quests;
    private readonly ZoneEcologyService? _ecology;
    private readonly List<int> _scratch = new();

    public ZoneTransitionService(
        EntityManager entities,
        EventBus events,
        IReadOnlyDictionary<string, ZoneDefinition> zones,
        IReadOnlyDictionary<string, EnemyDefinition> enemies,
        Func<ZoneDefinition, ZoneMapLayout?>? layoutLoader = null,
        Action<string>? warningSink = null,
        QuestService? quests = null,
        ZoneEcologyService? ecology = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(enemies);

        _entities = entities;
        _events = events;
        _zones = zones;
        _enemies = enemies;
        _layoutLoader = layoutLoader;
        _warn = warningSink ?? DefaultWarningSink;
        _quests = quests;
        _ecology = ecology;
    }

    /// <summary>Zone that is currently loaded, or <see langword="null"/> before the first load.</summary>
    public ZoneDefinition? ActiveZone { get; private set; }

    /// <summary>Decoded tile grid of the active zone; empty before the first load.</summary>
    public ZoneMapLayout ActiveLayout { get; private set; } = ZoneMapLayout.Empty;

    /// <summary>Floor drawing data of the active zone, or <see langword="null"/> before the first load.</summary>
    public ZoneFloorLayer? ActiveFloorLayer { get; private set; }

    /// <summary>World position the player was placed at on the last load.</summary>
    public Vector2 SpawnPoint { get; private set; }

    /// <summary>Zone id of the active zone, or an empty string before the first load.</summary>
    public string ActiveZoneId => ActiveZone?.Id ?? string.Empty;

    /// <summary>What the spawner created on the last load.</summary>
    public ZoneSpawnResult LastSpawnResult { get; private set; } = ZoneSpawnResult.Empty;

    /// <summary>Number of successful zone loads since the service was created.</summary>
    public int LoadCount { get; private set; }

    /// <summary>Ashen Pilgrimage cycle applied to newly spawned enemies (T8.5); zero for the first run.</summary>
    public int NewGamePlusCycle { get; set; }

    /// <summary>Aggregated effects of the active Run Vows applied to newly spawned enemies (T22.1).</summary>
    public VowEffects VowEffects { get; set; } = VowEffects.None;

    /// <summary>True when the zone data contains <paramref name="zoneId"/> (case-insensitive).</summary>
    public bool HasZone(string? zoneId)
    {
        return !string.IsNullOrWhiteSpace(zoneId) && _zones.ContainsKey(zoneId);
    }

    /// <summary>
    /// Destroys every entity except <paramref name="playerEntityId"/>, so the player keeps its stats, inventory,
    /// equipment, skills and quest progress while walls, enemies, loot, NPCs, campfires and portals are removed.
    /// </summary>
    public void ClearZoneEntities(EntityManager entities, int playerEntityId)
    {
        ArgumentNullException.ThrowIfNull(entities);

        _scratch.Clear();
        entities.CollectEntities(_scratch);

        for (int i = 0; i < _scratch.Count; i++)
        {
            int entity = _scratch[i];

            if (entity != playerEntityId)
            {
                entities.DestroyEntity(entity);
            }
        }

        _scratch.Clear();
    }

    /// <summary>
    /// Replaces the active zone. Returns <see langword="false"/> when the zone id is unknown or when no tile grid
    /// can be built; the previous zone keeps its entities in that case. <paramref name="spawnOverride"/> places the
    /// player exactly where the caller asks (a campfire or a death respawn) instead of at an entry point.
    /// </summary>
    public bool LoadZone(string zoneId, string entryTag, int playerEntityId, Vector2? spawnOverride = null)
    {
        if (string.IsNullOrWhiteSpace(zoneId) || !_zones.TryGetValue(zoneId, out ZoneDefinition? zone))
        {
            _warn($"Zone '{zoneId}' is missing from the zone data; the transition is skipped.");
            return false;
        }

        ZoneMapLayout layout = ReadLayout(zone);

        if (layout.IsEmpty)
        {
            layout = CreateFallbackLayout();
        }

        ClearZoneEntities(_entities, playerEntityId);

        bool allowBoss = string.IsNullOrWhiteSpace(zone.BossRequiredQuestId)
            || _quests is null
            || _quests.GetState(zone.BossRequiredQuestId) == QuestState.Completed;

        _ecology?.EvaluateZone(zone);
        bool ecologyShiftActive = _ecology?.IsShiftActive(zone.Id) == true;

        ZoneSpawnResult result = ZoneLoaderService.SpawnZone(
            _entities,
            zone,
            layout,
            _enemies,
            random: null,
            warningSink: _warn,
            newGamePlusCycle: NewGamePlusCycle,
            allowBoss: allowBoss,
            vowEffects: VowEffects,
            ecologyShiftActive: ecologyShiftActive,
            quests: _quests);

        Vector2 spawn = spawnOverride ?? ResolveSpawn(zone, layout, result, entryTag);

        ActiveZone = zone;
        ActiveLayout = layout;
        ActiveFloorLayer = new ZoneFloorLayer(
            layout,
            zone.GroundTextureKey,
            ZoneLoaderService.BuildFloorDecor(zone, layout, _warn));
        LastSpawnResult = result;
        SpawnPoint = spawn;
        LoadCount++;

        PlacePlayer(playerEntityId, zone, spawn);

        // Warn the player before the boss arena beat when the zone boss actually spawned (T11.6).
        if (allowBoss
            && !zone.IsSafe
            && !string.IsNullOrWhiteSpace(zone.BossEnemyId)
            && _entities.IsAlive(playerEntityId))
        {
            _events.Publish(new WorldPropMessageEvent(playerEntityId, spawn, WorldPropMessageKind.BossArenaWarning));
        }

        _events.Publish(new ZoneChangedEvent(zone.Id, zone.AmbientAudioKey));
        return true;
    }

    /// <summary>
    /// Walkable layout of <see cref="FallbackWidth"/> x <see cref="FallbackHeight"/> tiles, used when the map PNG is
    /// missing or unreadable (AGENTS.md fallback rule).
    /// </summary>
    public static ZoneMapLayout CreateFallbackLayout()
    {
        ZoneTile[] tiles = new ZoneTile[FallbackWidth * FallbackHeight];
        Array.Fill(tiles, ZoneTile.Floor);

        return new ZoneMapLayout(
            FallbackWidth,
            FallbackHeight,
            ZoneLoaderService.MapTileSize,
            tiles,
            Array.Empty<ZoneSpawnPoint>());
    }

    /// <summary>
    /// Named entry point of <paramref name="entryTag"/>, then <c>default</c>, then the first blue map pixel, then the
    /// map center.
    /// </summary>
    public static Vector2 ResolveSpawn(
        ZoneDefinition zone,
        ZoneMapLayout layout,
        ZoneSpawnResult result,
        string? entryTag = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(result);

        if (!string.IsNullOrWhiteSpace(entryTag)
            && zone.EntryPoints.TryGetValue(entryTag, out Point tagged))
        {
            return ZoneLoaderService.GetSpawnCenter(layout, tagged.X, tagged.Y);
        }

        if (zone.EntryPoints.TryGetValue(ZonePortalComponent.DefaultEntryTag, out Point fallback))
        {
            return ZoneLoaderService.GetSpawnCenter(layout, fallback.X, fallback.Y);
        }

        if (result.PlayerSpawn is Vector2 playerSpawn)
        {
            return playerSpawn;
        }

        return new Vector2(
            layout.Width * layout.TileSize * 0.5f,
            layout.Height * layout.TileSize * 0.5f);
    }

    /// <summary>
    /// Builds a layout reader that decodes the zone PNG from disk. A missing file, a broken PNG or a missing graphics
    /// device gives <see langword="null"/> and one warning, so the caller can use the walkable fallback.
    /// </summary>
    public static Func<ZoneDefinition, ZoneMapLayout?> CreatePngLayoutLoader(
        GraphicsDevice? graphicsDevice,
        Action<string>? warningSink = null)
    {
        Action<string> warn = warningSink ?? DefaultWarningSink;

        return zone =>
        {
            if (graphicsDevice is null)
            {
                return null;
            }

            for (int i = 0; i < _mapPathRoots.Length; i++)
            {
                string path = _mapPathRoots[i](zone.MapPath);

                if (!File.Exists(path))
                {
                    continue;
                }

                try
                {
                    using FileStream stream = File.OpenRead(path);
                    using Texture2D texture = Texture2D.FromStream(graphicsDevice, stream);
                    return ZoneLoaderService.ParseLayout(texture);
                }
                catch (IOException exception)
                {
                    warn($"Zone map could not be read ({path}): {exception.Message}");
                    return null;
                }
                catch (InvalidOperationException exception)
                {
                    warn($"Zone map could not be read ({path}): {exception.Message}");
                    return null;
                }
                catch (ArgumentException exception)
                {
                    warn($"Zone map could not be read ({path}): {exception.Message}");
                    return null;
                }
            }

            return null;
        };
    }

    private static readonly Func<string, string>[] _mapPathRoots =
    {
        mapPath => Path.Combine(AppContext.BaseDirectory, mapPath),
        mapPath => Path.Combine(AppContext.BaseDirectory, AssetManager.ContentFolderName, AssetManifest.RawContentFolderName, mapPath),
        mapPath => Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, mapPath),
    };

    private ZoneMapLayout ReadLayout(ZoneDefinition zone)
    {
        if (_layoutLoader is null)
        {
            return ZoneMapLayout.Empty;
        }

        ZoneMapLayout? layout = _layoutLoader(zone);

        if (layout is null || layout.IsEmpty)
        {
            _warn($"Zone '{zone.Id}' layout is missing or unreadable; a walkable {FallbackWidth}x{FallbackHeight} box is used.");
            return ZoneMapLayout.Empty;
        }

        return layout;
    }

    private void PlacePlayer(int playerEntityId, ZoneDefinition zone, Vector2 spawn)
    {
        if (playerEntityId == EntityManager.InvalidEntity || !_entities.IsAlive(playerEntityId))
        {
            return;
        }

        ComponentPool<TransformComponent> transforms = _entities.GetPool<TransformComponent>();

        if (transforms.Contains(playerEntityId))
        {
            transforms.Get(playerEntityId).Position = spawn;
        }

        ZoneComponent component = ZoneLoaderService.CreateZoneComponent(zone);
        ComponentPool<ZoneComponent> zones = _entities.GetPool<ZoneComponent>();

        if (zones.Contains(playerEntityId))
        {
            zones.Get(playerEntityId) = component;
        }
        else
        {
            zones.Add(playerEntityId, component);
        }
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[ZoneTransitionService] " + message);
    }
}
