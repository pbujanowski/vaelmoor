using System.Diagnostics;
using System.Text.Json;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;
using Vaelmoor.Systems;

namespace Vaelmoor.Services;

/// <summary>
/// Immutable definition of one zone, loaded from <c>Data/Zones/zones.json</c>.
/// Values are pure data; the loader decides how to turn them into tiles and spawns.
/// </summary>
public sealed class ZoneDefinition
{
    public string Id { get; init; } = string.Empty;

    public ZoneKind Kind { get; init; }

    /// <summary>
    /// Path of the color-coded layout PNG, relative to the raw content folder (<c>Content/Raw</c>); the loader also
    /// falls back to the output root and <c>Data</c>.
    /// </summary>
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

    /// <summary>Enemy id of the single boss spawned in the zone, or empty when the zone has no boss (T8.3).</summary>
    public string BossEnemyId { get; init; } = string.Empty;

    /// <summary>Optional quest id that must be completed before the zone boss may spawn (T11.6).</summary>
    public string BossRequiredQuestId { get; init; } = string.Empty;

    /// <summary>Screen-space darkness strength of the zone in the <c>0..1</c> range (T6.5).</summary>
    public float AmbientDarkness { get; init; }

    /// <summary>Radius in pixels of the lantern light circle while the Lantern is lit (T6.5).</summary>
    public float LanternLightRadius { get; init; } = ZoneLoaderService.DefaultLanternLightRadius;

    /// <summary>Radius in pixels of the narrow visibility halo while the Lantern is unlit (T6.5).</summary>
    public float UnlitLightRadius { get; init; } = ZoneLoaderService.DefaultUnlitLightRadius;

    /// <summary>Multiplier on Dread gain while the lantern is unlit in this zone; <c>1</c> is the baseline (T23.6).</summary>
    public float UnlitDreadMultiplier { get; init; } = 1f;

    /// <summary>
    /// Named arrival tiles, keyed by entry tag (for example <c>from_camp</c>) with a case-insensitive comparer.
    /// <c>default</c> is the fallback for every tag the zone does not name.
    /// </summary>
    public IReadOnlyDictionary<string, Point> EntryPoints { get; init; } =
        new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Portals of the zone, in data order. Each portal names its target zone and entry tag.</summary>
    public IReadOnlyList<ZonePortalDefinition> Portals { get; init; } = Array.Empty<ZonePortalDefinition>();

    /// <summary>Named quest givers of the zone, placed at their tile coordinates.</summary>
    public IReadOnlyList<ZoneNpcDefinition> Npcs { get; init; } = Array.Empty<ZoneNpcDefinition>();

    /// <summary>Campfires of the zone, placed at their tile coordinates.</summary>
    public IReadOnlyList<ZoneCampfireDefinition> Campfires { get; init; } = Array.Empty<ZoneCampfireDefinition>();

    /// <summary>Interactive world props defined per tile (T8.1).</summary>
    public IReadOnlyList<ZonePropDefinition> Props { get; init; } = Array.Empty<ZonePropDefinition>();

    /// <summary>Wayside shrines placed on floor tiles and drawn with the lore altar prop (T26.4).</summary>
    public IReadOnlyList<ShrineDefinition> Shrines { get; init; } = Array.Empty<ShrineDefinition>();

    /// <summary>Explicit non-solid ground scatter entries drawn in the floor pass (T15.5).</summary>
    public IReadOnlyList<ZoneDecorDefinition> Decor { get; init; } = Array.Empty<ZoneDecorDefinition>();

    /// <summary>Solid tactical cover props placed on open floor tiles (T15.5).</summary>
    public IReadOnlyList<ZoneCoverPropDefinition> CoverProps { get; init; } = Array.Empty<ZoneCoverPropDefinition>();

    /// <summary>Authored baseline plus one ecology shift (T23.1), or <see langword="null"/> for zones without one.</summary>
    public ZoneEcologyDefinition? Ecology { get; init; }

    /// <summary>World-flag-gated prop variants spawned on zone load (T23.2).</summary>
    public IReadOnlyList<ZoneFlagVariantDefinition> FlagVariants { get; init; } = Array.Empty<ZoneFlagVariantDefinition>();

    /// <summary>Handcrafted one-shot encounter of the zone (T23.3), or <see langword="null"/> when it has none.</summary>
    public ZoneSetPieceDefinition? SetPiece { get; init; }

    /// <summary>True when the zone is a safe hub and never spawns enemies.</summary>
    public bool IsSafe => Kind == ZoneKind.Safe;
}

/// <summary>Signal that flips a zone from its baseline ecology to its authored shift (T23.1).</summary>
public enum ZoneEcologyTransitionKind
{
    /// <summary>The player has killed enough enemies of the rule's faction (archetype).</summary>
    KillFaction,

    /// <summary>The zone boss has been defeated in this run.</summary>
    ClearZone,

    /// <summary>Deterministic roll derived from the run seed and the zone id.</summary>
    RunSeedRoll,
}

/// <summary>Condition that activates the authored ecology shift of one zone (T23.1).</summary>
public sealed class ZoneEcologyTransitionRule
{
    public ZoneEcologyTransitionKind Kind { get; init; } = ZoneEcologyTransitionKind.RunSeedRoll;

    /// <summary>Faction archetype counted by <see cref="ZoneEcologyTransitionKind.KillFaction"/>.</summary>
    public EnemyArchetype? Faction { get; init; }

    /// <summary>Required kill count for <see cref="ZoneEcologyTransitionKind.KillFaction"/>.</summary>
    public int Count { get; init; }

    /// <summary>Chance in the <c>0..100</c> range for <see cref="ZoneEcologyTransitionKind.RunSeedRoll"/>.</summary>
    public int ChancePercent { get; init; }
}

/// <summary>One authored ecology shift of a zone: composition delta, prop traces, omen and trigger (T23.1).</summary>
public sealed class ZoneEcologyShiftDefinition
{
    public EnemyArchetype? DominantFaction { get; init; }

    public IReadOnlyDictionary<EnemyArchetype, int> SpawnTableDelta { get; init; } =
        new Dictionary<EnemyArchetype, int>();

    public IReadOnlyList<ZonePropDefinition> TraceProps { get; init; } = Array.Empty<ZonePropDefinition>();

    /// <summary>Localization key of the omen surfaced on the journal map when the shift is active.</summary>
    public string OmenKey { get; init; } = string.Empty;

    public ZoneEcologyTransitionRule TransitionRule { get; init; } = new();
}

/// <summary>Baseline ecology state and the single authored shift of a zone (T23.1).</summary>
public sealed class ZoneEcologyDefinition
{
    public EnemyArchetype? BaselineDominantFaction { get; init; }

    public ZoneEcologyShiftDefinition Shift { get; init; } = new();
}

/// <summary>How a handcrafted zone set-piece encounter is armed (T23.3).</summary>
public enum ZoneSetPieceTriggerKind
{
    /// <summary>Fires the first frame the player stands inside the zone.</summary>
    ZoneEntry,

    /// <summary>Fires when the player walks inside the trigger radius of the trigger tile.</summary>
    Proximity,

    /// <summary>Fires when the player presses interact inside the radius, reusing the frontal cone of InteractionSystem.</summary>
    Interaction,
}

/// <summary>One authored enemy spawn of a zone set-piece (T23.3).</summary>
public sealed class ZoneSetPieceSpawnDefinition
{
    public string EnemyId { get; init; } = string.Empty;

    public int TileX { get; init; }

    public int TileY { get; init; }

    public bool Elite { get; init; }
}

/// <summary>One item stack granted by a zone set-piece reward (T23.3).</summary>
public sealed class ZoneSetPieceItemRewardDefinition
{
    public string ItemId { get; init; } = string.Empty;

    public int Quantity { get; init; }
}

/// <summary>Reward granted once when a zone set-piece fires (T23.3).</summary>
public sealed class ZoneSetPieceRewardDefinition
{
    public int Xp { get; init; }

    public int Gold { get; init; }

    public IReadOnlyList<ZoneSetPieceItemRewardDefinition> Items { get; init; } =
        Array.Empty<ZoneSetPieceItemRewardDefinition>();
}

/// <summary>One handcrafted set-piece encounter of a zone (T23.3).</summary>
public sealed class ZoneSetPieceDefinition
{
    public string Id { get; init; } = string.Empty;

    public string TitleKey { get; init; } = string.Empty;

    public string LoreKey { get; init; } = string.Empty;

    public ZoneSetPieceTriggerKind TriggerKind { get; init; } = ZoneSetPieceTriggerKind.ZoneEntry;

    public int TriggerTileX { get; init; }

    public int TriggerTileY { get; init; }

    public float TriggerRadius { get; init; }

    public bool OneShot { get; init; } = true;

    public int MaxSpawns { get; init; }

    public IReadOnlyList<ZoneSetPieceSpawnDefinition> Spawns { get; init; } = Array.Empty<ZoneSetPieceSpawnDefinition>();

    public ZoneSetPieceRewardDefinition Reward { get; init; } = new();
}

/// <summary>One portal of a zone: its map tile and the zone and entry tag the player arrives at.</summary>
public sealed class ZonePortalDefinition
{
    public ZonePortalDefinition(
        int tileX,
        int tileY,
        string targetZoneId,
        string targetEntryTag,
        bool requiresInteract,
        string prerequisiteQuestId = "",
        string[][]? prerequisiteItemGroups = null)
    {
        TileX = tileX;
        TileY = tileY;
        TargetZoneId = targetZoneId ?? string.Empty;
        TargetEntryTag = targetEntryTag ?? string.Empty;
        RequiresInteract = requiresInteract;
        PrerequisiteQuestId = prerequisiteQuestId ?? string.Empty;
        PrerequisiteItemGroups = CopyItemGroups(prerequisiteItemGroups);
    }

    private static string[][] CopyItemGroups(string[][]? source)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<string[]>();
        }

        List<string[]> groups = new(source.Length);

        for (int i = 0; i < source.Length; i++)
        {
            string[]? group = source[i];

            if (group is null || group.Length == 0)
            {
                continue;
            }

            List<string> ids = new(group.Length);

            for (int j = 0; j < group.Length; j++)
            {
                if (!string.IsNullOrWhiteSpace(group[j]))
                {
                    ids.Add(group[j].Trim());
                }
            }

            if (ids.Count > 0)
            {
                groups.Add(ids.ToArray());
            }
        }

        return groups.ToArray();
    }

    public int TileX { get; }

    public int TileY { get; }

    /// <summary>Zone the portal moves the player to.</summary>
    public string TargetZoneId { get; }

    /// <summary>Entry tag of the target zone; empty means <c>default</c>.</summary>
    public string TargetEntryTag { get; }

    /// <summary>True for doors and gates that need the interact key.</summary>
    public bool RequiresInteract { get; }

    /// <summary>Optional prerequisite quest id that seals the portal until completed (T11.5).</summary>
    public string PrerequisiteQuestId { get; }

    /// <summary>Item-seal groups (T19.2): every group needs at least one carried item id.</summary>
    public string[][] PrerequisiteItemGroups { get; }
}

/// <summary>One named quest giver of a zone, placed at its map tile.</summary>
public sealed class ZoneNpcDefinition
{
    public ZoneNpcDefinition(
        string npcId,
        string nameKey,
        string questId,
        int tileX,
        int tileY,
        string? idleChatterKey = null,
        string? shopId = null,
        int? secondaryTileX = null,
        int? secondaryTileY = null,
        Vector2? workFacing = null,
        float pauseDuration = 0f,
        IReadOnlyList<NpcFlagDialogueVariant>? flagDialogue = null)
    {
        NpcId = npcId ?? string.Empty;
        NameKey = nameKey ?? string.Empty;
        QuestId = questId ?? string.Empty;
        TileX = tileX;
        TileY = tileY;
        IdleChatterKey = idleChatterKey ?? string.Empty;
        ShopId = shopId ?? string.Empty;
        SecondaryTileX = secondaryTileX;
        SecondaryTileY = secondaryTileY;
        WorkFacing = workFacing;
        PauseDuration = pauseDuration;
        FlagDialogue = flagDialogue ?? Array.Empty<NpcFlagDialogueVariant>();
    }

    public string NpcId { get; }

