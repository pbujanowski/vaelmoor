using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Services;

/// <summary>
/// Zone switching, portals and the zero-allocation world reset of T6.1: cyan decoding, player preservation,
/// portal overlap transitions, entry points and the campfire respawn across zones.
/// </summary>
public sealed class ZoneTransitionTests
{
    private static readonly Color _floorColor = new(52, 124, 52);

    private readonly IReadOnlyDictionary<string, ZoneDefinition> _zones = ZoneLoaderService.LoadZones();
    private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies = DataLoader.LoadEnemies();
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly List<ZoneChangedEvent> _zoneChanges = new();

    public ZoneTransitionTests()
    {
        _events.Subscribe<ZoneChangedEvent>(_zoneChanges.Add);
    }

    [Fact]
    public void CyanPixelDecodesAsPortal()
    {
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(
            new[] { new Color(0, 220, 220), new Color(220, 32, 32), new Color(40, 80, 255) },
            3,
            1);

        Assert.Equal(1, layout.CountSpawns(ZoneSpawnKind.Portal));
        Assert.True(layout.TryGetFirstSpawn(ZoneSpawnKind.Portal, out ZoneSpawnPoint portal));
        Assert.Equal(0, portal.PixelX);
        Assert.Equal(0, portal.PixelY);
        Assert.Equal(ZoneTile.Floor, layout.GetTile(0, 0));
    }

    [Fact]
    public void ClearZoneEntitiesKeepsThePlayerAndItsProgress()
    {
        ZoneTransitionService service = CreateService();
        int player = CreatePlayer(new Vector2(100f, 100f));
        ZoneDefinition camp = _zones["VaelmoorCamp"];

        ZoneLoaderService.SpawnZone(_entities, camp, CreateFloorLayout(16, 12), _enemies, new Random(1));
        CreateWall(new Vector2(64f, 64f));
        DataLoader.SpawnEnemy(_entities, _enemies["DireWolf"], new Vector2(200f, 200f));
        CreatePortal(new Vector2(300f, 300f));

        Assert.True(_entities.Count > 2);

        service.ClearZoneEntities(_entities, player);

        Assert.Equal(1, _entities.Count);
        Assert.True(_entities.IsAlive(player));
        Assert.True(_entities.HasComponent<StatsComponent>(player));
        Assert.True(_entities.HasComponent<InventoryComponent>(player));
        Assert.True(_entities.HasComponent<SkillComponent>(player));
        Assert.Equal(0, _entities.GetPool<ZonePortalComponent>().Entities.Length);
        Assert.Equal(0, _entities.GetPool<CampfireComponent>().Entities.Length);
        Assert.Equal(player, Assert.Single(_entities.GetPool<FactionComponent>().Entities.ToArray()));
    }

    [Fact]
    public void LoadingAZoneSpawnsDataDrivenContent()
    {
        Color[] pixels = new Color[16 * 12];
        Array.Fill(pixels, _floorColor);
        pixels[0] = Color.Black;
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(pixels, 16, 12);
        ZoneTransitionService service = CreateService(_ => layout);
        int player = CreatePlayer(Vector2.Zero);

        Assert.True(service.LoadZone("VaelmoorCamp", "default", player));

        Assert.Equal("VaelmoorCamp", service.ActiveZoneId);
        Assert.True(service.LastSpawnResult.PortalCount > 0);
        Assert.Equal(1, service.LastSpawnResult.CampfireCount);
        Assert.Equal(5, service.LastSpawnResult.NpcCount);
        Assert.True(service.LastSpawnResult.WallCount > 0);

        ZoneChangedEvent change = Assert.Single(_zoneChanges);
        Assert.Equal("VaelmoorCamp", change.ZoneId);

        int campfire = _entities.GetPool<CampfireComponent>().Entities[0];
        Assert.Equal("CampOfVaelmoor", _entities.GetPool<CampfireComponent>().Get(campfire).CampfireId);
        Assert.Equal("VaelmoorCamp", _entities.GetPool<CampfireComponent>().Get(campfire).ZoneId);

        int portal = _entities.GetPool<ZonePortalComponent>().Entities[0];
        ZonePortalComponent portalValue = _entities.GetPool<ZonePortalComponent>().Get(portal);

        Assert.Equal("CursedWoods", portalValue.TargetZoneId);
        Assert.Equal("from_camp", portalValue.TargetEntryTag);
        Assert.False(portalValue.RequiresInteract);

        ZoneComponent zone = _entities.GetPool<ZoneComponent>().Get(player);
        Assert.Equal("VaelmoorCamp", zone.ZoneId);
        Assert.True(zone.IsSafe);
    }

