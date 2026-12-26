using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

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
        Assert.Equal(3, _entities.GetPool<ZonePortalComponent>().Entities.Length);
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
    public void SunkenCatacombsLoadsAndItsPortalsResolveSpawnPointsBothWays()
    {
        List<string> warnings = new();
        ZoneTransitionService service = CreateService(LoadShippedLayout, warnings.Add);
        int player = CreatePlayer(Vector2.Zero);

        Assert.True(service.LoadZone("CursedWoods", "default", player));
        Assert.True(MovePlayerOntoPortal(player, "SunkenCatacombs"));
        new ZoneTransitionSystem(_entities, service).Update(0f);

        Assert.Equal("SunkenCatacombs", service.ActiveZoneId);
        Assert.Equal(36, service.ActiveLayout.Width);
        Assert.Equal(28, service.ActiveLayout.Height);
        Assert.Equal(
            ZoneLoaderService.GetSpawnCenter(service.ActiveLayout, 2, 14),
            _entities.GetPool<TransformComponent>().Get(player).Position);

        Assert.True(MovePlayerOntoPortal(player, "CursedWoods"));
        new ZoneTransitionSystem(_entities, service).Update(0f);

        Assert.Equal("CursedWoods", service.ActiveZoneId);
        Assert.Equal(
            ZoneLoaderService.GetSpawnCenter(service.ActiveLayout, 20, 3),
            _entities.GetPool<TransformComponent>().Get(player).Position);

        Assert.True(MovePlayerOntoPortal(player, "SunkenCatacombs"));
        new ZoneTransitionSystem(_entities, service).Update(0f);
        Assert.True(MovePlayerOntoPortal(player, "VaelmoorCamp"));
        new ZoneTransitionSystem(_entities, service).Update(0f);

        Assert.Equal("VaelmoorCamp", service.ActiveZoneId);
        Assert.Equal(
            ZoneLoaderService.GetSpawnCenter(service.ActiveLayout, 4, 8),
            _entities.GetPool<TransformComponent>().Get(player).Position);
        Assert.Empty(warnings);
    }

    [Fact]
    public void SunkenCatacombsShortcutGateOpensFromTheCatacombsSide()
    {
        List<string> warnings = new();
        ZoneTransitionService service = CreateService(LoadShippedLayout, warnings.Add);
        int player = CreatePlayer(Vector2.Zero);
        _entities.GetPool<StatsComponent>().Get(player).CurrentHealth = 100f;
        Assert.True(service.LoadZone("SunkenCatacombs", "from_camp", player));

        ComponentPool<WorldPropComponent> propPool = _entities.GetPool<WorldPropComponent>();
        int gate = EntityManager.InvalidEntity;

        for (int i = 0; i < propPool.Entities.Length; i++)
        {
            int candidate = propPool.Entities[i];

            if (propPool.Get(candidate).Kind == WorldPropKind.OneWayGate
                && propPool.Get(candidate).PropId == "SunkenCatacombsGate")
            {
                gate = candidate;
                break;
            }
        }

        Assert.NotEqual(EntityManager.InvalidEntity, gate);

        FakeInputSource source = new();
        InputService input = new(source);
        WorldPropSystem worldProps = new(_entities, _events, input);
        Vector2 gatePosition = _entities.GetPool<TransformComponent>().Get(gate).Position;
        ComponentPool<TransformComponent> transforms = _entities.GetPool<TransformComponent>();

        // Approaching from the camp portal side stays locked and only reports the locked message.
        transforms.Get(player).Position = gatePosition + new Vector2(40f, 0f);
        transforms.Get(player).FacingDirection = -Vector2.UnitX;
        PressInteract(source, input, worldProps);

        Assert.False(propPool.Get(gate).IsOpen);
        Assert.True(_entities.GetPool<ColliderComponent>().Get(gate).IsSolid);
        Assert.False(worldProps.IsShortcutUnlocked("SunkenCatacombsGate"));
        Assert.Equal(WorldPropMessageKind.GateLocked, worldProps.LastMessageKind);

        // Approaching from inside the Catacombs opens the shortcut permanently.
        transforms.Get(player).Position = gatePosition - new Vector2(40f, 0f);
        transforms.Get(player).FacingDirection = Vector2.UnitX;
        PressInteract(source, input, worldProps);

        Assert.True(propPool.Get(gate).IsOpen);
        Assert.False(_entities.GetPool<ColliderComponent>().Get(gate).IsSolid);
        Assert.True(worldProps.IsShortcutUnlocked("SunkenCatacombsGate"));
        Assert.Equal(WorldPropMessageKind.GateUnlocked, worldProps.LastMessageKind);

        // The camp-side gate with the same shortcut id opens after the shortcut is unlocked.
        Assert.True(service.LoadZone("VaelmoorCamp", "from_catacombs", player));
        worldProps.Update(0f);
        ComponentPool<WorldPropComponent> campProps = _entities.GetPool<WorldPropComponent>();
        bool foundCampGate = false;

        for (int i = 0; i < campProps.Entities.Length; i++)
        {
            WorldPropComponent prop = campProps.Get(campProps.Entities[i]);

            if (prop.Kind == WorldPropKind.OneWayGate && prop.PropId == "SunkenCatacombsGate")
            {
                foundCampGate = true;
                Assert.True(prop.IsOpen);
            }
        }

        Assert.True(foundCampGate);
        Assert.Empty(warnings);
    }

    [Fact]
    public void CharredAbbeyLoadsAndConnectsCampAndSunkenCatacombs()
    {
        List<string> warnings = new();
        ZoneTransitionService service = CreateService(LoadShippedLayout, warnings.Add);
        int player = CreatePlayer(Vector2.Zero);

        Assert.True(service.LoadZone("VaelmoorCamp", "default", player));
        Assert.True(MovePlayerOntoPortal(player, "CharredAbbey"));
        new ZoneTransitionSystem(_entities, service).Update(0f);

        Assert.Equal("CharredAbbey", service.ActiveZoneId);
        Assert.Equal(38, service.ActiveLayout.Width);
        Assert.Equal(30, service.ActiveLayout.Height);
        Assert.Equal(
            ZoneLoaderService.GetSpawnCenter(service.ActiveLayout, 19, 27),
            _entities.GetPool<TransformComponent>().Get(player).Position);
        Assert.True(service.ActiveLayout.CountSpawns(ZoneSpawnKind.Enemy) >= 6);

        ZoneDefinition abbey = _zones["CharredAbbey"];
        Assert.Equal(0.25f, abbey.AmbientDarkness, 3);
        Assert.Equal("AshenInquisitor", abbey.BossEnemyId);
        Assert.Contains(abbey.Props, prop => prop.Kind == WorldPropKind.OneWayGate && prop.ShortcutId == "CharredAbbeyGate");
        Assert.Contains(abbey.Portals, portal => portal.TargetZoneId == "VaelmoorCamp");
        Assert.Contains(abbey.Portals, portal => portal.TargetZoneId == "SunkenCatacombs");

        ComponentPool<BossComponent> bosses = _entities.GetPool<BossComponent>();
        Assert.NotEqual(0, bosses.Entities.Length);
        bool foundInquisitor = false;

        for (int i = 0; i < bosses.Entities.Length; i++)
        {
            if (bosses.Get(bosses.Entities[i]).BossNameKey == "boss.ashen_inquisitor.name")
            {
                foundInquisitor = true;
            }
        }

        Assert.True(foundInquisitor);

        Assert.True(MovePlayerOntoPortal(player, "VaelmoorCamp"));
        new ZoneTransitionSystem(_entities, service).Update(0f);
        Assert.Equal("VaelmoorCamp", service.ActiveZoneId);
        Assert.Equal(
            ZoneLoaderService.GetSpawnCenter(service.ActiveLayout, 10, 1),
            _entities.GetPool<TransformComponent>().Get(player).Position);

        Assert.True(service.LoadZone("CharredAbbey", "from_camp", player));
        Assert.True(MovePlayerOntoPortal(player, "SunkenCatacombs"));
        new ZoneTransitionSystem(_entities, service).Update(0f);
        Assert.Equal("SunkenCatacombs", service.ActiveZoneId);
        Assert.Equal(
            ZoneLoaderService.GetSpawnCenter(service.ActiveLayout, 33, 14),
            _entities.GetPool<TransformComponent>().Get(player).Position);
        Assert.Empty(warnings);
    }

    [Fact]
    public void AshenInquisitorEnragesSpeedAndLungesWhenTheLanternIsLit()
    {
        Assert.Equal(1.35f, AISystem.LanternEnrageSpeedMultiplier, 3);

        (EntityManager entities, AISystem ai, int player, int enemy) =
            CreateInquisitorScenario(lanternLit: false, new Vector2(300f, 0f));
        ai.Update(FrameTime);
        float calmSpeed = entities.GetPool<VelocityComponent>().Get(enemy).Velocity.Length();
        Assert.Equal(entities.GetPool<VelocityComponent>().Get(enemy).BaseSpeed, calmSpeed, 3);

        entities.GetPool<StealthComponent>().Get(player).IsLanternLit = true;
        ai.Update(FrameTime);
        float enragedSpeed = entities.GetPool<VelocityComponent>().Get(enemy).Velocity.Length();
        Assert.Equal(calmSpeed * AISystem.LanternEnrageSpeedMultiplier, enragedSpeed, 3);

        // At 180 px the calm Inquisitor only chases, while the enraged one starts its lunge early.
        (EntityManager calmEntities, AISystem calmAi, _, int calmEnemy) =
            CreateInquisitorScenario(lanternLit: false, new Vector2(180f, 0f));
        calmAi.Update(FrameTime);
        Assert.False(calmEntities.GetPool<AIComponent>().Get(calmEnemy).IsCharging);

        (EntityManager litEntities, AISystem litAi, _, int litEnemy) =
            CreateInquisitorScenario(lanternLit: true, new Vector2(180f, 0f));
        litAi.Update(FrameTime);
        AIComponent litAiState = litEntities.GetPool<AIComponent>().Get(litEnemy);
        ActionStateComponent litAction = litEntities.GetPool<ActionStateComponent>().Get(litEnemy);
        EnemyDefinition definition = DataLoader.LoadEnemies()["AshenInquisitor"];

        Assert.True(litAiState.IsCharging);
        Assert.Equal(AIState.Attack, litAiState.State);
        Assert.Equal(definition.WindupDuration * AISystem.LanternEnrageAttackIntervalMultiplier, litAction.WindupDuration, 3);
        Assert.Equal(definition.RecoveryDuration * AISystem.LanternEnrageAttackIntervalMultiplier, litAction.RecoveryDuration, 3);
    }

    private static (EntityManager Entities, AISystem AI, int Player, int Enemy) CreateInquisitorScenario(
        bool lanternLit,
        Vector2 playerOffset)
    {
        EntityManager entities = new();
        EnemyDefinition definition = DataLoader.LoadEnemies()["AshenInquisitor"];

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(playerOffset));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StealthComponent(isLanternLit: lanternLit));

        int enemy = entities.CreateEntity();
        entities.AddComponent(enemy, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        entities.AddComponent(enemy, new VelocityComponent(definition.MoveSpeed));
        entities.AddComponent(enemy, new FactionComponent(definition.Faction, isUnaware: false));
        entities.AddComponent(enemy, new StatsComponent("AshenInquisitor", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = definition.MaxHealth,
            MaxHealth = definition.MaxHealth,
        });
        entities.AddComponent(enemy, new ActionStateComponent(ActionPhase.None));
        entities.AddComponent(enemy, DataLoader.CreateAIComponent(definition, Vector2.Zero));

        return (entities, new AISystem(entities), player, enemy);
    }

    private const float FrameTime = 1f / 60f;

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

    [Fact]
    public void BlackmireBastionPortalRequiresBothTheMireAndAbbeySeals()
    {
        List<string> warnings = new();
        ZoneTransitionService service = CreateService(LoadShippedLayout, warnings.Add);
        int player = CreatePlayer(Vector2.Zero);

        Assert.True(service.LoadZone("AshSwamp", "default", player));
        ZoneTransitionSystem transition = new(_entities, service);

        Assert.True(MovePlayerOntoPortal(player, "BlackmireBastion"));
        transition.Update(0f);
        Assert.Equal("AshSwamp", service.ActiveZoneId);

        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        inventory.Items.Add(new InventorySlot("SwampHeart", 1));
        MovePlayerOffPortals(player);
        transition.Update(0f);
        MovePlayerOntoPortal(player, "BlackmireBastion");
        transition.Update(0f);
        Assert.Equal("AshSwamp", service.ActiveZoneId);

        inventory.Items.Add(new InventorySlot("AbbeySeal", 1));
        MovePlayerOffPortals(player);
        transition.Update(0f);
        MovePlayerOntoPortal(player, "BlackmireBastion");
        transition.Update(0f);
        Assert.Equal("BlackmireBastion", service.ActiveZoneId);
        Assert.Equal(40, service.ActiveLayout.Width);
        Assert.Equal(32, service.ActiveLayout.Height);
        Assert.Equal(
            ZoneLoaderService.GetSpawnCenter(service.ActiveLayout, 20, 29),
            _entities.GetPool<TransformComponent>().Get(player).Position);
        Assert.True(service.ActiveLayout.CountSpawns(ZoneSpawnKind.Enemy) >= 6);

        ComponentPool<BossComponent> bosses = _entities.GetPool<BossComponent>();
        bool foundShepherd = false;

        for (int i = 0; i < bosses.Entities.Length; i++)
        {
            if (bosses.Get(bosses.Entities[i]).BossNameKey == "boss.void_shepherd.name")
            {
                foundShepherd = true;
            }
        }

        Assert.True(foundShepherd);
        Assert.Empty(warnings);
    }

    [Fact]
    public void BlackmireBastionPortalAcceptsMireheartRelicInsteadOfSwampHeart()
    {
        ZoneTransitionService service = CreateService(LoadShippedLayout);
        int player = CreatePlayer(Vector2.Zero);

        Assert.True(service.LoadZone("AshSwamp", "default", player));
        InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(player);
        inventory.Items.Add(new InventorySlot("MireheartRelic", 1));
        inventory.Items.Add(new InventorySlot("AbbeySeal", 1));

        Assert.True(MovePlayerOntoPortal(player, "BlackmireBastion"));
        new ZoneTransitionSystem(_entities, service).Update(0f);

        Assert.Equal("BlackmireBastion", service.ActiveZoneId);
    }

    [Fact]
    public void VoidShepherdSpawnsTwoOneHealthClonesAtSixtyAndThirtyPercentHealth()
    {
        EntityManager entities = new();
        EnemyDefinition shepherd = DataLoader.LoadEnemies()["VoidShepherd"];
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(new Vector2(300f, 0f)));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StealthComponent());
        int boss = DataLoader.SpawnEnemy(entities, shepherd, Vector2.Zero);
        AISystem ai = new(entities);
        ComponentPool<StatsComponent> stats = entities.GetPool<StatsComponent>();
        ComponentPool<AIComponent> ais = entities.GetPool<AIComponent>();
        ComponentPool<SpriteComponent> sprites = entities.GetPool<SpriteComponent>();

        stats.Get(boss).CurrentHealth = stats.Get(boss).MaxHealth * 0.61f;
        ai.Update(FrameTime);
        Assert.Equal(0, CountShadowClones(ais));

        stats.Get(boss).CurrentHealth = stats.Get(boss).MaxHealth * 0.60f;
        ai.Update(FrameTime);
        Assert.Equal(2, CountShadowClones(ais));

        ai.Update(FrameTime);
        Assert.Equal(2, CountShadowClones(ais));

        stats.Get(boss).CurrentHealth = stats.Get(boss).MaxHealth * 0.30f;
        ai.Update(FrameTime);
        Assert.Equal(4, CountShadowClones(ais));

        stats.Get(boss).CurrentHealth = stats.Get(boss).MaxHealth * 0.10f;
        ai.Update(FrameTime);
        Assert.Equal(4, CountShadowClones(ais));

        for (int i = 0; i < ais.Entities.Length; i++)
        {
            int entity = ais.Entities[i];

            if (!ais.Get(entity).IsShadowClone)
            {
                continue;
            }

            Assert.Equal(1f, stats.Get(entity).CurrentHealth);
            Assert.Equal(1f, stats.Get(entity).MaxHealth);
            Assert.Equal("boss_void_shepherd", sprites.Get(entity).TextureKey);
        }

        Assert.Equal(new Color(0xFF, 0xD2, 0x7A), RenderSystem.VoidShepherdCoreGlowColor);
        Assert.Equal(RenderSystem.VoidShepherdCloneColor.R, RenderSystem.VoidShepherdCloneColor.G);
        Assert.Equal(RenderSystem.VoidShepherdCloneColor.G, RenderSystem.VoidShepherdCloneColor.B);
        Assert.True(RenderSystem.ShouldRenderVoidShepherdCoreGlow(false, Vector2.Zero, new Vector2(140f, 0f), true));
        Assert.False(RenderSystem.ShouldRenderVoidShepherdCoreGlow(false, Vector2.Zero, new Vector2(141f, 0f), true));
        Assert.False(RenderSystem.ShouldRenderVoidShepherdCoreGlow(false, Vector2.Zero, new Vector2(40f, 0f), false));
        Assert.False(RenderSystem.ShouldRenderVoidShepherdCoreGlow(true, Vector2.Zero, new Vector2(40f, 0f), true));
    }

    private static int CountShadowClones(ComponentPool<AIComponent> ais)
    {
        int count = 0;

        for (int i = 0; i < ais.Entities.Length; i++)
        {
            if (ais.Get(ais.Entities[i]).IsShadowClone)
            {
                count++;
            }
        }

        return count;
    }

    private void MovePlayerOffPortals(int player)
    {
        _entities.GetPool<TransformComponent>().Get(player).Position = new Vector2(-512f, -512f);
    }

    private ZoneTransitionService CreateService(
        Func<ZoneDefinition, ZoneMapLayout?>? layoutLoader = null,
        Action<string>? warningSink = null)
    {
        return new ZoneTransitionService(
            _entities,
            _events,
            _zones,
            _enemies,
            layoutLoader,
            warningSink);
    }

    private static ZoneMapLayout? LoadShippedLayout(ZoneDefinition zone)
    {
        string rawPath = Path.Combine(
            AppContext.BaseDirectory,
            AssetManager.ContentFolderName,
            AssetManifest.RawContentFolderName,
            zone.MapPath);
        string path = File.Exists(rawPath) ? rawPath : Path.Combine(AppContext.BaseDirectory, zone.MapPath);

        if (!File.Exists(path))
        {
            return null;
        }

        Color[] pixels = PngMapReader.Read(path, out int width, out int height);
        return ZoneLoaderService.ParseLayout(pixels, width, height);
    }

    private static void PressInteract(FakeInputSource source, InputService input, WorldPropSystem system)
    {
        source.Keyboard = new KeyboardState(Keys.E);
        input.Update();
        system.Update(0f);
        source.Keyboard = new KeyboardState();
        input.Update();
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

    /// <summary>Moves the player onto the first portal that targets the given zone.</summary>
    private bool MovePlayerOntoPortal(int player, string targetZoneId)
    {
        ComponentPool<ZonePortalComponent> portals = _entities.GetPool<ZonePortalComponent>();

        for (int i = 0; i < portals.Entities.Length; i++)
        {
            int portal = portals.Entities[i];

            if (portals.Get(portal).TargetZoneId != targetZoneId)
            {
                continue;
            }

            _entities.GetPool<TransformComponent>().Get(player).Position =
                _entities.GetPool<TransformComponent>().Get(portal).Position;
            return true;
        }

        return false;
    }

    private sealed class FakeInputSource : IInputSource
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
}