    /// <summary>Localization key of the NPC name, for example <c>npc.warden.name</c>.</summary>
    public string NameKey { get; }

    /// <summary>Quest the NPC offers; empty means the NPC only talks.</summary>
    public string QuestId { get; }

    /// <summary>Localization key of the idle rumor shown when the NPC has no quest (T14.3).</summary>
    public string IdleChatterKey { get; }

    /// <summary>Shop hosted by this NPC; empty when the NPC is not a merchant (T14.3).</summary>
    public string ShopId { get; }

    public int TileX { get; }

    public int TileY { get; }

    /// <summary>Optional routine waypoint tile the NPC walks to; null keeps the NPC at its workstation (T15.4).</summary>
    public int? SecondaryTileX { get; }

    public int? SecondaryTileY { get; }

    /// <summary>Optional facing direction while working; null uses the default forward facing (T15.4).</summary>
    public Vector2? WorkFacing { get; }

    /// <summary>Seconds the NPC works before walking its routine; zero uses the system default (T15.4).</summary>
    public float PauseDuration { get; }

    /// <summary>Flag-gated idle dialogue lines in data order (T23.2).</summary>
    public IReadOnlyList<NpcFlagDialogueVariant> FlagDialogue { get; }
}

/// <summary>One campfire of a zone, placed at its map tile.</summary>
public sealed class ZoneCampfireDefinition
{
    public ZoneCampfireDefinition(string campfireId, int tileX, int tileY)
    {
        CampfireId = campfireId ?? string.Empty;
        TileX = tileX;
        TileY = tileY;
    }

    public string CampfireId { get; }

    public int TileX { get; }

    public int TileY { get; }
}

/// <summary>One interactive world prop of a zone, placed at its map tile (T8.1).</summary>
public sealed class ZonePropDefinition
{
    public ZonePropDefinition(
        WorldPropKind kind,
        int tileX,
        int tileY,
        string shortcutId = "",
        Vector2 lockedSide = default,
        string loreKey = "",
        float effectRadius = 0f,
        string archetypeId = "")
    {
        Kind = kind;
        TileX = tileX;
        TileY = tileY;
        ShortcutId = shortcutId ?? string.Empty;
        LockedSide = lockedSide;
        LoreKey = loreKey ?? string.Empty;
        EffectRadius = effectRadius;
        ArchetypeId = archetypeId ?? string.Empty;
    }

    public WorldPropKind Kind { get; }

    public int TileX { get; }

    public int TileY { get; }

    /// <summary>Stable save id of a one-way shortcut gate; empty for other props.</summary>
    public string ShortcutId { get; }

    /// <summary>Direction from a one-way gate toward the permanently blocked side.</summary>
    public Vector2 LockedSide { get; }

    /// <summary>Localization key of the readable text of a lore tablet.</summary>
    public string LoreKey { get; }

    /// <summary>Per-prop radius override in pixels; zero uses the kind default.</summary>
    public float EffectRadius { get; }

    /// <summary>Bestiary archetype taught by a <see cref="WorldPropKind.CorpseClue"/> or <see cref="WorldPropKind.LoreAltar"/> (T8.4).</summary>
    public string ArchetypeId { get; }
}

/// <summary>One explicit non-solid ground scatter sprite of a zone (T15.5).</summary>
public sealed class ZoneDecorDefinition
{
    public ZoneDecorDefinition(string textureKey, int tileX, int tileY)
    {
        TextureKey = textureKey ?? string.Empty;
        TileX = tileX;
        TileY = tileY;
    }

    public string TextureKey { get; }

    public int TileX { get; }

    public int TileY { get; }
}

/// <summary>Kind of solid tactical cover prop placed in a zone (T15.5).</summary>
public enum CoverPropKind
{
    /// <summary>Banded timber crates and barrels.</summary>
    SupplyCrates,

    /// <summary>Ancient deadwood trunk blocking ranged lines of sight.</summary>
    GnarledTree,

    /// <summary>Crumbling bog stone monolith.</summary>
    RuinedPillar,
}

/// <summary>One solid tactical cover prop of a zone, placed at its map tile (T15.5).</summary>
public sealed class ZoneCoverPropDefinition
{
    public ZoneCoverPropDefinition(CoverPropKind kind, int tileX, int tileY)
    {
        Kind = kind;
        TileX = tileX;
        TileY = tileY;
    }

    public CoverPropKind Kind { get; }

    public int TileX { get; }

    public int TileY { get; }
}

/// <summary>World-flag-gated props added to a zone while its flag is set (T23.2).</summary>
public sealed class ZoneFlagVariantDefinition
{
    public string Flag { get; init; } = string.Empty;

    public IReadOnlyList<ZonePropDefinition> Props { get; init; } = Array.Empty<ZonePropDefinition>();

    public IReadOnlyList<ZoneCoverPropDefinition> CoverProps { get; init; } = Array.Empty<ZoneCoverPropDefinition>();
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

    /// <summary>Cyan: portal border or gate.</summary>
    Portal,

    /// <summary>Orange: oil barrel prop (T8.1).</summary>
    OilBarrel,

    /// <summary>Purple: bear trap prop (T8.1).</summary>
    BearTrap,