    [Fact]
    public void NamedNpcsReplaceGenericMarkers()
    {
        ZoneTransitionService service = CreateService();
        int player = CreatePlayer(Vector2.Zero);

        service.LoadZone("VaelmoorCamp", "default", player);

        ComponentPool<NPCComponent> npcs = _entities.GetPool<NPCComponent>();

        Assert.Equal(5, npcs.Entities.Length);
        Assert.DoesNotContain(
            _entities.GetPool<SpriteComponent>().Entities.ToArray(),
            entity => _entities.GetPool<SpriteComponent>().Get(entity).TextureKey == ZoneLoaderService.NpcTextureKey);
    }

    [Fact]
    public void PortalOverlapSwitchesZoneAndPlacesThePlayerAtTheEntryPoint()
    {
        ZoneTransitionService service = CreateService();
        int player = CreatePlayer(Vector2.Zero);

        service.LoadZone("VaelmoorCamp", "default", player);
        MovePlayerOntoPortal(player);

        Camera2D camera = new();
        ZoneTransitionSystem system = new(_entities, service, camera: camera);

        system.Update(0f);

        Assert.Equal("CursedWoods", service.ActiveZoneId);
        Assert.Equal(1, system.TransitionCount);
        Assert.Equal(new Vector2(2.5f * 64f, 12.5f * 64f), _entities.GetPool<TransformComponent>().Get(player).Position);
        Assert.Equal(_entities.GetPool<TransformComponent>().Get(player).Position, camera.Position);
        Assert.Equal("CursedWoods", _entities.GetPool<ZoneComponent>().Get(player).ZoneId);
    }

    [Fact]
    public void TransitionCooldownBlocksAnImmediatePingPong()
    {
        ZoneTransitionService service = CreateService();
        int player = CreatePlayer(Vector2.Zero);

        service.LoadZone("VaelmoorCamp", "default", player);
        MovePlayerOntoPortal(player);

        ZoneTransitionSystem system = new(_entities, service);
        system.Update(0f);

        Assert.Equal(1, system.TransitionCount);
        Assert.True(system.IsCoolingDown);

        // Stand on the return portal of the new zone right away: the cooldown and the edge trigger block it.
        MovePlayerOntoPortal(player);
        system.Update(0f);

        Assert.Equal("CursedWoods", service.ActiveZoneId);
        Assert.Equal(1, system.TransitionCount);
    }

    [Fact]
    public void SpawnOverrideKeepsThePlayerOnTheCampfire()
    {
        ZoneTransitionService service = CreateService();
        int player = CreatePlayer(Vector2.Zero);
        Vector2 campfirePoint = new(512f, 288f);

        service.LoadZone("CursedWoods", "default", player);
        Assert.Equal("CursedWoods", service.ActiveZoneId);

        Assert.True(service.LoadZone("VaelmoorCamp", "default", player, campfirePoint));

        Assert.Equal("VaelmoorCamp", service.ActiveZoneId);
        Assert.Equal(campfirePoint, _entities.GetPool<TransformComponent>().Get(player).Position);
        Assert.Equal("VaelmoorCamp", _entities.GetPool<ZoneComponent>().Get(player).ZoneId);
        Assert.Equal(1, service.LastSpawnResult.CampfireCount);
    }

    [Fact]
    public void LoadingTheSameZoneTwiceKeepsOneCopyOfEveryEntity()
    {
        ZoneTransitionService service = CreateService();
        int player = CreatePlayer(Vector2.Zero);

        service.LoadZone("VaelmoorCamp", "default", player);
        int firstCount = _entities.Count;

        service.LoadZone("VaelmoorCamp", "default", player);

        Assert.Equal(firstCount, _entities.Count);
        Assert.Equal(2, service.LoadCount);
    }

    [Fact]
    public void UnknownZoneIsRejectedWithoutTouchingTheWorld()
    {
        ZoneTransitionService service = CreateService();
        int player = CreatePlayer(Vector2.Zero);
        service.LoadZone("VaelmoorCamp", "default", player);
        int count = _entities.Count;

        Assert.False(service.LoadZone("Nowhere", "default", player));

        Assert.Equal("VaelmoorCamp", service.ActiveZoneId);
        Assert.Equal(count, _entities.Count);
        Assert.Single(_zoneChanges);
    }

    [Fact]
    public void MissingLayoutFallsBackToAWalkableBox()
    {
        ZoneTransitionService service = CreateService();
        int player = CreatePlayer(Vector2.Zero);

        Assert.True(service.LoadZone("VaelmoorCamp", "default", player));

        Assert.Equal(ZoneTransitionService.FallbackHeight, service.ActiveLayout.Height);
        Assert.Equal(ZoneTransitionService.FallbackWidth, service.ActiveLayout.Width);
        Assert.True(service.ActiveLayout.IsWalkable(1, 1));

        ComponentPool<ColliderComponent> colliders = _entities.GetPool<ColliderComponent>();
        ReadOnlySpan<int> entities = colliders.Entities;

        for (int i = 0; i < entities.Length; i++)
        {
            ColliderComponent collider = colliders.Get(entities[i]);

            Assert.False(
                collider.IsSolid && collider.Bounds.Width == ZoneLoaderService.MapTileSize,
                "A walkable fallback layout must not spawn a wall tile.");
        }
    }

    [Fact]
    public void DeathInAnotherZoneRespawnsAtTheCampfireZone()
    {
        ZoneTransitionService service = CreateService(_ => CreateEnemyLayout(20, 15));
        int player = CreatePlayer(Vector2.Zero);
        Vector2 campfirePoint = new(512f, 288f);

        service.LoadZone("VaelmoorCamp", "default", player);
        MovePlayerOntoPortal(player);
        new ZoneTransitionSystem(_entities, service).Update(0f);

        Assert.Equal("CursedWoods", service.ActiveZoneId);

        // The death respawn handler of VaelmoorGame reloads the campfire zone with the respawn point as override.
        Assert.True(service.LoadZone("VaelmoorCamp", "default", player, campfirePoint));

        Assert.Equal("VaelmoorCamp", service.ActiveZoneId);
        Assert.Equal(campfirePoint, _entities.GetPool<TransformComponent>().Get(player).Position);
        Assert.Equal(1, _entities.GetPool<ZonePortalComponent>().Entities.Length);
        Assert.Equal(1, _entities.GetPool<CampfireComponent>().Entities.Length);
        Assert.Equal("zone_camp_ground", service.ActiveFloorLayer!.GroundTextureKey);
    }

    [Fact]
    public void CampfireRestReloadsTheSameZoneAndBringsTheEnemiesBack()
    {
        ZoneTransitionService service = CreateService(_ => CreateEnemyLayout(20, 15));
        int player = CreatePlayer(Vector2.Zero);

        service.LoadZone("CursedWoods", "default", player);
        int enemyCount = service.LastSpawnResult.EnemyCount;
        Vector2 restPoint = new(640f, 480f);

        Assert.Equal(2, enemyCount);

        Assert.True(service.LoadZone(service.ActiveZoneId, "default", player, restPoint));

        Assert.Equal("CursedWoods", service.ActiveZoneId);
        Assert.Equal(enemyCount, service.LastSpawnResult.EnemyCount);
        Assert.Equal(restPoint, _entities.GetPool<TransformComponent>().Get(player).Position);
        Assert.Equal("zone_woods_ground", service.ActiveFloorLayer!.GroundTextureKey);
    }

    [Fact]
    public void ClearZoneEntitiesRejectsNullManager()
    {
        ZoneTransitionService service = CreateService();

        Assert.Throws<ArgumentNullException>(() => service.ClearZoneEntities(null!, 0));
    }

    [Fact]
    public void CoverPropsSpawnAsSolidCenterOriginEntitiesOnValidFloorTiles()
    {
        Color[] pixels = new Color[8 * 8];
        Array.Fill(pixels, _floorColor);
        pixels[0] = Color.Black;
        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(pixels, 8, 8);
        ZoneDefinition zone = new()
        {
            Id = "TestWoods",
            Kind = ZoneKind.Dark,
            MapPath = "unused.png",
            GroundTextureKey = "zone_woods_ground",
            WallTextureKey = "wall_woods",
            AmbientAudioKey = "ambient_woods",
            EnemyWeights = new Dictionary<EnemyArchetype, int>(),
            EntryPoints = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase) { ["default"] = new Point(1, 2) },
            Portals = new[] { new ZonePortalDefinition(6, 1, "Other", "default", false) },
            Campfires = new[] { new ZoneCampfireDefinition("Fire", 1, 6) },
            CoverProps = new[]
            {
                new ZoneCoverPropDefinition(CoverPropKind.SupplyCrates, 3, 4),
                new ZoneCoverPropDefinition(CoverPropKind.GnarledTree, 4, 5),
                new ZoneCoverPropDefinition(CoverPropKind.RuinedPillar, 5, 3),
                new ZoneCoverPropDefinition(CoverPropKind.SupplyCrates, 1, 2),
                new ZoneCoverPropDefinition(CoverPropKind.GnarledTree, 6, 1),
                new ZoneCoverPropDefinition(CoverPropKind.RuinedPillar, 0, 0),
            },
        };
        EntityManager entities = new();
        List<string> warnings = new();