    /// <summary>White: one-way gate or lore tablet, defined per coordinate in <c>zones.json</c> (T8.1).</summary>
    WorldProp,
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
        Vector2? playerSpawn,
        int portalCount = 0,
        int campfireCount = 0,
        int propCount = 0,
        int coverPropCount = 0)
    {
        WallCount = wallCount;
        EnemyCount = enemyCount;
        NpcCount = npcCount;
        SkippedEnemySpawns = skippedEnemySpawns;
        PlayerSpawn = playerSpawn;
        PortalCount = portalCount;
        CampfireCount = campfireCount;
        PropCount = propCount;
        CoverPropCount = coverPropCount;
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

    /// <summary>Portal entities created from the zone portal definitions.</summary>
    public int PortalCount { get; }

    /// <summary>Campfire entities created from the zone campfire definitions.</summary>
    public int CampfireCount { get; }

    /// <summary>Interactive world prop entities created from markers and zone definitions (T8.1).</summary>
    public int PropCount { get; }

    /// <summary>Solid tactical cover prop entities created from the zone cover prop definitions (T15.5).</summary>
    public int CoverPropCount { get; }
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
    public const string NpcTextureKey = "npc_marker";

    /// <summary>Collider size of the placeholder NPC marker entity.</summary>
    public const int NpcColliderSize = 24;

    /// <summary>Sprite key of every portal; the renderer falls back to a greybox.</summary>
    public const string PortalTextureKey = "world_portal";

    /// <summary>Collider size of a portal trigger in pixels.</summary>
    public const int PortalColliderSize = 48;

    /// <summary>Sprite frame of a portal in pixels; one world tile at the canonical 2 px/u tier (T13.2).</summary>
    public const int PortalSpriteFrameSize = AssetResolution.CharacterWorldFrame;

    /// <summary>Sprite key of every campfire; the renderer falls back to a warm greybox.</summary>
    public const string CampfireTextureKey = "world_campfire";

    /// <summary>Frame size of a campfire sprite in pixels; one world tile at the canonical 2 px/u tier (T13.2).</summary>
    public const int CampfireFrameSize = AssetResolution.CharacterWorldFrame;

    /// <summary>Tint of a campfire, used as the greybox color when the sprite is missing.</summary>
    public static readonly Color CampfireTint = new(240, 150, 60);

    /// <summary>Collider size of a named NPC body in pixels.</summary>
    public const int NamedNpcColliderWidth = 28;

    /// <summary>Collider height of a named NPC body in pixels.</summary>
    public const int NamedNpcColliderHeight = 24;

    /// <summary>Sprite key of the Quartermaster merchant stall workstation (T15.4).</summary>
    public const string MerchantStallTextureKey = "prop_merchant_stall";

    /// <summary>Sprite key of the Moss Witch alchemy table workstation (T15.4).</summary>
    public const string AlchemyTableTextureKey = "prop_alchemy_table";

    /// <summary>Sprite key of the Warden guard post workstation (T15.4).</summary>
    public const string GuardPostTextureKey = "prop_guard_post";

    /// <summary>Default walk speed of a camp NPC routine in pixels per second (T15.4).</summary>
    public const float NpcRoutineWalkSpeed = 42f;

    /// <summary>Default seconds a camp NPC works before walking its routine (T15.4).</summary>
    public const float NpcRoutinePauseDuration = 5f;

    /// <summary>Default radius in pixels of the lit lantern light circle when the data omits it (T6.5).</summary>
    public const float DefaultLanternLightRadius = 260f;

    /// <summary>Default radius in pixels of the unlit visibility halo when the data omits it (T6.5).</summary>
    public const float DefaultUnlitLightRadius = 90f;

    /// <summary>Sprite key of a bear trap prop (T8.1); the renderer falls back to a greybox.</summary>
    public const string BearTrapTextureKey = "prop_bear_trap";

    /// <summary>Sprite key of an oil barrel prop (T8.1).</summary>
    public const string OilBarrelTextureKey = "prop_oil_barrel";

    /// <summary>Sprite key of a one-way gate prop (T8.1).</summary>
    public const string OneWayGateTextureKey = "prop_one_way_gate";

    /// <summary>Sprite key of a lore tablet prop (T8.1).</summary>
    public const string LoreTabletTextureKey = "prop_lore_tablet";

    /// <summary>Sprite key of a corpse clue prop (T8.4); the renderer falls back to a greybox.</summary>
    public const string CorpseClueTextureKey = "prop_corpse_clue";

    /// <summary>Sprite key of a lore altar prop (T8.4); the renderer falls back to a greybox.</summary>
    public const string LoreAltarTextureKey = "prop_lore_altar";

    /// <summary>Sprite key of the Ashen Brazier of the Trial of Ash (T21.3); reuses the campfire sprite.</summary>
    public const string TrialBrazierTextureKey = "world_campfire";

    /// <summary>Default interaction range of the Ashen Brazier in pixels (T21.3).</summary>
    public const float DefaultTrialBrazierRadius = 72f;

    /// <summary>Sprite key of the Sparring Post of the camp training ground (T26.6); reuses the gnarled-tree prop.</summary>
    public const string TrainingPostTextureKey = "prop_gnarled_tree";

    /// <summary>Default interaction range of the Sparring Post in pixels (T26.6).</summary>
    public const float DefaultTrainingPostRadius = 72f;

    /// <summary>Sprite key of the camp cobble and straw ground scatter (T15.5).</summary>
    public const string DecorCampCobblesTextureKey = "decor_camp_cobbles";

    /// <summary>Sprite key of the mossy tree root ground scatter (T15.5).</summary>
    public const string DecorWoodsRootsTextureKey = "decor_woods_roots";

    /// <summary>Sprite key of the half-sunken bone ground scatter (T15.5).</summary>
    public const string DecorSwampBonesTextureKey = "decor_swamp_bones";

    /// <summary>Sprite key of the supply crate cover prop (T15.5).</summary>
    public const string SupplyCratesTextureKey = "prop_supply_crates";

    /// <summary>Sprite key of the gnarled dead tree cover prop (T15.5).</summary>
    public const string GnarledTreeTextureKey = "prop_gnarled_tree";

    /// <summary>Sprite key of the ruined pillar cover prop (T15.5).</summary>
    public const string RuinedPillarTextureKey = "prop_ruined_pillar";

    /// <summary>World width of the solid cover prop collider (T15.5).</summary>
    public const int CoverPropColliderWidth = 36;

    /// <summary>World height of the solid cover prop collider (T15.5).</summary>
    public const int CoverPropColliderHeight = 32;

    /// <summary>Sprite frame of a cover prop in world units; one world tile at the canonical 2 px/u tier (T15.5).</summary>
    public const int CoverPropSpriteFrameSize = AssetResolution.CharacterWorldFrame;

    /// <summary>Percent of eligible open floor tiles that receive deterministic scatter (T15.5).</summary>
    public const int FloorScatterPercent = 12;

    /// <summary>Default interaction range of a corpse clue or lore altar in pixels (T8.4).</summary>
    public const float DefaultInspectionRadius = 72f;

    /// <summary>Default trigger radius of a bear trap in pixels (T8.1).</summary>
    public const float DefaultBearTrapRadius = 24f;

    /// <summary>Default explosion radius of an oil barrel in pixels (T8.1).</summary>
    public const float DefaultOilBarrelRadius = 110f;

    /// <summary>Default interaction range of a one-way gate in pixels (T8.1).</summary>
    public const float DefaultOneWayGateRadius = 72f;

    /// <summary>Default interaction range of a lore tablet in pixels (T8.1).</summary>
    public const float DefaultLoreTabletRadius = 48f;

    /// <summary>Hard cap on enemies one set-piece may spawn (T23.3).</summary>
    public const int MaxSetPieceSpawns = 6;

    /// <summary>Default proximity trigger radius in pixels of a set-piece (T23.3).</summary>
    public const float DefaultSetPieceProximityRadius = 96f;

    /// <summary>Default interaction trigger radius in pixels of a set-piece (T23.3).</summary>
    public const float DefaultSetPieceInteractionRadius = 72f;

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
            biomeTags,
            definition.AmbientDarkness,
            definition.LanternLightRadius,
            definition.UnlitLightRadius,
            definition.UnlitDreadMultiplier);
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
        Action<string>? warningSink = null,
        int newGamePlusCycle = 0,
        bool allowBoss = true,
        VowEffects vowEffects = default,
        bool ecologyShiftActive = false,
        QuestService? quests = null,
        IReadOnlyDictionary<string, EliteAffixDefinition>? eliteAffixes = null)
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
        bool hasNamedNpcs = zone.Npcs.Count > 0;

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
        IReadOnlyDictionary<EnemyArchetype, int> spawnWeights = BuildSpawnWeights(zone, ecologyShiftActive);

        if (!zone.IsSafe && layout.CountSpawns(ZoneSpawnKind.Enemy) > 0)
        {
            candidates = BuildSpawnCandidates(zone, enemies, spawnWeights);

            if (candidates.Count == 0)
            {
                warn($"Zone '{zone.Id}' has enemy spawns but no enemy matches its biomes or archetype weights; enemies are skipped.");
            }
        }

        int portalCount = SpawnPortals(entities, zone, layout, warn);
        int campfireCount = SpawnCampfires(entities, zone, layout, warn);
        int propCount = SpawnWorldProps(entities, zone, layout, warn);
        propCount += SpawnShrines(entities, zone, layout, warn);
        propCount += SpawnEcologyTraces(entities, zone, layout, warn, ecologyShiftActive);
        propCount += SpawnFlagVariantProps(entities, zone, layout, warn, quests);
        int coverPropCount = SpawnCoverProps(entities, zone, layout, warn);
        coverPropCount += SpawnFlagVariantCoverProps(entities, zone, layout, warn, quests);
        npcCount += SpawnNamedNpcs(entities, zone, layout, warn);

        Random rng = random ?? new Random(GetZoneSeed(zone.Id));
        List<int> spawnedEnemies = new();
        ReadOnlySpan<ZoneSpawnPoint> spawns = layout.Spawns;
        EnemyDefinition? bossDefinition = null;
        int bossSpawnIndex = -1;

        if (allowBoss
            && !zone.IsSafe
            && !string.IsNullOrWhiteSpace(zone.BossEnemyId)
            && enemies.TryGetValue(zone.BossEnemyId, out EnemyDefinition? foundBoss)
            && IsEligibleForZone(zone, foundBoss))
        {
            bossDefinition = foundBoss;
            bossSpawnIndex = PickBossSpawnIndex(spawns);
        }

        for (int i = 0; i < spawns.Length; i++)
        {
            ZoneSpawnPoint spawn = spawns[i];

            switch (spawn.Kind)
            {
                case ZoneSpawnKind.Player:
                    playerSpawn ??= spawn.Position;
                    break;

                case ZoneSpawnKind.Enemy:
                    if (i == bossSpawnIndex && bossDefinition is not null)
                    {
                        DataLoader.SpawnEnemy(entities, bossDefinition, spawn.Position, newGamePlusCycle, vowEffects: vowEffects);
                        enemyCount++;
                        break;
                    }

                    if (zone.IsSafe || candidates is null || candidates.Count == 0)
                    {
                        skippedEnemySpawns++;
                        break;
                    }

                    EnemyDefinition definition = PickWeighted(candidates, spawnWeights, rng);
                    spawnedEnemies.Add(DataLoader.SpawnEnemy(entities, definition, spawn.Position, newGamePlusCycle, vowEffects: vowEffects));
                    enemyCount++;
                    break;

                case ZoneSpawnKind.Npc:
                    // Named NPCs from the zone data replace the generic yellow markers.
                    if (hasNamedNpcs)
                    {
                        break;
                    }

                    SpawnNpcMarker(entities, spawn.Position);
                    npcCount++;
                    break;

                case ZoneSpawnKind.Portal:
                    // Cyan pixels only report a portal border; the target comes from `zones.json`.
                    break;

                case ZoneSpawnKind.OilBarrel:
                case ZoneSpawnKind.BearTrap:
                    // Decoded by SpawnWorldProps together with the prop definitions.
                    break;

                case ZoneSpawnKind.WorldProp:
                    // White pixels are resolved per coordinate by the zone prop definitions.
                    break;
            }
        }

        MarkElites(entities, spawnedEnemies, rng, eliteAffixes ?? AffixLoader.Shipped);

        return new ZoneSpawnResult(
            wallCount,
            enemyCount,
            npcCount,
            skippedEnemySpawns,
            playerSpawn,
            portalCount,
            campfireCount,
            propCount,
            coverPropCount);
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
        return BuildSpawnCandidates(zone, enemies, zone.EnemyWeights);
    }

    /// <summary>Enemy definitions eligible after applying or ignoring the authored zone ecology shift (T23.1).</summary>
    public static List<EnemyDefinition> BuildSpawnCandidates(
        ZoneDefinition zone,
        IReadOnlyDictionary<string, EnemyDefinition> enemies,
        bool ecologyShiftActive)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return BuildSpawnCandidates(zone, enemies, BuildSpawnWeights(zone, ecologyShiftActive));
    }

    /// <summary>
    /// Effective archetype weights of a zone: its baseline <c>enemyWeights</c>, optionally adjusted by the active
    /// ecology shift delta and clamped to zero. Allocates only for the spawn path (T23.1).
    /// </summary>
    public static Dictionary<EnemyArchetype, int> BuildSpawnWeights(ZoneDefinition zone, bool ecologyShiftActive)
    {
        ArgumentNullException.ThrowIfNull(zone);

        Dictionary<EnemyArchetype, int> weights = new(zone.EnemyWeights.Count + 3);

        foreach (KeyValuePair<EnemyArchetype, int> pair in zone.EnemyWeights)
        {
            weights[pair.Key] = pair.Value;
        }

        if (!ecologyShiftActive || zone.Ecology is null)
        {
            return weights;
        }

        foreach (KeyValuePair<EnemyArchetype, int> pair in zone.Ecology.Shift.SpawnTableDelta)
        {
            int current = weights.TryGetValue(pair.Key, out int existing) ? existing : 0;
            weights[pair.Key] = Math.Max(0, current + pair.Value);
        }

        return weights;
    }

    private static List<EnemyDefinition> BuildSpawnCandidates(
        ZoneDefinition zone,
        IReadOnlyDictionary<string, EnemyDefinition> enemies,
        IReadOnlyDictionary<EnemyArchetype, int> weights)
    {
        ArgumentNullException.ThrowIfNull(enemies);

        List<EnemyDefinition> candidates = new();

        foreach (KeyValuePair<string, EnemyDefinition> pair in enemies)
        {
            EnemyDefinition definition = pair.Value;

            if (definition is not null
                && IsEligibleForZone(zone, definition, weights)
                && !string.Equals(definition.Id, zone.BossEnemyId, StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(definition);
            }
        }

        candidates.Sort(_candidateComparison);
        return candidates;
    }

    /// <summary>Flags one or two spawned enemies of a hostile zone as elites (T8.4) and rolls one authored
    /// affix for each elite (T26.1). The boss is never in <paramref name="spawnedEnemies"/>.</summary>
    private static void MarkElites(
        EntityManager entities,
        List<int> spawnedEnemies,
        Random rng,
        IReadOnlyDictionary<string, EliteAffixDefinition> affixes)
    {
        if (spawnedEnemies.Count == 0)
        {
            return;
        }

        int eliteCount = spawnedEnemies.Count == 1 ? 1 : 1 + rng.Next(2);
        eliteCount = Math.Min(eliteCount, spawnedEnemies.Count);
        int marked = 0;

        while (marked < eliteCount && spawnedEnemies.Count > 0)
        {
            int pick = rng.Next(spawnedEnemies.Count);
            int eliteId = spawnedEnemies[pick];
            spawnedEnemies[pick] = spawnedEnemies[^1];
            spawnedEnemies.RemoveAt(spawnedEnemies.Count - 1);
            bool hasAi = entities.GetPool<AIComponent>().Contains(eliteId);
            EnemyRole role = hasAi ? entities.GetPool<AIComponent>().Get(eliteId).Role : EnemyRole.Boss;

            if (role == EnemyRole.Boss || entities.GetPool<BossComponent>().Contains(eliteId))
            {
                continue;
            }

            EliteAffixDefinition? affix = SelectAffix(role, affixes, rng);
            DataLoader.MakeElite(entities, eliteId, affix);
            marked++;
        }
    }

    /// <summary>
    /// Deterministically picks at most one affix for an elite of <paramref name="role"/>: affixes are sorted by
    /// id, filtered by role, and rolled by weighted <see cref="EliteAffixDefinition.Chance"/>. Bosses and roles
    /// with no matching affix return <c>null</c>. Called only at spawn time.
    /// </summary>
    public static EliteAffixDefinition? SelectAffix(
        EnemyRole role,
        IReadOnlyDictionary<string, EliteAffixDefinition> affixes,
        Random rng)
    {
        ArgumentNullException.ThrowIfNull(affixes);
        ArgumentNullException.ThrowIfNull(rng);

        if (role == EnemyRole.Boss || affixes.Count == 0)
        {
            return null;
        }

        List<EliteAffixDefinition> eligible = new(affixes.Count);

        foreach (EliteAffixDefinition affix in affixes.Values)
        {
            if (affix is null
                || !(affix.Chance > 0f)
                || !affix.Tags.Contains(AffixLoader.EliteTag, StringComparer.OrdinalIgnoreCase)
                || !affix.Roles.Contains(role))
            {
                continue;
            }

            eligible.Add(affix);
        }

        if (eligible.Count == 0)
        {
            return null;
        }

        eligible.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Id, right.Id));
        double total = 0d;

        for (int i = 0; i < eligible.Count; i++)
        {
            total += eligible[i].Chance;
        }

        double roll = rng.NextDouble() * total;

        for (int i = 0; i < eligible.Count; i++)
        {
            if (roll < eligible[i].Chance)
            {
                return eligible[i];
            }

            roll -= eligible[i].Chance;
        }

        return eligible[^1];
    }

    /// <summary>Picks the enemy spawn farthest from the player spawn for the zone boss, or the first one.</summary>
    private static int PickBossSpawnIndex(ReadOnlySpan<ZoneSpawnPoint> spawns)
    {
        Vector2 playerSpawn = Vector2.Zero;
        bool hasPlayerSpawn = false;

        for (int i = 0; i < spawns.Length; i++)
        {
            if (spawns[i].Kind == ZoneSpawnKind.Player)
            {
                playerSpawn = spawns[i].Position;
                hasPlayerSpawn = true;
                break;
            }
        }

        int bestIndex = -1;
        float bestDistanceSquared = -1f;

        for (int i = 0; i < spawns.Length; i++)
        {
            if (spawns[i].Kind != ZoneSpawnKind.Enemy)
            {
                continue;
            }

            float distanceSquared = hasPlayerSpawn
                ? Vector2.DistanceSquared(playerSpawn, spawns[i].Position)
                : 0f;

            if (distanceSquared > bestDistanceSquared)
            {
                bestDistanceSquared = distanceSquared;
                bestIndex = i;
            }
        }

        return bestIndex;
    }

    /// <summary>True when the zone weight of the enemy archetype is positive and the biome tags overlap.</summary>
    public static bool IsEligibleForZone(ZoneDefinition zone, EnemyDefinition enemy)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return IsEligibleForZone(zone, enemy, zone.EnemyWeights);
    }

    private static bool IsEligibleForZone(
        ZoneDefinition zone,
        EnemyDefinition enemy,
        IReadOnlyDictionary<EnemyArchetype, int> weights)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(enemy);

        if (!weights.TryGetValue(enemy.Archetype, out int weight) || weight <= 0)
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

    private static EnemyDefinition PickWeighted(
        List<EnemyDefinition> candidates,
        IReadOnlyDictionary<EnemyArchetype, int> weights,
        Random random)
    {
        int totalWeight = 0;

        for (int i = 0; i < candidates.Count; i++)
        {
            totalWeight += weights[candidates[i].Archetype];
        }

        int roll = random.Next(totalWeight);

        for (int i = 0; i < candidates.Count; i++)
        {
            roll -= weights[candidates[i].Archetype];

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

    /// <summary>Creates one trigger entity per portal definition, at the tile center of the definition.</summary>
    private static int SpawnPortals(EntityManager entities, ZoneDefinition zone, ZoneMapLayout layout, Action<string> warn)
    {
        int count = 0;

        for (int i = 0; i < zone.Portals.Count; i++)
        {
            ZonePortalDefinition portal = zone.Portals[i];

            if (string.IsNullOrWhiteSpace(portal.TargetZoneId))
            {
                warn($"Zone '{zone.Id}' portal at ({portal.TileX}, {portal.TileY}) has no target zone; it is skipped.");
                continue;
            }

            int entity = entities.CreateEntity();
            Vector2 center = GetSpawnCenter(layout, portal.TileX, portal.TileY);

            entities.AddComponent(entity, new TransformComponent(center));
            entities.AddComponent(entity, new ColliderComponent(PortalColliderSize, PortalColliderSize, isSolid: false));
            entities.AddComponent(entity, new SpriteComponent(
                PortalTextureKey,
                new Point(PortalSpriteFrameSize, PortalSpriteFrameSize),
                Color.White));
            entities.AddComponent(entity, new ZonePortalComponent(
                portal.TargetZoneId,
                portal.TargetEntryTag,
                portal.RequiresInteract,
                portal.PrerequisiteQuestId,
                portal.PrerequisiteItemGroups));
            count++;
        }

        return count;
    }

    /// <summary>Creates one campfire entity per campfire definition, bound to the zone it belongs to.</summary>
    private static int SpawnCampfires(EntityManager entities, ZoneDefinition zone, ZoneMapLayout layout, Action<string> warn)
    {
        int count = 0;

        for (int i = 0; i < zone.Campfires.Count; i++)
        {
            ZoneCampfireDefinition campfire = zone.Campfires[i];

            if (string.IsNullOrWhiteSpace(campfire.CampfireId))
            {
                warn($"Zone '{zone.Id}' has a campfire without an id; it is skipped.");
                continue;
            }

            int entity = entities.CreateEntity();
            Vector2 center = GetSpawnCenter(layout, campfire.TileX, campfire.TileY);

            entities.AddComponent(entity, new TransformComponent(center));
            entities.AddComponent(entity, new FactionComponent(Faction.NeutralNPC));
            entities.AddComponent(entity, new SpriteComponent(
                CampfireTextureKey,
                new Point(CampfireFrameSize, CampfireFrameSize),
                CampfireTint));
            entities.AddComponent(entity, new CampfireComponent(campfire.CampfireId, zone.Id));
            count++;
        }

        return count;
    }

    /// <summary>Creates the interactive props of the zone from layout markers and per-coordinate definitions (T8.1).</summary>
    private static int SpawnWorldProps(EntityManager entities, ZoneDefinition zone, ZoneMapLayout layout, Action<string> warn)
    {
        int count = 0;
        ReadOnlySpan<ZoneSpawnPoint> spawns = layout.Spawns;

        for (int i = 0; i < spawns.Length; i++)
        {
            ZoneSpawnPoint spawn = spawns[i];

            if (spawn.Kind == ZoneSpawnKind.OilBarrel)
            {
                if (HasDefinedProp(zone, spawn.PixelX, spawn.PixelY))
                {
                    continue;
                }

                CreateWorldProp(entities, WorldPropKind.OilBarrel, spawn.Position, string.Empty, Vector2.Zero, string.Empty, 0f, string.Empty, zone.Id, spawn.PixelX, spawn.PixelY);
                count++;
            }
            else if (spawn.Kind == ZoneSpawnKind.BearTrap)
            {
                if (HasDefinedProp(zone, spawn.PixelX, spawn.PixelY))
                {
                    continue;
                }

                CreateWorldProp(entities, WorldPropKind.BearTrap, spawn.Position, string.Empty, Vector2.Zero, string.Empty, 0f, string.Empty, zone.Id, spawn.PixelX, spawn.PixelY);
                count++;
            }
            else if (spawn.Kind == ZoneSpawnKind.WorldProp && !HasDefinedProp(zone, spawn.PixelX, spawn.PixelY))
            {
                warn($"Zone '{zone.Id}' has a white prop marker at ({spawn.PixelX}, {spawn.PixelY}) with no matching prop definition; it is skipped.");
            }
        }

        for (int i = 0; i < zone.Props.Count; i++)
        {
            ZonePropDefinition prop = zone.Props[i];
            Vector2 center = GetSpawnCenter(layout, prop.TileX, prop.TileY);
            CreateWorldProp(entities, prop.Kind, center, prop.ShortcutId, prop.LockedSide, prop.LoreKey, prop.EffectRadius, prop.ArchetypeId, zone.Id, prop.TileX, prop.TileY);
            count++;
        }

        return count;
    }

    /// <summary>Spawns every wayside shrine of the zone as a lore altar prop keyed by its shrine id (T26.4).</summary>
    private static int SpawnShrines(EntityManager entities, ZoneDefinition zone, ZoneMapLayout layout, Action<string> warn)
    {
        int count = 0;

        for (int i = 0; i < zone.Shrines.Count; i++)
        {
            ShrineDefinition shrine = zone.Shrines[i];

            if (layout.GetTile(shrine.TileX, shrine.TileY) != ZoneTile.Floor)
            {
                warn($"Zone '{zone.Id}' shrine '{shrine.Id}' at ({shrine.TileX}, {shrine.TileY}) is not on a floor tile; it is skipped.");
                continue;
            }

            Vector2 center = GetSpawnCenter(layout, shrine.TileX, shrine.TileY);
            CreateWorldProp(entities, WorldPropKind.Shrine, center, shrine.Id, Vector2.Zero, string.Empty, 0f, string.Empty, zone.Id, shrine.TileX, shrine.TileY);
            count++;
        }

        return count;
    }

    /// <summary>
    /// Spawns the trace props of the active authored ecology shift through the regular world-prop spawner (T23.1).
    /// Invalid, duplicate or reserved tiles are skipped with a warning so a bad data edit never blocks a spawn.
    /// </summary>
    private static int SpawnEcologyTraces(
        EntityManager entities,
        ZoneDefinition zone,
        ZoneMapLayout layout,
        Action<string> warn,
        bool ecologyShiftActive)
    {
        if (!ecologyShiftActive || zone.Ecology is null)
        {
            return 0;
        }

        IReadOnlyList<ZonePropDefinition> traces = zone.Ecology.Shift.TraceProps;

        if (traces.Count == 0)
        {
            return 0;
        }

        int count = 0;

        for (int i = 0; i < traces.Count; i++)
        {
            ZonePropDefinition prop = traces[i];

            if (layout.GetTile(prop.TileX, prop.TileY) != ZoneTile.Floor)
            {
                warn($"Zone '{zone.Id}' ecology trace prop at ({prop.TileX}, {prop.TileY}) is not on a floor tile; it is skipped.");
                continue;
            }

            if (HasDefinedProp(zone, prop.TileX, prop.TileY)
                || HasTracePropAt(traces, i, prop.TileX, prop.TileY)
                || IsReservedTraceTile(zone, prop.TileX, prop.TileY))
            {
                warn($"Zone '{zone.Id}' ecology trace prop at ({prop.TileX}, {prop.TileY}) overlaps another prop or marker; it is skipped.");
                continue;
            }

            Vector2 center = GetSpawnCenter(layout, prop.TileX, prop.TileY);
            CreateWorldProp(entities, prop.Kind, center, prop.ShortcutId, prop.LockedSide, prop.LoreKey, prop.EffectRadius, prop.ArchetypeId, zone.Id, prop.TileX, prop.TileY);
            count++;
        }

        return count;
    }

    /// <summary>Spawns world props of every flag variant whose flag is set through the regular world-prop spawner (T23.2).</summary>
    private static int SpawnFlagVariantProps(
        EntityManager entities,
        ZoneDefinition zone,
        ZoneMapLayout layout,
        Action<string> warn,
        QuestService? quests)
    {
        if (quests is null || zone.FlagVariants.Count == 0)
        {
            return 0;
        }

        int count = 0;
        List<(int X, int Y)> spawned = new();

        for (int v = 0; v < zone.FlagVariants.Count; v++)
        {
            ZoneFlagVariantDefinition variant = zone.FlagVariants[v];

            if (!quests.HasWorldFlag(variant.Flag))
            {
                continue;
            }

            IReadOnlyList<ZonePropDefinition> props = variant.Props;

            for (int i = 0; i < props.Count; i++)
            {
                ZonePropDefinition prop = props[i];

                if (layout.GetTile(prop.TileX, prop.TileY) != ZoneTile.Floor)
                {
                    warn($"Zone '{zone.Id}' flag variant '{variant.Flag}' prop at ({prop.TileX}, {prop.TileY}) is not on a floor tile; it is skipped.");
                    continue;
                }

                if (HasDefinedProp(zone, prop.TileX, prop.TileY)
                    || HasCoverPropAt(zone, prop.TileX, prop.TileY)
                    || IsReservedTraceTile(zone, prop.TileX, prop.TileY)
                    || ContainsTile(spawned, prop.TileX, prop.TileY))
                {
                    warn($"Zone '{zone.Id}' flag variant '{variant.Flag}' prop at ({prop.TileX}, {prop.TileY}) overlaps another prop or marker; it is skipped.");
                    continue;
                }

                Vector2 center = GetSpawnCenter(layout, prop.TileX, prop.TileY);
                CreateWorldProp(entities, prop.Kind, center, prop.ShortcutId, prop.LockedSide, prop.LoreKey, prop.EffectRadius, prop.ArchetypeId, zone.Id, prop.TileX, prop.TileY);
                spawned.Add((prop.TileX, prop.TileY));
                count++;
            }
        }

        return count;
    }

    /// <summary>Spawns solid cover props of every active flag variant on validated open floor tiles (T23.2).</summary>
    private static int SpawnFlagVariantCoverProps(
        EntityManager entities,
        ZoneDefinition zone,
        ZoneMapLayout layout,
        Action<string> warn,
        QuestService? quests)
    {
        if (quests is null || zone.FlagVariants.Count == 0)
        {
            return 0;
        }

        int count = 0;
        List<(int X, int Y)> spawned = new();

        for (int v = 0; v < zone.FlagVariants.Count; v++)
        {
            ZoneFlagVariantDefinition variant = zone.FlagVariants[v];

            if (!quests.HasWorldFlag(variant.Flag))
            {
                continue;
            }

            IReadOnlyList<ZoneCoverPropDefinition> covers = variant.CoverProps;

            for (int i = 0; i < covers.Count; i++)
            {
                ZoneCoverPropDefinition cover = covers[i];
                int x = cover.TileX;
                int y = cover.TileY;

                if (layout.GetTile(x, y) != ZoneTile.Floor)
                {
                    warn($"Zone '{zone.Id}' flag variant '{variant.Flag}' cover prop at ({x}, {y}) is not on a floor tile; it is skipped.");
                    continue;
                }

                if (IsReservedFloorTile(zone, layout, x, y)
                    || IsNarrowChokepoint(layout, x, y)
                    || HasCoverPropAt(zone, x, y)
                    || HasActiveFlagPropAt(zone, quests, x, y)
                    || ContainsTile(spawned, x, y))
                {
                    warn($"Zone '{zone.Id}' flag variant '{variant.Flag}' cover prop at ({x}, {y}) overlaps a marker, chokepoint or prop; it is skipped.");
                    continue;
                }

                int entity = entities.CreateEntity();
                entities.AddComponent(entity, new TransformComponent(layout.GetTileCenter(x, y)));
                entities.AddComponent(entity, new ColliderComponent(CoverPropColliderWidth, CoverPropColliderHeight, isSolid: true));
                entities.AddComponent(entity, new SpriteComponent(
                    GetCoverPropTextureKey(cover.Kind),
                    new Point(CoverPropSpriteFrameSize, CoverPropSpriteFrameSize),
                    Color.White));
                spawned.Add((x, y));
                count++;
            }
        }

        return count;
    }

    private static bool HasActiveFlagPropAt(ZoneDefinition zone, QuestService quests, int tileX, int tileY)
    {
        for (int v = 0; v < zone.FlagVariants.Count; v++)
        {
            ZoneFlagVariantDefinition variant = zone.FlagVariants[v];

            if (!quests.HasWorldFlag(variant.Flag))
            {
                continue;
            }

            IReadOnlyList<ZonePropDefinition> props = variant.Props;

            for (int i = 0; i < props.Count; i++)
            {
                if (props[i].TileX == tileX && props[i].TileY == tileY)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ContainsTile(List<(int X, int Y)> tiles, int tileX, int tileY)
    {
        for (int i = 0; i < tiles.Count; i++)
        {
            if (tiles[i].X == tileX && tiles[i].Y == tileY)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasTracePropAt(IReadOnlyList<ZonePropDefinition> traces, int beforeIndex, int tileX, int tileY)
    {
        for (int i = 0; i < beforeIndex; i++)
        {
            if (traces[i].TileX == tileX && traces[i].TileY == tileY)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsReservedTraceTile(ZoneDefinition zone, int tileX, int tileY)
    {
        for (int i = 0; i < zone.Portals.Count; i++)
        {
            if (zone.Portals[i].TileX == tileX && zone.Portals[i].TileY == tileY)
            {
                return true;
            }
        }

        for (int i = 0; i < zone.Campfires.Count; i++)
        {
            if (zone.Campfires[i].TileX == tileX && zone.Campfires[i].TileY == tileY)
            {
                return true;
            }
        }

        for (int i = 0; i < zone.Npcs.Count; i++)
        {
            if (zone.Npcs[i].TileX == tileX && zone.Npcs[i].TileY == tileY)
            {
                return true;
            }
        }

        foreach (KeyValuePair<string, Point> entry in zone.EntryPoints)
        {
            if (entry.Value.X == tileX && entry.Value.Y == tileY)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Builds the non-solid ground scatter of a zone: explicit <c>decor</c> entries plus deterministic seeded
    /// scatter on open floor tiles away from portals, campfires, entry points, chokepoints and cover props (T15.5).
    /// </summary>
    public static FloorDecorSprite[] BuildFloorDecor(
        ZoneDefinition zone,
        ZoneMapLayout layout,
        Action<string>? warningSink = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(layout);

        if (layout.IsEmpty)
        {
            return Array.Empty<FloorDecorSprite>();
        }

        Action<string> warn = warningSink ?? DefaultWarningSink;
        List<FloorDecorSprite> decor = new();

        for (int i = 0; i < zone.Decor.Count; i++)
        {
            ZoneDecorDefinition entry = zone.Decor[i];

            if (string.IsNullOrWhiteSpace(entry.TextureKey) || layout.GetTile(entry.TileX, entry.TileY) != ZoneTile.Floor)
            {
                warn($"Zone '{zone.Id}' decor entry at ({entry.TileX}, {entry.TileY}) is not a floor tile or has no texture; it is skipped.");
                continue;
            }

            decor.Add(new FloorDecorSprite(entry.TextureKey.Trim(), layout.GetTileCenter(entry.TileX, entry.TileY)));
        }

        string? scatterKey = GetZoneScatterTextureKey(zone);

        if (scatterKey is null)
        {
            return decor.ToArray();
        }

        uint seed = (uint)GetZoneSeed(zone.Id);
        int width = layout.Width;
        int height = layout.Height;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (layout.GetTile(x, y) != ZoneTile.Floor
                    || IsReservedFloorTile(zone, layout, x, y)
                    || IsNarrowChokepoint(layout, x, y)
                    || HasExplicitDecor(zone, x, y)
                    || HasCoverPropAt(zone, x, y))
                {
                    continue;
                }

                if (HashTile(seed, x, y) % 100u >= (uint)FloorScatterPercent)
                {
                    continue;
                }

                decor.Add(new FloorDecorSprite(scatterKey, layout.GetTileCenter(x, y)));
            }
        }

        return decor.ToArray();
    }

    /// <summary>Creates the solid tactical cover prop entities of the zone on validated open floor tiles (T15.5).</summary>
    private static int SpawnCoverProps(EntityManager entities, ZoneDefinition zone, ZoneMapLayout layout, Action<string> warn)
    {
        int count = 0;

        for (int i = 0; i < zone.CoverProps.Count; i++)
        {
            ZoneCoverPropDefinition cover = zone.CoverProps[i];
            int x = cover.TileX;
            int y = cover.TileY;

            if (layout.GetTile(x, y) != ZoneTile.Floor)
            {
                warn($"Zone '{zone.Id}' cover prop '{cover.Kind}' at ({x}, {y}) is not on a floor tile; it is skipped.");
                continue;
            }

            if (IsReservedFloorTile(zone, layout, x, y))
            {
                warn($"Zone '{zone.Id}' cover prop '{cover.Kind}' at ({x}, {y}) blocks an entry point, portal, campfire or prop; it is skipped.");
                continue;
            }

            if (IsNarrowChokepoint(layout, x, y))
            {
                warn($"Zone '{zone.Id}' cover prop '{cover.Kind}' at ({x}, {y}) sits in a narrow chokepoint; it is skipped.");
                continue;
            }

            int entity = entities.CreateEntity();

            entities.AddComponent(entity, new TransformComponent(layout.GetTileCenter(x, y)));
            entities.AddComponent(entity, new ColliderComponent(CoverPropColliderWidth, CoverPropColliderHeight, isSolid: true));
            entities.AddComponent(entity, new SpriteComponent(
                GetCoverPropTextureKey(cover.Kind),
                new Point(CoverPropSpriteFrameSize, CoverPropSpriteFrameSize),
                Color.White));
            count++;
        }

        return count;
    }

    /// <summary>Sprite key of a cover prop kind (T15.5).</summary>
    public static string GetCoverPropTextureKey(CoverPropKind kind)
    {
        return kind switch
        {
            CoverPropKind.SupplyCrates => SupplyCratesTextureKey,
            CoverPropKind.GnarledTree => GnarledTreeTextureKey,
            CoverPropKind.RuinedPillar => RuinedPillarTextureKey,
            _ => SupplyCratesTextureKey,
        };
    }

    /// <summary>Explains whether a tile is within one tile of a portal, campfire, entry point or world prop.</summary>
    private static bool IsReservedFloorTile(ZoneDefinition zone, ZoneMapLayout layout, int tileX, int tileY)
    {
        for (int i = 0; i < zone.Portals.Count; i++)
        {
            if (IsNearTile(zone.Portals[i].TileX, zone.Portals[i].TileY, tileX, tileY))
            {
                return true;
            }
        }

        for (int i = 0; i < zone.Campfires.Count; i++)
        {
            if (IsNearTile(zone.Campfires[i].TileX, zone.Campfires[i].TileY, tileX, tileY))
            {
                return true;
            }
        }

        foreach (KeyValuePair<string, Point> pair in zone.EntryPoints)
        {
            if (IsNearTile(pair.Value.X, pair.Value.Y, tileX, tileY))
            {
                return true;
            }
        }

        for (int i = 0; i < zone.Props.Count; i++)
        {
            if (IsNearTile(zone.Props[i].TileX, zone.Props[i].TileY, tileX, tileY))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNearTile(int reservedX, int reservedY, int tileX, int tileY)
    {
        return Math.Abs(reservedX - tileX) <= 1 && Math.Abs(reservedY - tileY) <= 1;
    }

    /// <summary>True when an open floor tile has two or fewer walkable cardinal neighbors (a narrow chokepoint).</summary>
    public static bool IsNarrowChokepoint(ZoneMapLayout layout, int tileX, int tileY)
    {
        int walkableNeighbors = 0;

        if (layout.GetTile(tileX + 1, tileY) == ZoneTile.Floor)
        {
            walkableNeighbors++;
        }

        if (layout.GetTile(tileX - 1, tileY) == ZoneTile.Floor)
        {
            walkableNeighbors++;
        }

        if (layout.GetTile(tileX, tileY + 1) == ZoneTile.Floor)
        {
            walkableNeighbors++;
        }

        if (layout.GetTile(tileX, tileY - 1) == ZoneTile.Floor)
        {
            walkableNeighbors++;
        }

        return walkableNeighbors <= 2;
    }

    private static bool HasExplicitDecor(ZoneDefinition zone, int tileX, int tileY)
    {
        for (int i = 0; i < zone.Decor.Count; i++)
        {
            if (zone.Decor[i].TileX == tileX && zone.Decor[i].TileY == tileY)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasCoverPropAt(ZoneDefinition zone, int tileX, int tileY)
    {
        for (int i = 0; i < zone.CoverProps.Count; i++)
        {
            if (zone.CoverProps[i].TileX == tileX && zone.CoverProps[i].TileY == tileY)
            {
                return true;
            }
        }

        return false;
    }

    private static string? GetZoneScatterTextureKey(ZoneDefinition zone)
    {
        if (zone.Id.Contains("Camp", StringComparison.OrdinalIgnoreCase))
        {
            return DecorCampCobblesTextureKey;
        }

        if (zone.Id.Contains("Woods", StringComparison.OrdinalIgnoreCase)
            || zone.Id.Contains("Forest", StringComparison.OrdinalIgnoreCase))
        {
            return DecorWoodsRootsTextureKey;
        }

        if (zone.Id.Contains("Swamp", StringComparison.OrdinalIgnoreCase)
            || zone.Id.Contains("Mire", StringComparison.OrdinalIgnoreCase))
        {
            return DecorSwampBonesTextureKey;
        }

        return null;
    }

    private static uint HashTile(uint seed, int x, int y)
    {
        uint hash = seed ^ ((uint)x * 73856093u) ^ ((uint)y * 19349663u);
        hash ^= hash >> 13;
        hash *= 1274126177u;
        hash ^= hash >> 16;
        return hash;
    }

    private static bool HasDefinedProp(ZoneDefinition zone, int tileX, int tileY)
    {
        for (int i = 0; i < zone.Props.Count; i++)
        {
            if (zone.Props[i].TileX == tileX && zone.Props[i].TileY == tileY)
            {
                return true;
            }
        }

        return false;
    }

    private static int CreateWorldProp(
        EntityManager entities,
        WorldPropKind kind,
        Vector2 center,
        string shortcutId,
        Vector2 lockedSide,
        string loreKey,
        float effectRadius,
        string archetypeId,
        string zoneId,
        int tileX,
        int tileY)
    {
        int entity = entities.CreateEntity();
        int width;
        int height;
        bool solid;
        string textureKey;
        float radius;
        Color tint;

        switch (kind)
        {
            case WorldPropKind.OilBarrel:
                width = 32;
                height = 32;
                solid = true;
                textureKey = OilBarrelTextureKey;
                radius = DefaultOilBarrelRadius;
                tint = new Color(230, 128, 48);
                break;

            case WorldPropKind.OneWayGate:
                width = 48;
                height = 48;
                solid = true;
                textureKey = OneWayGateTextureKey;
                radius = DefaultOneWayGateRadius;
                tint = new Color(150, 140, 160);
                break;

            case WorldPropKind.LoreTablet:
                width = 28;
                height = 32;
                solid = true;
                textureKey = LoreTabletTextureKey;
                radius = DefaultLoreTabletRadius;
                tint = new Color(150, 120, 180);
                break;

            case WorldPropKind.CorpseClue:
                width = 32;
                height = 24;
                solid = false;
                textureKey = CorpseClueTextureKey;
                radius = DefaultInspectionRadius;
                tint = new Color(170, 150, 130);
                break;

            case WorldPropKind.LoreAltar:
                width = 36;
                height = 36;
                solid = true;
                textureKey = LoreAltarTextureKey;
                radius = DefaultInspectionRadius;
                tint = new Color(180, 140, 220);
                break;

            case WorldPropKind.Shrine:
                width = 36;
                height = 36;
                solid = true;
                textureKey = LoreAltarTextureKey;
                radius = DefaultInspectionRadius;
                tint = new Color(196, 156, 224);
                break;

            case WorldPropKind.MerchantStall:
                width = 48;
                height = 36;
                solid = true;
                textureKey = MerchantStallTextureKey;
                radius = 0f;
                tint = Color.White;
                break;

            case WorldPropKind.AlchemyTable:
                width = 48;
                height = 36;
                solid = true;
                textureKey = AlchemyTableTextureKey;
                radius = 0f;
                tint = Color.White;
                break;

            case WorldPropKind.GuardPost:
                width = 48;
                height = 36;
                solid = true;
                textureKey = GuardPostTextureKey;
                radius = 0f;
                tint = Color.White;
                break;

            case WorldPropKind.TrialBrazier:
                width = 32;
                height = 32;
                solid = true;
                textureKey = TrialBrazierTextureKey;
                radius = DefaultTrialBrazierRadius;
                tint = new Color(238, 120, 60);
                break;

            case WorldPropKind.TrainingPost:
                width = 32;
                height = 32;
                solid = true;
                textureKey = TrainingPostTextureKey;
                radius = DefaultTrainingPostRadius;
                tint = new Color(176, 140, 96);
                break;

            default:
                width = 28;
                height = 28;
                solid = false;
                textureKey = BearTrapTextureKey;
                radius = DefaultBearTrapRadius;
                tint = new Color(255, 255, 255, (int)MathF.Round(WorldPropSystem.HiddenAlpha * 255f));
                break;
        }

        if (effectRadius > 0f)
        {
            radius = effectRadius;
        }

        string propId = string.IsNullOrWhiteSpace(shortcutId)
            ? $"{zoneId}:{kind}:{tileX},{tileY}"
            : shortcutId.Trim();

        entities.AddComponent(entity, new TransformComponent(center));
        entities.AddComponent(entity, new ColliderComponent(width, height, isSolid: solid));
        entities.AddComponent(entity, new SpriteComponent(textureKey, new Point(64, 64), tint));
        entities.AddComponent(entity, new WorldPropComponent
        {
            Kind = kind,
            IsTriggered = false,
            IsOpen = false,
            RequiresLightToSpot = kind == WorldPropKind.BearTrap,
            EffectRadius = radius,
            LoreKey = loreKey ?? string.Empty,
            ArchetypeId = archetypeId ?? string.Empty,
            PropId = propId,
            LockedSide = lockedSide,
        });

        return entity;
    }

    /// <summary>Creates the named quest giver entities of the zone, with their data-driven sprites and quest ids.</summary>
    private static int SpawnNamedNpcs(EntityManager entities, ZoneDefinition zone, ZoneMapLayout layout, Action<string> warn)
    {
        int count = 0;

        for (int i = 0; i < zone.Npcs.Count; i++)
        {
            ZoneNpcDefinition npc = zone.Npcs[i];

            if (string.IsNullOrWhiteSpace(npc.NpcId))
            {
                warn($"Zone '{zone.Id}' has an NPC without an id; it is skipped.");
                continue;
            }

            int entity = entities.CreateEntity();
            Vector2 center = GetSpawnCenter(layout, npc.TileX, npc.TileY);
            Vector2 secondary = npc.SecondaryTileX is int secondaryX && npc.SecondaryTileY is int secondaryY
                ? GetSpawnCenter(layout, secondaryX, secondaryY)
                : center;
            Vector2 workFacing = npc.WorkFacing ?? Vector2.UnitY;

            entities.AddComponent(entity, new TransformComponent(center, workFacing));
            entities.AddComponent(entity, new VelocityComponent(NpcRoutineWalkSpeed));
            entities.AddComponent(entity, new FactionComponent(Faction.NeutralNPC));
            entities.AddComponent(entity, new ColliderComponent(
                NamedNpcColliderWidth,
                NamedNpcColliderHeight,
                isSolid: true));
            entities.AddComponent(entity, new SpriteComponent(GetNpcTextureKey(npc.NpcId)));
            entities.AddComponent(entity, new SpriteAnimationComponent(AnimationClip.Idle));
            NpcFlagDialogueVariant[] flagDialogue = ToFlagDialogueArray(npc.FlagDialogue);
            entities.AddComponent(entity, new NPCComponent(
                npc.NpcId,
                npc.NameKey,
                npc.QuestId,
                NPCComponent.DefaultInteractRange,
                npc.IdleChatterKey,
                npc.ShopId,
                flagDialogue));
            entities.AddComponent(entity, new NpcRoutineComponent(
                center,
                secondary,
                workFacing,
                npc.PauseDuration > 0f ? npc.PauseDuration : NpcRoutinePauseDuration,
                NpcRoutineWalkSpeed));
            count++;
        }

        return count;
    }

    private static NpcFlagDialogueVariant[] ToFlagDialogueArray(IReadOnlyList<NpcFlagDialogueVariant> variants)
    {
        if (variants.Count == 0)
        {
            return Array.Empty<NpcFlagDialogueVariant>();
        }

        if (variants is NpcFlagDialogueVariant[] existing)
        {
            return existing;
        }

        NpcFlagDialogueVariant[] copy = new NpcFlagDialogueVariant[variants.Count];

        for (int i = 0; i < variants.Count; i++)
        {
            copy[i] = variants[i];
        }

        return copy;
    }

    /// <summary>Sprite key of a named NPC, for example <c>npc_warden</c>; the renderer falls back to a greybox.</summary>
    public static string GetNpcTextureKey(string npcId)
    {
        return "npc_" + (npcId ?? string.Empty).Trim().ToLowerInvariant();
    }

    /// <summary>Center of a tile, or the layout center when the tile lies outside the map.</summary>
    public static Vector2 GetSpawnCenter(ZoneMapLayout layout, int tileX, int tileY)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (layout.Contains(tileX, tileY))
        {
            return layout.GetTileCenter(tileX, tileY);
        }

        return new Vector2(
            layout.Width * layout.TileSize * 0.5f,
            layout.Height * layout.TileSize * 0.5f);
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

        if (red > 200 && green >= 100 && green <= 160 && blue < 60)
        {
            spawnKind = ZoneSpawnKind.OilBarrel;
        }
        else if (red > 140 && blue > 140 && green < 60)
        {
            spawnKind = ZoneSpawnKind.BearTrap;
        }
        else if (red > 220 && green > 220 && blue > 220)
        {
            spawnKind = ZoneSpawnKind.WorldProp;
        }
        else if (blue > YellowChannelThreshold && green > YellowChannelThreshold && red < StrongChannelValue)
        {
            spawnKind = ZoneSpawnKind.Portal;
        }
        else if (blue > red + ColorChannelMargin && blue > green + ColorChannelMargin && blue > StrongChannelValue)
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
            BossEnemyId = dto.BossEnemyId?.Trim() ?? string.Empty,
            BossRequiredQuestId = dto.BossRequiredQuestId?.Trim() ?? string.Empty,
            AmbientDarkness = Math.Clamp(dto.AmbientDarkness, 0f, 1f),
            LanternLightRadius = dto.LanternLightRadius > 0f ? dto.LanternLightRadius : DefaultLanternLightRadius,
            UnlitLightRadius = dto.UnlitLightRadius > 0f ? dto.UnlitLightRadius : DefaultUnlitLightRadius,
            UnlitDreadMultiplier = dto.UnlitDreadMultiplier > 0f ? dto.UnlitDreadMultiplier : 1f,
            EntryPoints = CopyEntryPoints(dto.EntryPoints, id, path, warn),
            Portals = CopyPortals(dto.Portals, id, path, warn),
            Npcs = CopyNpcs(dto.Npcs, id, path, warn),
            Campfires = CopyCampfires(dto.Campfires, id, path, warn),
            Props = CopyProps(dto.Props, id, path, warn),
            Shrines = CopyShrines(dto.Shrines, id, path, warn),
            Decor = CopyDecor(dto.Decor, id, path, warn),
            CoverProps = CopyCoverProps(dto.CoverProps, id, path, warn),
            Ecology = CopyEcology(dto.Ecology, id, path, warn),
            FlagVariants = CopyFlagVariants(dto.FlagVariants, id, path, warn),
            SetPiece = CopySetPiece(dto.SetPiece, id, path, warn),
        };

        return true;
    }

    private static Dictionary<string, Point> CopyEntryPoints(
        Dictionary<string, TileDto?>? source,
        string zoneId,
        string path,
        Action<string> warn)
    {
        Dictionary<string, Point> points = new(StringComparer.OrdinalIgnoreCase);

        if (source is null)
        {
            return points;
        }

        foreach (KeyValuePair<string, TileDto?> pair in source)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null)
            {
                warn($"Zone '{zoneId}' in {path}: an entry point has no name or tile; it is skipped.");
                continue;
            }

            if (!points.TryAdd(pair.Key.Trim(), new Point(pair.Value.X, pair.Value.Y)))
            {
                warn($"Zone '{zoneId}' in {path}: duplicate entry point '{pair.Key}'; the first one wins.");
            }
        }

        return points;
    }

    private static ZonePortalDefinition[] CopyPortals(
        PortalDto?[]? source,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<ZonePortalDefinition>();
        }

        List<ZonePortalDefinition> portals = new(source.Length);

        for (int i = 0; i < source.Length; i++)
        {
            PortalDto? dto = source[i];

            if (dto is null || string.IsNullOrWhiteSpace(dto.TargetZoneId))
            {
                warn($"Zone '{zoneId}' in {path}: portal {i} has no target zone; it is skipped.");
                continue;
            }

            portals.Add(new ZonePortalDefinition(
                dto.X,
                dto.Y,
                dto.TargetZoneId.Trim(),
                string.IsNullOrWhiteSpace(dto.TargetEntryTag)
                    ? ZonePortalComponent.DefaultEntryTag
                    : dto.TargetEntryTag.Trim(),
                dto.RequiresInteract,
                dto.PrerequisiteQuestId?.Trim() ?? string.Empty,
                dto.PrerequisiteItemGroups));
        }

        return portals.ToArray();
    }

    private static ZoneNpcDefinition[] CopyNpcs(
        NpcDto?[]? source,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<ZoneNpcDefinition>();
        }

        List<ZoneNpcDefinition> npcs = new(source.Length);

        for (int i = 0; i < source.Length; i++)
        {
            NpcDto? dto = source[i];

            if (dto is null || string.IsNullOrWhiteSpace(dto.Id))
            {
                warn($"Zone '{zoneId}' in {path}: NPC {i} has no id; it is skipped.");
                continue;
            }

            Vector2? workFacing = dto.WorkFacingX is int facingX && dto.WorkFacingY is int facingY
                ? new Vector2(facingX, facingY)
                : null;

            string npcId = dto.Id.Trim();

            npcs.Add(new ZoneNpcDefinition(
                npcId,
                dto.NameKey ?? string.Empty,
                dto.QuestId ?? string.Empty,
                dto.X,
                dto.Y,
                dto.IdleChatterKey?.Trim() ?? string.Empty,
                dto.ShopId?.Trim() ?? string.Empty,
                dto.SecondaryX,
                dto.SecondaryY,
                workFacing,
                dto.PauseDuration,
                CopyNpcFlagDialogue(dto.FlagDialogue, zoneId, npcId, path, warn)));
        }

        return npcs.ToArray();
    }

    private static NpcFlagDialogueVariant[] CopyNpcFlagDialogue(
        NpcFlagDialogueDto?[]? source,
        string zoneId,
        string npcId,
        string path,
        Action<string> warn)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<NpcFlagDialogueVariant>();
        }

        List<NpcFlagDialogueVariant> variants = new(source.Length);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < source.Length; i++)
        {
            NpcFlagDialogueDto? dto = source[i];

            if (dto is null
                || string.IsNullOrWhiteSpace(dto.Flag)
                || string.IsNullOrWhiteSpace(dto.DialogueKey))
            {
                warn($"Zone '{zoneId}' in {path}: NPC '{npcId}' flag dialogue {i} needs a flag and dialogueKey; it is skipped.");
                continue;
            }

            string flag = dto.Flag.Trim();

            if (!seen.Add(flag))
            {
                warn($"Zone '{zoneId}' in {path}: NPC '{npcId}' has duplicate flag dialogue '{flag}'; the first one wins.");
                continue;
            }

            variants.Add(new NpcFlagDialogueVariant(flag, dto.DialogueKey.Trim()));
        }

        return variants.ToArray();
    }

    private static ZoneFlagVariantDefinition[] CopyFlagVariants(
        FlagVariantDto?[]? source,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<ZoneFlagVariantDefinition>();
        }

        List<ZoneFlagVariantDefinition> variants = new(source.Length);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < source.Length; i++)
        {
            FlagVariantDto? dto = source[i];

            if (dto is null || string.IsNullOrWhiteSpace(dto.Flag))
            {
                warn($"Zone '{zoneId}' in {path}: flag variant {i} has no flag; it is skipped.");
                continue;
            }

            string flag = dto.Flag.Trim();

            if (!seen.Add(flag))
            {
                warn($"Zone '{zoneId}' in {path}: duplicate flag variant '{flag}'; the first one wins.");
                continue;
            }

            ZonePropDefinition[] props = CopyProps(dto.Props, zoneId, path, warn);
            ZoneCoverPropDefinition[] covers = CopyCoverProps(dto.CoverProps, zoneId, path, warn);

            if (props.Length == 0 && covers.Length == 0)
            {
                warn($"Zone '{zoneId}' in {path}: flag variant '{flag}' has no props; it is skipped.");
                continue;
            }

            variants.Add(new ZoneFlagVariantDefinition
            {
                Flag = flag,
                Props = props,
                CoverProps = covers,
            });
        }

        return variants.ToArray();
    }

    private static ZoneCampfireDefinition[] CopyCampfires(
        CampfireDto?[]? source,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<ZoneCampfireDefinition>();
        }

        List<ZoneCampfireDefinition> campfires = new(source.Length);

        for (int i = 0; i < source.Length; i++)
        {
            CampfireDto? dto = source[i];

            if (dto is null || string.IsNullOrWhiteSpace(dto.Id))
            {
                warn($"Zone '{zoneId}' in {path}: campfire {i} has no id; it is skipped.");
                continue;
            }

            campfires.Add(new ZoneCampfireDefinition(dto.Id.Trim(), dto.X, dto.Y));
        }

        return campfires.ToArray();
    }

    private static ZoneEcologyDefinition? CopyEcology(
        EcologyDto? dto,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (dto?.Shift is null)
        {
            return null;
        }

        EcologyShiftDto shift = dto.Shift;
        EnemyArchetype? baselineFaction = ParseEcologyFaction(
            dto.Baseline?.DominantFaction,
            zoneId,
            path,
            warn,
            "baseline.dominantFaction");
        EnemyArchetype? shiftFaction = ParseEcologyFaction(
            shift.DominantFaction,
            zoneId,
            path,
            warn,
            "shift.dominantFaction");
        Dictionary<EnemyArchetype, int> delta = CopyEcologyDelta(shift.SpawnTableDelta, zoneId, path, warn);
        ZonePropDefinition[] traceProps = CopyProps(shift.TraceProps, zoneId, path, warn);
        string omenKey = shift.OmenKey?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(omenKey))
        {
            warn($"Zone '{zoneId}' in {path}: ecology shift has no 'omenKey'.");
        }

        ZoneEcologyTransitionRule? rule = CopyEcologyRule(shift.TransitionRule, zoneId, path, warn);

        if (rule is null)
        {
            return null;
        }

        return new ZoneEcologyDefinition
        {
            BaselineDominantFaction = baselineFaction,
            Shift = new ZoneEcologyShiftDefinition
            {
                DominantFaction = shiftFaction,
                SpawnTableDelta = delta,
                TraceProps = traceProps,
                OmenKey = omenKey,
                TransitionRule = rule,
            },
        };
    }

    private static ZoneSetPieceDefinition? CopySetPiece(
        SetPieceDto? dto,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (dto is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(dto.Id)
            || string.IsNullOrWhiteSpace(dto.TitleKey)
            || string.IsNullOrWhiteSpace(dto.LoreKey))
        {
            warn($"Zone '{zoneId}' in {path}: set-piece needs 'id', 'titleKey' and 'loreKey'; it is skipped.");
            return null;
        }

        string type = dto.Trigger?.Type?.Trim() ?? string.Empty;
        ZoneSetPieceTriggerKind triggerKind;

        if (string.Equals(type, "zoneEntry", StringComparison.OrdinalIgnoreCase))
        {
            triggerKind = ZoneSetPieceTriggerKind.ZoneEntry;
        }
        else if (string.Equals(type, "proximity", StringComparison.OrdinalIgnoreCase))
        {
            triggerKind = ZoneSetPieceTriggerKind.Proximity;
        }
        else if (string.Equals(type, "interaction", StringComparison.OrdinalIgnoreCase))
        {
            triggerKind = ZoneSetPieceTriggerKind.Interaction;
        }
        else
        {
            warn($"Zone '{zoneId}' in {path}: set-piece '{dto.Id}' has unknown trigger type '{dto.Trigger?.Type}'; it is skipped.");
            return null;
        }

        int triggerX = dto.Trigger?.X ?? 0;
        int triggerY = dto.Trigger?.Y ?? 0;
        float triggerRadius = dto.Trigger?.Radius ?? 0f;
        float defaultRadius = triggerKind == ZoneSetPieceTriggerKind.Interaction
            ? DefaultSetPieceInteractionRadius
            : triggerKind == ZoneSetPieceTriggerKind.Proximity
                ? DefaultSetPieceProximityRadius
                : 0f;

        if (triggerRadius <= 0f)
        {
            triggerRadius = defaultRadius;
        }

        List<ZoneSetPieceSpawnDefinition> spawns = new();

        if (dto.Spawns is not null)
        {
            for (int i = 0; i < dto.Spawns.Length; i++)
            {
                SetPieceSpawnDto? spawn = dto.Spawns[i];

                if (spawn is null || string.IsNullOrWhiteSpace(spawn.EnemyId))
                {
                    warn($"Zone '{zoneId}' in {path}: set-piece '{dto.Id}' spawn {i} has no enemy id; it is skipped.");
                    continue;
                }

                spawns.Add(new ZoneSetPieceSpawnDefinition
                {
                    EnemyId = spawn.EnemyId.Trim(),
                    TileX = spawn.X,
                    TileY = spawn.Y,
                    Elite = spawn.Elite,
                });
            }
        }

        if (spawns.Count == 0)
        {
            warn($"Zone '{zoneId}' in {path}: set-piece '{dto.Id}' has no valid spawns; it is skipped.");
            return null;
        }

        int maxSpawns = dto.MaxSpawns > 0 ? dto.MaxSpawns : spawns.Count;
        maxSpawns = Math.Min(maxSpawns, MaxSetPieceSpawns);
        maxSpawns = Math.Min(maxSpawns, spawns.Count);

        if (maxSpawns <= 0)
        {
            warn($"Zone '{zoneId}' in {path}: set-piece '{dto.Id}' has no allowed spawns; it is skipped.");
            return null;
        }

        List<ZoneSetPieceItemRewardDefinition> items = new();

        if (dto.Reward?.Items is not null)
        {
            for (int i = 0; i < dto.Reward.Items.Length; i++)
            {
                SetPieceItemRewardDto? item = dto.Reward.Items[i];

                if (item is null || string.IsNullOrWhiteSpace(item.ItemId) || item.Quantity <= 0)
                {
                    warn($"Zone '{zoneId}' in {path}: set-piece '{dto.Id}' reward item {i} is invalid; it is skipped.");
                    continue;
                }

                items.Add(new ZoneSetPieceItemRewardDefinition
                {
                    ItemId = item.ItemId.Trim(),
                    Quantity = item.Quantity,
                });
            }
        }

        return new ZoneSetPieceDefinition
        {
            Id = dto.Id.Trim(),
            TitleKey = dto.TitleKey.Trim(),
            LoreKey = dto.LoreKey.Trim(),
            TriggerKind = triggerKind,
            TriggerTileX = triggerX,
            TriggerTileY = triggerY,
            TriggerRadius = triggerRadius,
            OneShot = dto.OneShot ?? true,
            MaxSpawns = maxSpawns,
            Spawns = spawns.ToArray(),
            Reward = new ZoneSetPieceRewardDefinition
            {
                Xp = Math.Max(dto.Reward?.Xp ?? 0, 0),
                Gold = Math.Max(dto.Reward?.Gold ?? 0, 0),
                Items = items.ToArray(),
            },
        };
    }

    private static EnemyArchetype? ParseEcologyFaction(
        string? value,
        string zoneId,
        string path,
        Action<string> warn,
        string field)
    {
        if (string.IsNullOrWhiteSpace(value)
            || string.Equals(value.Trim(), "None", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (Enum.TryParse(value.Trim(), ignoreCase: true, out EnemyArchetype archetype)
            && Enum.IsDefined(archetype))
        {
            return archetype;
        }

        warn($"Zone '{zoneId}' in {path}: unknown ecology faction '{value}' in '{field}'; it is ignored.");
        return null;
    }

    private static Dictionary<EnemyArchetype, int> CopyEcologyDelta(
        Dictionary<string, int>? source,
        string zoneId,
        string path,
        Action<string> warn)
    {
        Dictionary<EnemyArchetype, int> delta = new();

        if (source is null)
        {
            return delta;
        }

        foreach (KeyValuePair<string, int> pair in source)
        {
            if (!Enum.TryParse(pair.Key, ignoreCase: true, out EnemyArchetype archetype)
                || !Enum.IsDefined(archetype))
            {
                warn($"Zone '{zoneId}' in {path}: unknown ecology faction '{pair.Key}' in 'spawnTableDelta'; it is ignored.");
                continue;
            }

            if (!delta.TryAdd(archetype, pair.Value))
            {
                warn($"Zone '{zoneId}' in {path}: duplicate ecology faction '{pair.Key}' in 'spawnTableDelta'; the first one wins.");
            }
        }

        return delta;
    }

    private static ZoneEcologyTransitionRule? CopyEcologyRule(
        EcologyRuleDto? dto,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (dto is null || string.IsNullOrWhiteSpace(dto.Type))
        {
            warn($"Zone '{zoneId}' in {path}: ecology shift has no 'transitionRule'; the shift is skipped.");
            return null;
        }

        string type = dto.Type.Trim();

        if (string.Equals(type, "killFaction", StringComparison.OrdinalIgnoreCase))
        {
            if (dto.Count <= 0)
            {
                warn($"Zone '{zoneId}' in {path}: ecology 'killFaction' rule needs a positive 'count'; the shift is skipped.");
                return null;
            }

            EnemyArchetype? faction = ParseEcologyFaction(
                dto.Faction,
                zoneId,
                path,
                warn,
                "transitionRule.faction");

            return new ZoneEcologyTransitionRule
            {
                Kind = ZoneEcologyTransitionKind.KillFaction,
                Faction = faction,
                Count = dto.Count,
            };
        }

        if (string.Equals(type, "clearZone", StringComparison.OrdinalIgnoreCase))
        {
            return new ZoneEcologyTransitionRule { Kind = ZoneEcologyTransitionKind.ClearZone };
        }

        if (string.Equals(type, "runSeedRoll", StringComparison.OrdinalIgnoreCase))
        {
            return new ZoneEcologyTransitionRule
            {
                Kind = ZoneEcologyTransitionKind.RunSeedRoll,
                ChancePercent = Math.Clamp(dto.ChancePercent, 0, 100),
            };
        }

        warn($"Zone '{zoneId}' in {path}: unknown ecology transition rule '{dto.Type}'; the shift is skipped.");
        return null;
    }

    private static ZonePropDefinition[] CopyProps(
        PropDto?[]? source,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<ZonePropDefinition>();
        }

        List<ZonePropDefinition> props = new(source.Length);

        for (int i = 0; i < source.Length; i++)
        {
            PropDto? dto = source[i];

            if (dto is null
                || string.IsNullOrWhiteSpace(dto.Kind)
                || !Enum.TryParse(dto.Kind, ignoreCase: true, out WorldPropKind kind)
                || !Enum.IsDefined(kind))
            {
                warn($"Zone '{zoneId}' in {path}: prop {i} has an unknown kind; it is skipped.");
                continue;
            }

            props.Add(new ZonePropDefinition(
                kind,
                dto.X,
                dto.Y,
                dto.ShortcutId ?? string.Empty,
                ParseSide(dto.Side),
                dto.LoreKey ?? string.Empty,
                dto.EffectRadius,
                dto.ArchetypeId ?? string.Empty));
        }

        return props.ToArray();
    }

    private static ShrineDefinition[] CopyShrines(
        ShrineDto?[]? source,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<ShrineDefinition>();
        }

        List<ShrineDefinition> shrines = new(source.Length);
        HashSet<string> seenIds = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < source.Length; i++)
        {
            ShrineDto? dto = source[i];

            if (dto is null
                || string.IsNullOrWhiteSpace(dto.Id)
                || string.IsNullOrWhiteSpace(dto.TitleKey)
                || string.IsNullOrWhiteSpace(dto.FlavorKey))
            {
                warn($"Zone '{zoneId}' in {path}: shrine {i} is missing 'id', 'titleKey' or 'flavorKey'; it is skipped.");
                continue;
            }

            string shrineId = dto.Id.Trim();

            if (!seenIds.Add(shrineId))
            {
                warn($"Zone '{zoneId}' in {path}: duplicate shrine id '{shrineId}'; the first definition wins.");
                continue;
            }

            List<ShrineOptionDefinition> options = new();
            HashSet<string> seenOptions = new(StringComparer.OrdinalIgnoreCase);
            ShrineOptionDto?[]? optionDtos = dto.Options;

            if (optionDtos is not null)
            {
                for (int o = 0; o < optionDtos.Length; o++)
                {
                    ShrineOptionDto? optionDto = optionDtos[o];

                    if (optionDto is null || string.IsNullOrWhiteSpace(optionDto.Id) || string.IsNullOrWhiteSpace(optionDto.LabelKey))
                    {
                        warn($"Zone '{zoneId}' in {path}: shrine '{shrineId}' option {o} is missing 'id' or 'labelKey'; it is skipped.");
                        continue;
                    }

                    string optionId = optionDto.Id.Trim();

                    if (!seenOptions.Add(optionId))
                    {
                        warn($"Zone '{zoneId}' in {path}: shrine '{shrineId}' has a duplicate option id '{optionId}'; the first one wins.");
                        continue;
                    }

                    ShrineCostType costType = ShrineCostType.None;

                    if (!string.IsNullOrWhiteSpace(optionDto.CostType)
                        && (!Enum.TryParse(optionDto.CostType, ignoreCase: true, out costType) || !Enum.IsDefined(costType)))
                    {
                        warn($"Zone '{zoneId}' in {path}: shrine '{shrineId}' option '{optionId}' has an unknown cost type; it is skipped.");
                        continue;
                    }

                    if (!Enum.TryParse(optionDto.GrantType, ignoreCase: true, out ShrineGrantType grantType)
                        || !Enum.IsDefined(grantType))
                    {
                        warn($"Zone '{zoneId}' in {path}: shrine '{shrineId}' option '{optionId}' has an unknown grant type; it is skipped.");
                        continue;
                    }

                    int costAmount = Math.Max(optionDto.CostAmount, 0);
                    int grantAmount = optionDto.GrantAmount;
                    bool amountValid = grantType == ShrineGrantType.Dread ? grantAmount != 0 : grantAmount > 0;

                    if (!amountValid)
                    {
                        warn($"Zone '{zoneId}' in {path}: shrine '{shrineId}' option '{optionId}' has an invalid grant amount; it is skipped.");
                        continue;
                    }

                    string itemId = optionDto.ItemId?.Trim() ?? string.Empty;

                    if (grantType == ShrineGrantType.Item && itemId.Length == 0)
                    {
                        warn($"Zone '{zoneId}' in {path}: shrine '{shrineId}' option '{optionId}' grants an item without 'itemId'; it is skipped.");
                        continue;
                    }

                    options.Add(new ShrineOptionDefinition
                    {
                        Id = optionId,
                        LabelKey = optionDto.LabelKey.Trim(),
                        CostType = costType,
                        CostAmount = costAmount,
                        GrantType = grantType,
                        GrantAmount = grantAmount,
                        ItemId = itemId,
                        CurseDread = MathF.Max(optionDto.CurseDread, 0f),
                    });
                }
            }

            if (options.Count == 0)
            {
                warn($"Zone '{zoneId}' in {path}: shrine '{shrineId}' has no valid options; it is skipped.");
                continue;
            }

            shrines.Add(new ShrineDefinition
            {
                Id = shrineId,
                ZoneId = zoneId,
                TileX = dto.X,
                TileY = dto.Y,
                TitleKey = dto.TitleKey.Trim(),
                FlavorKey = dto.FlavorKey.Trim(),
                Options = options,
            });
        }

        return shrines.ToArray();
    }

    private static ZoneDecorDefinition[] CopyDecor(
        DecorDto?[]? source,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<ZoneDecorDefinition>();
        }

        List<ZoneDecorDefinition> decor = new(source.Length);

        for (int i = 0; i < source.Length; i++)
        {
            DecorDto? dto = source[i];

            if (dto is null || string.IsNullOrWhiteSpace(dto.TextureKey))
            {
                warn($"Zone '{zoneId}' in {path}: decor {i} has no texture key; it is skipped.");
                continue;
            }

            decor.Add(new ZoneDecorDefinition(dto.TextureKey.Trim(), dto.X, dto.Y));
        }

        return decor.ToArray();
    }

    private static ZoneCoverPropDefinition[] CopyCoverProps(
        CoverPropDto?[]? source,
        string zoneId,
        string path,
        Action<string> warn)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<ZoneCoverPropDefinition>();
        }

        List<ZoneCoverPropDefinition> props = new(source.Length);

        for (int i = 0; i < source.Length; i++)
        {
            CoverPropDto? dto = source[i];

            if (dto is null
                || string.IsNullOrWhiteSpace(dto.Kind)
                || !Enum.TryParse(dto.Kind, ignoreCase: true, out CoverPropKind kind)
                || !Enum.IsDefined(kind))
            {
                warn($"Zone '{zoneId}' in {path}: cover prop {i} has an unknown kind; it is skipped.");
                continue;
            }

            props.Add(new ZoneCoverPropDefinition(kind, dto.X, dto.Y));
        }

        return props.ToArray();
    }

    private static Vector2 ParseSide(string? side)
    {
        if (string.IsNullOrWhiteSpace(side))
        {
            return -Vector2.UnitX;
        }

        return side.Trim().ToLowerInvariant() switch
        {
            "right" or "east" => Vector2.UnitX,
            "up" or "north" => -Vector2.UnitY,
            "down" or "south" => Vector2.UnitY,
            _ => -Vector2.UnitX,
        };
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

        public string? BossEnemyId { get; set; }

        public string? BossRequiredQuestId { get; set; }

        public float AmbientDarkness { get; set; }

        public float LanternLightRadius { get; set; }

        public float UnlitLightRadius { get; set; }

        public float UnlitDreadMultiplier { get; set; }

        public Dictionary<string, TileDto?>? EntryPoints { get; set; }

        public PortalDto?[]? Portals { get; set; }

        public NpcDto?[]? Npcs { get; set; }

        public CampfireDto?[]? Campfires { get; set; }

        public PropDto?[]? Props { get; set; }

        public ShrineDto?[]? Shrines { get; set; }

        public DecorDto?[]? Decor { get; set; }

        public CoverPropDto?[]? CoverProps { get; set; }

        public EcologyDto? Ecology { get; set; }

        public FlagVariantDto?[]? FlagVariants { get; set; }

        public SetPieceDto? SetPiece { get; set; }
    }

    private sealed class ShrineDto
    {
        public string? Id { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public string? TitleKey { get; set; }

        public string? FlavorKey { get; set; }

        public ShrineOptionDto?[]? Options { get; set; }
    }

    private sealed class ShrineOptionDto
    {
        public string? Id { get; set; }

        public string? LabelKey { get; set; }

        public string? CostType { get; set; }

        public int CostAmount { get; set; }

        public string? GrantType { get; set; }

        public int GrantAmount { get; set; }

        public string? ItemId { get; set; }

        public float CurseDread { get; set; }
    }

    private sealed class SetPieceDto
    {
        public string? Id { get; set; }

        public string? TitleKey { get; set; }

        public string? LoreKey { get; set; }

        public SetPieceTriggerDto? Trigger { get; set; }

        public bool? OneShot { get; set; }

        public int MaxSpawns { get; set; }

        public SetPieceSpawnDto?[]? Spawns { get; set; }

        public SetPieceRewardDto? Reward { get; set; }
    }

    private sealed class SetPieceTriggerDto
    {
        public string? Type { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public float Radius { get; set; }
    }

    private sealed class SetPieceSpawnDto
    {
        public string? EnemyId { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public bool Elite { get; set; }
    }

    private sealed class SetPieceRewardDto
    {
        public int Xp { get; set; }

        public int Gold { get; set; }

        public SetPieceItemRewardDto?[]? Items { get; set; }
    }

    private sealed class SetPieceItemRewardDto
    {
        public string? ItemId { get; set; }

        public int Quantity { get; set; }
    }

    private sealed class FlagVariantDto
    {
        public string? Flag { get; set; }

        public PropDto?[]? Props { get; set; }

        public CoverPropDto?[]? CoverProps { get; set; }
    }

    private sealed class EcologyDto
    {
        public EcologyBaselineDto? Baseline { get; set; }

        public EcologyShiftDto? Shift { get; set; }
    }

    private sealed class EcologyBaselineDto
    {
        public string? DominantFaction { get; set; }
    }

    private sealed class EcologyShiftDto
    {
        public string? DominantFaction { get; set; }

        public Dictionary<string, int>? SpawnTableDelta { get; set; }

        public PropDto?[]? TraceProps { get; set; }

        public string? OmenKey { get; set; }

        public EcologyRuleDto? TransitionRule { get; set; }
    }

    private sealed class EcologyRuleDto
    {
        public string? Type { get; set; }

        public string? Faction { get; set; }

        public int Count { get; set; }

        public int ChancePercent { get; set; }
    }

    private sealed class TileDto
    {
        public int X { get; set; }

        public int Y { get; set; }
    }

    private sealed class PortalDto
    {
        public int X { get; set; }

        public int Y { get; set; }

        public string? TargetZoneId { get; set; }

        public string? TargetEntryTag { get; set; }

        public bool RequiresInteract { get; set; }

        public string? PrerequisiteQuestId { get; set; }

        public string[][]? PrerequisiteItemGroups { get; set; }
    }

    private sealed class NpcDto
    {
        public string? Id { get; set; }

        public string? NameKey { get; set; }

        public string? QuestId { get; set; }

        public string? IdleChatterKey { get; set; }

        public string? ShopId { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public int? SecondaryX { get; set; }

        public int? SecondaryY { get; set; }

        public int? WorkFacingX { get; set; }

        public int? WorkFacingY { get; set; }

        public float PauseDuration { get; set; }

        public NpcFlagDialogueDto?[]? FlagDialogue { get; set; }
    }

    private sealed class NpcFlagDialogueDto
    {
        public string? Flag { get; set; }

        public string? DialogueKey { get; set; }
    }

    private sealed class CampfireDto
    {
        public string? Id { get; set; }

        public int X { get; set; }

        public int Y { get; set; }
    }

    private sealed class PropDto
    {
        public string? Kind { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public string? ShortcutId { get; set; }

        public string? Side { get; set; }

        public string? LoreKey { get; set; }

        public float EffectRadius { get; set; }

        public string? ArchetypeId { get; set; }
    }

    private sealed class DecorDto
    {
        public string? TextureKey { get; set; }

        public int X { get; set; }

        public int Y { get; set; }
    }

    private sealed class CoverPropDto
    {
        public string? Kind { get; set; }

        public int X { get; set; }

        public int Y { get; set; }
    }
}