        ZoneSpawnResult result = ZoneLoaderService.SpawnZone(
            entities,
            zone,
            layout,
            new Dictionary<string, EnemyDefinition>(),
            new Random(1),
            warnings.Add);

        Assert.Equal(3, result.CoverPropCount);
        Assert.True(warnings.Count >= 3);
        ComponentPool<SpriteComponent> sprites = entities.GetPool<SpriteComponent>();
        ComponentPool<ColliderComponent> colliders = entities.GetPool<ColliderComponent>();
        ComponentPool<TransformComponent> transforms = entities.GetPool<TransformComponent>();
        int coverEntities = 0;
        ReadOnlySpan<int> ids = sprites.Entities;

        for (int i = 0; i < ids.Length; i++)
        {
            SpriteComponent sprite = sprites.Get(ids[i]);

            if (!sprite.TextureKey.StartsWith("prop_", StringComparison.Ordinal))
            {
                continue;
            }

            coverEntities++;
            ColliderComponent collider = colliders.Get(ids[i]);
            Vector2 position = transforms.Get(ids[i]).Position;

            Assert.True(collider.IsSolid);
            Assert.Equal(ZoneLoaderService.CoverPropColliderWidth, collider.Bounds.Width);
            Assert.Equal(ZoneLoaderService.CoverPropColliderHeight, collider.Bounds.Height);
            Assert.Equal(Vector2.Zero, collider.Offset);
            Assert.Equal(layout.GetTileCenter((int)(position.X / layout.TileSize), (int)(position.Y / layout.TileSize)), position);
        }

        Assert.Equal(3, coverEntities);
    }

    [Fact]
    public void DeterministicFloorScatterAvoidsPortalsCampfiresAndChokepoints()
    {
        const int width = 12;
        const int height = 12;
        Color[] pixels = new Color[width * height];
        Array.Fill(pixels, Color.Black);

        for (int y = 1; y <= 5; y++)
        {
            for (int x = 1; x <= 10; x++)
            {
                pixels[(y * width) + x] = _floorColor;
            }
        }

        for (int x = 0; x <= 11; x++)
        {
            pixels[(7 * width) + x] = _floorColor;
        }

        ZoneMapLayout layout = ZoneLoaderService.ParseLayout(pixels, width, height);
        ZoneDefinition zone = new()
        {
            Id = "CursedWoods",
            Kind = ZoneKind.Dark,
            MapPath = "unused.png",
            GroundTextureKey = "zone_woods_ground",
            WallTextureKey = "wall_woods",
            AmbientAudioKey = "ambient_woods",
            EntryPoints = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase) { ["default"] = new Point(4, 2) },
            Portals = new[] { new ZonePortalDefinition(6, 3, "Other", "default", false) },
            Campfires = new[] { new ZoneCampfireDefinition("Fire", 2, 3) },
            Decor = new[] { new ZoneDecorDefinition(ZoneLoaderService.DecorWoodsRootsTextureKey, 8, 4) },
        };

        FloorDecorSprite[] first = ZoneLoaderService.BuildFloorDecor(zone, layout);
        FloorDecorSprite[] second = ZoneLoaderService.BuildFloorDecor(zone, layout);

        Assert.NotEmpty(first);
        Assert.Equal(first.Length, second.Length);

        for (int i = 0; i < first.Length; i++)
        {
            Assert.Equal(first[i].TextureKey, second[i].TextureKey);
            Assert.Equal(first[i].Position, second[i].Position);
            int tileX = (int)(first[i].Position.X / layout.TileSize);
            int tileY = (int)(first[i].Position.Y / layout.TileSize);

            Assert.Equal(ZoneTile.Floor, layout.GetTile(tileX, tileY));
            Assert.False(ZoneLoaderService.IsNarrowChokepoint(layout, tileX, tileY));
            Assert.True(Math.Abs(tileX - 6) > 1 || Math.Abs(tileY - 3) > 1, "Scatter must stay away from the portal.");
            Assert.True(Math.Abs(tileX - 2) > 1 || Math.Abs(tileY - 3) > 1, "Scatter must stay away from the campfire.");
            Assert.True(Math.Abs(tileX - 4) > 1 || Math.Abs(tileY - 2) > 1, "Scatter must stay away from the entry point.");
            Assert.NotEqual(7, tileY);
        }

        Assert.Equal(ZoneLoaderService.DecorWoodsRootsTextureKey, first[0].TextureKey);
    }

    [Fact]
    public void RenderSystemCollectsVisibleGroundDecorWithZeroHeapAllocations()
    {
        FloorDecorSprite[] decor = new FloorDecorSprite[64];

        for (int i = 0; i < decor.Length; i++)
        {
            decor[i] = new FloorDecorSprite("decor_woods_roots", new Vector2((i % 8) * 64f + 32f, (i / 8) * 64f + 32f));
        }

        FloorDecorSprite[] buffer = new FloorDecorSprite[decor.Length];
        int warmup = RenderSystem.CollectVisibleDecor(decor, new Vector2(256f, 256f), 160f, 160f, 64, buffer);
        Assert.True(warmup > 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int count = 0;

        for (int i = 0; i < 64; i++)
        {
            count = RenderSystem.CollectVisibleDecor(decor, new Vector2(256f, 256f), 160f, 160f, 64, buffer);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(count > 0);
        Assert.True(count < decor.Length);
        Assert.Equal(0, allocated);
    }

    private ZoneTransitionService CreateService(Func<ZoneDefinition, ZoneMapLayout?>? layoutLoader = null)
    {
        return new ZoneTransitionService(
            _entities,
            _events,
            _zones,
            _enemies,
            layoutLoader);
    }

    /// <summary>Floor layout with two red enemy pixels, so a zone spawns enemies without a PNG.</summary>
    private static ZoneMapLayout CreateEnemyLayout(int width, int height)
    {
        Color[] pixels = new Color[width * height];
        Array.Fill(pixels, _floorColor);
        pixels[0] = Color.Black;
        pixels[(4 * width) + 4] = new Color(220, 32, 32);
        pixels[(9 * width) + 12] = new Color(220, 32, 32);
        return ZoneLoaderService.ParseLayout(pixels, width, height);
    }

    /// <summary>Floor-only layout of the given size, so a test does not need a PNG or a graphics device.</summary>
    private static ZoneMapLayout CreateFloorLayout(int width, int height)
    {
        Color[] pixels = new Color[width * height];
        Array.Fill(pixels, _floorColor);
        return ZoneLoaderService.ParseLayout(pixels, width, height);
    }

    private int CreatePlayer(Vector2 position)
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new TransformComponent(position));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new FactionComponent(Faction.Player));
        _entities.AddComponent(player, new ColliderComponent(28, 22, isSolid: false));
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock));
        _entities.AddComponent(player, new InventoryComponent());
        _entities.AddComponent(player, new SkillComponent());

        return player;
    }

    private void CreateWall(Vector2 position)
    {
        int wall = _entities.CreateEntity();

        _entities.AddComponent(wall, new TransformComponent(position));
        _entities.AddComponent(wall, new ColliderComponent(64, 64, isSolid: true));
        _entities.AddComponent(wall, new SpriteComponent("world_wall", new Point(64, 64), Color.White));
    }

    private void CreatePortal(Vector2 position)
    {
        int portal = _entities.CreateEntity();

        _entities.AddComponent(portal, new TransformComponent(position));
        _entities.AddComponent(portal, new ColliderComponent(
            ZoneLoaderService.PortalColliderSize,
            ZoneLoaderService.PortalColliderSize,
            isSolid: false));
        _entities.AddComponent(portal, new SpriteComponent(ZoneLoaderService.PortalTextureKey));
        _entities.AddComponent(portal, new ZonePortalComponent("CursedWoods", "from_camp"));
    }

    /// <summary>Moves the first player onto the first portal, so the AABB overlap is exact.</summary>
    private void MovePlayerOntoPortal(int player)
    {
        int portal = _entities.GetPool<ZonePortalComponent>().Entities[0];
        _entities.GetPool<TransformComponent>().Get(player).Position =
            _entities.GetPool<TransformComponent>().Get(portal).Position;
    }
}
