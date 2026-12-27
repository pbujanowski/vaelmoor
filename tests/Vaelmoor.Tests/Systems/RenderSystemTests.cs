using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class RenderSystemTests
{
    [Fact]
    public void TexturePixelSizeIsDecoupledFromWorldTileSize()
    {
        Assert.Equal(128, RenderSystem.TexturePixelSize);
        Assert.Equal(64f, RenderSystem.WorldTileSize);
        Assert.Equal(256, RenderSystem.BossTexturePixelSize);
        Assert.Equal(64, RenderSystem.WeaponTexturePixelSize);
        Assert.Equal(2f, RenderSystem.TexelsPerWorldUnit, 3);
        Assert.Equal(0.5f, RenderSystem.TexelWorldSize, 3);
        Assert.Equal(RenderSystem.TexturePixelSize / RenderSystem.WorldTileSize, RenderSystem.TexelsPerWorldUnit, 3);

        Assert.Equal(new Point(128, 128), RenderSystem.GetTextureFrameSize(128, 128));
        Assert.Equal(new Point(256, 256), RenderSystem.GetTextureFrameSize(256, 256));
        Assert.Equal(new Point(64, 64), RenderSystem.GetTextureFrameSize(64, 64));
        Assert.Equal(new Point(128, 128), RenderSystem.GetTextureFrameSize(512, 128));

        Assert.Equal(
            new Rectangle(0, 0, 128, 128),
            RenderSystem.GetSourceRectangle(128, 128, RenderSystem.GetTextureFrameSize(128, 128), 0));
        Assert.Equal(
            new Rectangle(256, 0, 128, 128),
            RenderSystem.GetSourceRectangle(512, 128, RenderSystem.GetTextureFrameSize(512, 128), 2));
    }

    [Theory]
    [InlineData(1920, 1080, 1f)]
    [InlineData(3840, 2160, 2f)]
    public void StandardAndBossTexturesMapToIntegerScreenPixelsAt1080pAnd4K(
        int windowWidth,
        int windowHeight,
        float expectedScreenPixelsPerTexel)
    {
        ViewportManager viewport = new(windowWidth, windowHeight);
        Camera2D camera = new(viewport.VirtualWidth, viewport.VirtualHeight);
        Rectangle destination = viewport.PresentDestination;
        float presentationScale = destination.Width / (float)viewport.VirtualWidth;
        Point standardWorld = RenderSystem.GetWorldFrameSize("player_vanguard", 128, 128, new Point(64, 64));
        Point bossWorld = RenderSystem.GetWorldFrameSize("boss_mire_sovereign", 256, 256, new Point(128, 128));

        float standardScreen = standardWorld.X * camera.Zoom * presentationScale;
        float bossScreen = bossWorld.X * camera.Zoom * presentationScale;
        float standardPerTexel = standardScreen / RenderSystem.TexturePixelSize;
        float bossPerTexel = bossScreen / RenderSystem.BossTexturePixelSize;

        Assert.Equal(1920, viewport.VirtualWidth);
        Assert.Equal(1080, viewport.VirtualHeight);
        Assert.Equal(expectedScreenPixelsPerTexel, presentationScale, 3);
        Assert.Equal(128f * expectedScreenPixelsPerTexel, standardScreen, 3);
        Assert.Equal(256f * expectedScreenPixelsPerTexel, bossScreen, 3);
        Assert.Equal(expectedScreenPixelsPerTexel, standardPerTexel, 3);
        Assert.Equal(expectedScreenPixelsPerTexel, bossPerTexel, 3);
        Assert.Equal(MathF.Round(standardScreen), standardScreen, 3);
        Assert.Equal(MathF.Round(bossScreen), bossScreen, 3);
    }

    [Fact]
    public void SixteenByTenHandheldFallbackRemainsCrispAndCoversTheViewport()
    {
        ViewportManager viewport = new(1280, 800);
        Camera2D camera = new(viewport.VirtualWidth, viewport.VirtualHeight);
        Point standardWorld = RenderSystem.GetWorldFrameSize("player_vanguard", 128, 128, new Point(64, 64));

        Assert.Equal(1728, viewport.VirtualWidth);
        Assert.Equal(new Rectangle(0, 0, 1280, 800), viewport.PresentDestination);
        Assert.Equal(SamplerState.PointClamp, ViewportManager.BackBufferSampler);
        Assert.Equal(1280f / 1728f, ViewportManager.GetPresentationScale(1280, 800), 4);
        Assert.Equal(13.5f, viewport.VirtualWidth / (RenderSystem.WorldTileSize * camera.Zoom), 3);
        Assert.Equal(64, standardWorld.X);
        Assert.Equal(128f, standardWorld.X * camera.Zoom, 3);
    }

    [Fact]
    public void WorldFrameMapsStandard128TextureToOne64UnitTile()
    {
        // Authored component frame (64) and a stale 128 frame both draw at one world tile.
        Assert.Equal(new Point(64, 64), RenderSystem.GetWorldFrameSize("player_vanguard", 128, 128, new Point(64, 64)));
        Assert.Equal(new Point(64, 64), RenderSystem.GetWorldFrameSize("player_vanguard", 128, 128, new Point(128, 128)));
        Assert.Equal(new Point(64, 64), RenderSystem.GetWorldFrameSize("wpn_sword", 64, 64, new Point(64, 64)));
    }

    [Fact]
    public void WorldFrameKeepsBossAuthoredSizeAndSmallComponentFrames()
    {
        // Bosses keep their authored footprint for T8.3; crafted small frames (loot 16u) keep their size.
        Assert.Equal(new Point(128, 128), RenderSystem.GetWorldFrameSize("boss_mire_sovereign", 256, 256, new Point(128, 128)));
        Assert.Equal(new Point(16, 16), RenderSystem.GetWorldFrameSize("loot_drop", 32, 32, new Point(16, 16)));
        Assert.Equal(new Point(16, 16), RenderSystem.GetWorldFrameSize("loot_drop", 128, 128, new Point(16, 16)));
    }

    [Fact]
    public void DetachedGearWorldSizesMatchTheTwoPixelsPerUnitTier()
    {
        // T13.2: 64 px gear draws at 32 u so it shares the body density and lands on the pixel grid.
        Assert.Equal(32f, RenderSystem.WeaponWorldSize, 3);
        Assert.Equal(32f, RenderSystem.ShieldWorldSize, 3);
        Assert.Equal(RenderSystem.WeaponTexturePixelSize, RenderSystem.WeaponWorldSize * Camera2D.DefaultZoom, 3);
        Assert.Equal(
            RenderSystem.WeaponWorldSize * Camera2D.DefaultZoom,
            MathF.Round(RenderSystem.WeaponWorldSize * Camera2D.DefaultZoom),
            3);

        Vector2 anchor = RenderSystem.GetMainHandAnchor(FacingCardinal.Right);
        Vector2 snapped = Camera2D.SnapToPixelGrid(anchor, Camera2D.DefaultZoom);

        Assert.Equal(anchor, snapped);
    }

    [Fact]
    public void TextureFrameSizeHandlesDegenerateSizes()
    {
        Assert.Equal(new Point(128, 128), RenderSystem.GetTextureFrameSize(0, 0));
        Assert.Equal(new Point(128, 128), RenderSystem.GetTextureFrameSize(-4, 64));
        Assert.Equal(new Point(64, 96), RenderSystem.GetTextureFrameSize(64, 96));
    }

    [Fact]
    public void DestinationRectangleIsCenteredOnThePosition()
    {
        Rectangle destination = RenderSystem.GetDestinationRectangle(new Vector2(100f, 100f), new Point(64, 64));

        Assert.Equal(new Rectangle(68, 68, 64, 64), destination);
        Assert.Equal(100f, destination.Center.X, 3);
        Assert.Equal(100f, destination.Center.Y, 3);
    }

    [Fact]
    public void DestinationRectangleUsesTheFrameSize()
    {
        Rectangle destination = RenderSystem.GetDestinationRectangle(new Vector2(100f, 50f), new Point(40, 24));

        Assert.Equal(new Rectangle(80, 38, 40, 24), destination);
    }

    [Fact]
    public void DestinationRectangleMatchesTheColliderBoundsOfTheSameSize()
    {
        Vector2 position = new(300f, 200f);
        Rectangle destination = RenderSystem.GetDestinationRectangle(position, new Point(52, 34));
        Rectangle bounds = CollisionSystem.GetWorldBounds(position, new ColliderComponent(52, 34, isSolid: true));

        Assert.Equal(bounds, destination);
    }

    [Fact]
    public void DestinationRectangleFallsBackToTheDefaultFrameSize()
    {
        Rectangle destination = RenderSystem.GetDestinationRectangle(Vector2.Zero, default);

        Assert.Equal(SpriteComponent.DefaultFrameSize.X, destination.Width);
        Assert.Equal(SpriteComponent.DefaultFrameSize.Y, destination.Height);
    }

    [Fact]
    public void FacingPointerFollowsTheNormalizedFacing()
    {
        Vector2 end = RenderSystem.GetFacingPointerEnd(Vector2.Zero, new Vector2(3f, 0f), 10f);

        Assert.Equal(10f, end.X, 3);
        Assert.Equal(0f, end.Y, 3);
    }

    [Fact]
    public void FacingPointerDefaultsToDownForAZeroVector()
    {
        Vector2 end = RenderSystem.GetFacingPointerEnd(Vector2.Zero, Vector2.Zero, 10f);

        Assert.Equal(0f, end.X, 3);
        Assert.Equal(10f, end.Y, 3);
    }

    [Fact]
    public void FacingPointerIsDiagonalForDiagonalFacing()
    {
        Vector2 end = RenderSystem.GetFacingPointerEnd(Vector2.Zero, new Vector2(1f, 1f), 10f);

        Assert.Equal(7.071f, end.X, 3);
        Assert.Equal(7.071f, end.Y, 3);
    }

    [Fact]
    public void GreyboxColorIsStableForTheSameKey()
    {
        Assert.Equal(RenderSystem.GetGreyboxColor("player/vanguard"), RenderSystem.GetGreyboxColor("player/vanguard"));
    }

    [Fact]
    public void GreyboxColorDiffersForDifferentKeys()
    {
        Assert.NotEqual(RenderSystem.GetGreyboxColor("player/vanguard"), RenderSystem.GetGreyboxColor("world/wall"));
    }

    [Fact]
    public void GreyboxColorIsOpaque()
    {
        Assert.Equal(255, RenderSystem.GetGreyboxColor("world/wall").A);
        Assert.Equal(255, RenderSystem.GetGreyboxColor(null).A);
        Assert.Equal(255, RenderSystem.GetGreyboxColor(string.Empty).A);
    }

    [Fact]
    public void GreyboxColorOfAnEmptyKeyIsNeutral()
    {
        Assert.Equal(RenderSystem.GetGreyboxColor(null), RenderSystem.GetGreyboxColor(string.Empty));
    }

    [Fact]
    public void BiomeWallsHaveDistinctGreyboxColors()
    {
        Color camp = RenderSystem.GetGreyboxColor("wall_camp");
        Color woods = RenderSystem.GetGreyboxColor("wall_woods");
        Color swamp = RenderSystem.GetGreyboxColor("wall_swamp");

        Assert.NotEqual(camp, woods);
        Assert.NotEqual(camp, swamp);
        Assert.NotEqual(woods, swamp);
        Assert.NotEqual(RenderSystem.GetGreyboxColor("world_wall"), camp);
    }

    [Fact]
    public void BiomeWallGreyboxesAreOpaqueAndWarmOrEarthy()
    {
        Color camp = RenderSystem.GetGreyboxColor("wall_camp");
        Color woods = RenderSystem.GetGreyboxColor("wall_woods");
        Color swamp = RenderSystem.GetGreyboxColor("wall_swamp");

        Assert.Equal(255, camp.A);
        Assert.Equal(255, woods.A);
        Assert.Equal(255, swamp.A);

        // Warm timber brown, deep forest green and sickly olive each keep their character.
        Assert.True(camp.R > camp.G && camp.G > camp.B);
        Assert.True(woods.G > woods.R && woods.G > woods.B);
        Assert.True(swamp.G > swamp.B);
    }

    [Fact]
    public void PortalGreyboxIsCyan()
    {
        Color portal = RenderSystem.GetGreyboxColor("world_portal");

        Assert.Equal(255, portal.A);
        Assert.True(portal.B > portal.R);
        Assert.True(portal.G > portal.R);
    }

    [Fact]
    public void NoFlashWhenNotInWindup()
    {
        Assert.Equal(Color.White, RenderSystem.GetFlashColor(isWindup: false, time: 0.2f));
        Assert.Equal(Color.White, RenderSystem.GetFlashColor(isWindup: false, time: 0f));
    }

    [Fact]
    public void WindupFlashAlternatesWhiteAndRed()
    {
        Assert.Equal(Color.White, RenderSystem.GetFlashColor(isWindup: true, time: 0f));
        Assert.NotEqual(Color.White, RenderSystem.GetFlashColor(isWindup: true, time: 0.2f));
        Assert.Equal(Color.White, RenderSystem.GetFlashColor(isWindup: true, time: 0.25f));
    }

    [Fact]
    public void DisplayTintKeepsTheSpriteTintOutsideWindup()
    {
        SpriteComponent sprite = new("player/vanguard", new Point(64, 64), new Color(200, 100, 50));

        Assert.Equal(sprite.Tint, RenderSystem.GetDisplayTint(sprite, isWindup: false, time: 1f));
        Assert.Equal(sprite.Tint, RenderSystem.GetDisplayTint(sprite, isWindup: false, time: 0.2f));
    }

    [Fact]
    public void NegativeTimeCountsAsTheFirstWindupBeat()
    {
        Assert.Equal(Color.White, RenderSystem.GetFlashColor(isWindup: true, time: -1f));
    }

    [Fact]
    public void MultiplyTintMultipliesEveryChannel()
    {
        Color first = new(255, 128, 0, 255);
        Color second = new(128, 255, 0, 255);

        Color result = RenderSystem.MultiplyTint(first, second);

        Assert.Equal(new Color(128, 128, 0, 255), result);
    }

    [Fact]
    public void DisplayTintKeepsASaturatedTintThroughTheWhiteFlash()
    {
        SpriteComponent sprite = new("player/vanguard", new Point(64, 64), new Color(200, 100, 50));

        Assert.Equal(sprite.Tint, RenderSystem.GetDisplayTint(sprite, isWindup: true, time: 0f));
    }

    [Fact]
    public void DisplayTintTurnsRedDuringTheWindupBeat()
    {
        SpriteComponent sprite = new("player/vanguard", new Point(64, 64), Color.White);

        Color tint = RenderSystem.GetDisplayTint(sprite, isWindup: true, time: 0.2f);

        Assert.True(tint.R > tint.G);
        Assert.True(tint.R > tint.B);
    }

    [Fact]
    public void LowerYIsDrawnBeforeHigherY()
    {
        EntityManager entities = new();
        int upper = AddSprite(entities, new Vector2(0f, 100f));
        int lower = AddSprite(entities, new Vector2(0f, 300f));
        RenderSystem.RenderEntry[] buffer = new RenderSystem.RenderEntry[8];

        int count = CollectAndSort(entities, buffer);

        Assert.Equal(2, count);
        Assert.Equal(upper, buffer[0].EntityId);
        Assert.Equal(lower, buffer[1].EntityId);
    }

    [Fact]
    public void ColliderBottomEdgeOverridesTheCenterForSorting()
    {
        EntityManager entities = new();
        int tallLowerCenter = AddSprite(entities, new Vector2(0f, 90f));
        int shortHigherCenter = AddSprite(entities, new Vector2(0f, 100f));

        // The tall entity's center is higher on screen, but its feet (90 + 50) are below the short one's (100 + 5).
        entities.AddComponent(tallLowerCenter, new ColliderComponent(20, 100, isSolid: true));
        entities.AddComponent(shortHigherCenter, new ColliderComponent(20, 10, isSolid: true));

        RenderSystem.RenderEntry[] buffer = new RenderSystem.RenderEntry[8];

        CollectAndSort(entities, buffer);

        Assert.Equal(shortHigherCenter, buffer[0].EntityId);
        Assert.Equal(tallLowerCenter, buffer[1].EntityId);
        Assert.Equal(105f, buffer[0].SortY, 3);
        Assert.Equal(140f, buffer[1].SortY, 3);
    }

    [Fact]
    public void SortYIsTheColliderBottomEdge()
    {
        ColliderComponent collider = new(new Rectangle(0, 0, 20, 40), new Vector2(0f, 6f), isSolid: true);

        float sortY = RenderSystem.GetSortY(new Vector2(12f, 30f), collider);

        Assert.Equal(56f, sortY, 3);
    }

    [Fact]
    public void SortYWithoutAColliderIsTheCenter()
    {
        EntityManager entities = new();
        int entity = AddSprite(entities, new Vector2(5f, 42f));
        RenderSystem.RenderEntry[] buffer = new RenderSystem.RenderEntry[4];

        CollectAndSort(entities, buffer);

        Assert.Equal(42f, buffer[0].SortY, 3);
        Assert.Equal(entity, buffer[0].EntityId);
    }

    [Fact]
    public void SpritesWithoutATransformAreSkipped()
    {
        EntityManager entities = new();
        int renderable = AddSprite(entities, new Vector2(0f, 10f));
        int orphan = entities.CreateEntity();
        entities.AddComponent(orphan, new SpriteComponent("orphan/sprite"));
        RenderSystem.RenderEntry[] buffer = new RenderSystem.RenderEntry[4];

        int count = CollectAndSort(entities, buffer);

        Assert.Equal(1, count);
        Assert.Equal(renderable, buffer[0].EntityId);
    }

    [Fact]
    public void EqualDepthFallsBackToTheEntityIdForDeterminism()
    {
        EntityManager entities = new();
        int first = AddSprite(entities, new Vector2(0f, 50f));
        int second = AddSprite(entities, new Vector2(0f, 50f));
        RenderSystem.RenderEntry[] buffer = new RenderSystem.RenderEntry[4];

        CollectAndSort(entities, buffer);

        Assert.Equal(Math.Min(first, second), buffer[0].EntityId);
        Assert.Equal(Math.Max(first, second), buffer[1].EntityId);
    }

    [Fact]
    public void CollectingThrowsWhenTheBufferIsTooSmall()
    {
        EntityManager entities = new();
        AddSprite(entities, Vector2.Zero);
        AddSprite(entities, Vector2.Zero);
        RenderSystem.RenderEntry[] buffer = new RenderSystem.RenderEntry[1];

        Assert.Throws<ArgumentException>(() =>
            RenderSystem.CollectRenderEntries(
                entities.GetPool<SpriteComponent>().Entities,
                entities.GetPool<TransformComponent>(),
                entities.GetPool<ColliderComponent>(),
                buffer));
    }

    [Fact]
    public void SortingAnEmptySpanDoesNothing()
    {
        RenderSystem.SortRenderEntries(Span<RenderSystem.RenderEntry>.Empty);
    }

    [Fact]
    public void SortingUsesThePreallocatedBufferInPlace()
    {
        RenderSystem.RenderEntry[] buffer =
        [
            new RenderSystem.RenderEntry(7, 300f),
            new RenderSystem.RenderEntry(3, 100f),
            new RenderSystem.RenderEntry(5, 200f),
        ];

        RenderSystem.SortRenderEntries(buffer.AsSpan());

        Assert.Equal(3, buffer[0].EntityId);
        Assert.Equal(5, buffer[1].EntityId);
        Assert.Equal(7, buffer[2].EntityId);
    }

    [Fact]
    public void SortingADenseBufferDoesNotAllocate()
    {
        RenderSystem.RenderEntry[] buffer = new RenderSystem.RenderEntry[RenderSystem.InitialSortCapacity];

        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] = new RenderSystem.RenderEntry(i, (i * 37) % buffer.Length);
        }

        // Warm up JIT and the static comparison delegate before measuring.
        RenderSystem.SortRenderEntries(buffer.AsSpan());

        long before = GC.GetAllocatedBytesForCurrentThread();
        RenderSystem.SortRenderEntries(buffer.AsSpan());
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, after - before);
    }

    [Fact]
    public void SnappedDrawPositionLandsOnExactScreenPixels()
    {
        TransformComponent transform = new(new Vector2(100.37f, 50.81f));
        Vector2 visualOffset = new(0.23f, -0.41f);
        float zoom = Camera2D.DefaultZoom;

        Vector2 snapped = RenderSystem.GetSnappedDrawPosition(transform.Position, visualOffset, zoom);

        Assert.Equal(0f, (snapped.X * zoom) - MathF.Round(snapped.X * zoom), 3);
        Assert.Equal(0f, (snapped.Y * zoom) - MathF.Round(snapped.Y * zoom), 3);
        Assert.Equal(new Vector2(100.37f, 50.81f), transform.Position);
    }

    [Fact]
    public void SnappedDrawPositionIsDeterministicForTheSameInput()
    {
        Vector2 position = new(12.123f, -7.777f);
        Vector2 offset = new(0.05f, 0.09f);

        Vector2 first = RenderSystem.GetSnappedDrawPosition(position, offset, 1.5f);
        Vector2 second = RenderSystem.GetSnappedDrawPosition(position, offset, 1.5f);
        Vector2 again = RenderSystem.GetSnappedDrawPosition(position, offset, 1.5f);

        Assert.Equal(first, second);
        Assert.Equal(first, again);
    }

    [Fact]
    public void CameraViewMatrixSnapsTranslationButKeepsSubPixelPosition()
    {
        Camera2D camera = new(1920, 1080);
        camera.SnapTo(new Vector2(10.37f, -4.81f));

        Matrix view = camera.GetViewMatrix();

        Assert.Equal(MathF.Round(view.M41), view.M41, 3);
        Assert.Equal(MathF.Round(view.M42), view.M42, 3);
        Assert.Equal(10.37f, camera.Position.X, 3);
        Assert.Equal(-4.81f, camera.Position.Y, 3);
    }

    [Fact]
    public void SnappingAndViewMatrixDoNotAllocate()
    {
        Camera2D camera = new(1920, 1080);
        camera.SnapTo(new Vector2(3.333f, 7.777f));
        camera.Shake(4f, 0.5f);
        camera.UpdateShake(0.1f);
        Vector2 position = new(42.123f, 19.987f);
        ZoneComponent zone = new("Test", ZoneKind.Dark, "", "", "", ambientDarkness: 0.8f, lanternLightRadius: 260f, unlitLightRadius: 90f);

        // Warm up JIT and the matrix math before measuring.
        _ = RenderSystem.GetSnappedDrawPosition(position, Vector2.One, camera.Zoom);
        _ = camera.GetSnappedPosition();
        _ = camera.GetViewMatrix();
        _ = RenderSystem.WorldToScreen(position, camera);
        _ = Camera2D.SnapToPixelGrid(position, camera.Zoom);
        _ = RenderSystem.SnapToTexelGrid(position);
        _ = RenderSystem.GetLightRadius(in zone, isLanternLit: true);
        _ = RenderSystem.GetDarknessTint(0.5f);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            _ = RenderSystem.GetSnappedDrawPosition(position, Vector2.One, camera.Zoom);
            _ = camera.GetSnappedPosition();
            _ = camera.GetViewMatrix();
            _ = RenderSystem.WorldToScreen(position, camera);
            _ = Camera2D.SnapToPixelGrid(position, camera.Zoom);
            _ = RenderSystem.SnapToTexelGrid(position);
            _ = RenderSystem.GetLightRadius(in zone, isLanternLit: true);
            _ = RenderSystem.GetDarknessTint(0.5f);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, after - before);
    }

    [Fact]
    public void WorldToScreenMatchesTheViewMatrixDuringCameraShake()
    {
        Camera2D camera = new(1920, 1080)
        {
            Position = new Vector2(100.37f, -42.81f),
        };
        camera.Shake(8f, 0.5f);
        Vector2 world = new(123.23f, -31.17f);

        for (int i = 0; i < 10; i++)
        {
            camera.UpdateShake(1f / 60f);
            Vector2 projected = RenderSystem.WorldToScreen(world, camera);
            Vector2 byMatrix = Vector2.Transform(world, camera.GetViewMatrix());

            Assert.Equal(byMatrix.X, projected.X, 3);
            Assert.Equal(byMatrix.Y, projected.Y, 3);

            Vector2 snappedWorld = Camera2D.SnapToPixelGrid(world, camera.Zoom);
            Vector2 snappedScreen = RenderSystem.WorldToScreen(snappedWorld, camera);
            Assert.Equal(MathF.Round(snappedScreen.X), snappedScreen.X, 3);
            Assert.Equal(MathF.Round(snappedScreen.Y), snappedScreen.Y, 3);
        }
    }

    [Theory]
    [InlineData(1920, 1080, 960f)]
    [InlineData(1280, 800, 864f)]
    public void DarknessAndLightBoundsUseTheVirtualViewport(int windowWidth, int windowHeight, float expectedCenterX)
    {
        ViewportManager viewport = new(windowWidth, windowHeight);
        Camera2D camera = new(viewport.VirtualWidth, viewport.VirtualHeight)
        {
            Position = new Vector2(500f, -200f),
        };
        ZoneComponent zone = new("Test", ZoneKind.Dark, "", "", "", ambientDarkness: 0.8f, lanternLightRadius: 260f, unlitLightRadius: 90f);

        Vector2 center = RenderSystem.WorldToScreen(camera.Position, camera);
        float litRadius = RenderSystem.GetLightRadius(in zone, isLanternLit: true);
        float unlitRadius = RenderSystem.GetLightRadius(in zone, isLanternLit: false);
        float screenRadius = litRadius * camera.Zoom;

        Assert.Equal(expectedCenterX, center.X, 3);
        Assert.Equal(540f, center.Y, 3);
        Assert.Equal(260f, litRadius, 3);
        Assert.Equal(90f, unlitRadius, 3);
        Assert.Equal(520f, screenRadius, 3);

        int r = (int)MathF.Ceiling(screenRadius);
        int left = (int)MathF.Round(center.X) - r;
        int right = (int)MathF.Round(center.X) + r;
        int top = (int)MathF.Round(center.Y) - r;
        int bottom = (int)MathF.Round(center.Y) + r;

        Assert.InRange(left, 0, viewport.VirtualWidth);
        Assert.InRange(right, 0, viewport.VirtualWidth);
        Assert.InRange(top, 0, viewport.VirtualHeight);
        Assert.InRange(bottom, 0, viewport.VirtualHeight);
        Assert.Equal((byte)MathF.Round(0.8f * 255f), RenderSystem.GetDarknessTint(0.8f).A);
    }

    [Fact]
    public void FloorTileCoordinatesSnapToTheTexelGrid()
    {
        Vector2 origin = RenderSystem.SnapToTexelGrid(new Vector2(128f, 192f));

        Assert.Equal(new Vector2(128f, 192f), origin);
        Assert.Equal(0f, origin.X % RenderSystem.TexelWorldSize, 3);
        Assert.Equal(0f, origin.Y % RenderSystem.TexelWorldSize, 3);
    }

    private static int AddSprite(EntityManager entities, Vector2 position)
    {
        int entity = entities.CreateEntity();
        entities.AddComponent(entity, new TransformComponent(position));
        entities.AddComponent(entity, new SpriteComponent("test/sprite"));
        return entity;
    }

    [Fact]
    public void InteractionRangeThresholdIs72()
    {
        Assert.Equal(72f, RenderSystem.InteractionRange);
        Assert.True(RenderSystem.IsInteractionRange(72f));
        Assert.False(RenderSystem.IsInteractionRange(73f));
    }

    [Fact]
    public void NameplateVisibilityThresholdIs160()
    {
        Assert.Equal(160f, RenderSystem.NameplateRange);
        Assert.True(RenderSystem.IsNameplateVisible(160f));
        Assert.False(RenderSystem.IsNameplateVisible(161f));
    }

    [Fact]
    public void ClosestInteractablePicksNearestWorldDrop()
    {
        EntityManager entities = new();
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(new Vector2(0f, 0f)));

        int near = entities.CreateEntity();
        entities.AddComponent(near, new TransformComponent(new Vector2(10f, 0f)));
        entities.AddComponent(near, new WorldDropComponent("BeastHide", 1));

        int far = entities.CreateEntity();
        entities.AddComponent(far, new TransformComponent(new Vector2(40f, 0f)));
        entities.AddComponent(far, new WorldDropComponent("BeastHide", 1));

        int closest = RenderSystem.FindClosestInteractable(entities, Vector2.Zero);
        Assert.Equal(near, closest);
    }

    [Fact]
    public void InteractionPromptSwitchesBadgeWithDevice()
    {
        Assert.Equal("E  Talk", RenderSystem.FormatInteractionPrompt(InputDeviceType.Keyboard, "Talk"));
        Assert.Equal("A  Talk", RenderSystem.FormatInteractionPrompt(InputDeviceType.GamePad, "Talk"));
    }

    [Theory]
    [InlineData("AshSwamp", RenderSystem.WeatherKind.Ash)]
    [InlineData("CursedWoods", RenderSystem.WeatherKind.Rain)]
    [InlineData("CharredAbbey", RenderSystem.WeatherKind.Embers)]
    [InlineData("SunkenCatacombs", RenderSystem.WeatherKind.Spores)]
    [InlineData("VaelmoorCamp", RenderSystem.WeatherKind.None)]
    [InlineData("", RenderSystem.WeatherKind.None)]
    public void WeatherKindMapsFromZoneId(string zoneId, RenderSystem.WeatherKind expected)
    {
        Assert.Equal(expected, RenderSystem.GetWeatherKind(zoneId));
    }

    [Fact]
    public void WeatherUpdateIsDeterministicAndStaysInsideTheViewBox()
    {
        RenderSystem.WeatherParticle[] first = new RenderSystem.WeatherParticle[RenderSystem.MaxWeatherParticles];
        RenderSystem.WeatherParticle[] second = new RenderSystem.WeatherParticle[RenderSystem.MaxWeatherParticles];
        Vector2 center = new(100f, 200f);
        float halfWidth = 400f;
        float halfHeight = 300f;

        RenderSystem.InitializeWeather(first, RenderSystem.WeatherKind.Rain, center, halfWidth, halfHeight);
        RenderSystem.InitializeWeather(second, RenderSystem.WeatherKind.Rain, center, halfWidth, halfHeight);

        for (int i = 0; i < 120; i++)
        {
            RenderSystem.AdvanceWeather(first, RenderSystem.WeatherKind.Rain, center, halfWidth, halfHeight, 1f / 60f);
            RenderSystem.AdvanceWeather(second, RenderSystem.WeatherKind.Rain, center, halfWidth, halfHeight, 1f / 60f);
        }

        for (int i = 0; i < first.Length; i++)
        {
            Assert.Equal(first[i].Position, second[i].Position);
            Assert.InRange(first[i].Position.X, center.X - halfWidth, center.X + halfWidth);
            Assert.InRange(first[i].Position.Y, center.Y - halfHeight, center.Y + halfHeight);
        }
    }

    [Fact]
    public void WeatherUpdateAndRectCollectionDoNotAllocate()
    {
        RenderSystem.WeatherParticle[] particles = new RenderSystem.WeatherParticle[RenderSystem.MaxWeatherParticles];
        Rectangle[] rects = new Rectangle[RenderSystem.MaxWeatherParticles];
        Vector2 center = new(50f, 75f);
        float halfWidth = 480f;
        float halfHeight = 270f;
        RenderSystem.WeatherKind[] kinds =
        [
            RenderSystem.WeatherKind.Ash,
            RenderSystem.WeatherKind.Rain,
            RenderSystem.WeatherKind.Embers,
            RenderSystem.WeatherKind.Spores,
        ];

        // Warm up JIT and the weather paths before measuring.
        for (int k = 0; k < kinds.Length; k++)
        {
            RenderSystem.InitializeWeather(particles, kinds[k], center, halfWidth, halfHeight);
            RenderSystem.AdvanceWeather(particles, kinds[k], center, halfWidth, halfHeight, 1f / 60f);
            _ = RenderSystem.CollectWeatherRects(particles, kinds[k], center, halfWidth, halfHeight, 1f, rects);
            _ = RenderSystem.GetWeatherColor(kinds[k], 0, 1.25f);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        int drawn = 0;

        for (int i = 0; i < 60; i++)
        {
            for (int k = 0; k < kinds.Length; k++)
            {
                RenderSystem.AdvanceWeather(particles, kinds[k], center, halfWidth, halfHeight, 1f / 60f);
                drawn += RenderSystem.CollectWeatherRects(particles, kinds[k], center, halfWidth, halfHeight, 1f, rects);
                _ = RenderSystem.GetWeatherColor(kinds[k], i, i * 0.05f);
            }
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
        Assert.True(drawn > 0);
    }

    [Fact]
    public void RainStreaksAreThreePixelsTallAndOnePixelWide()
    {
        RenderSystem.WeatherParticle[] particles = new RenderSystem.WeatherParticle[4];
        Rectangle[] rects = new Rectangle[4];
        RenderSystem.InitializeWeather(particles, RenderSystem.WeatherKind.Rain, Vector2.Zero, 200f, 200f);

        int count = RenderSystem.CollectWeatherRects(
            particles,
            RenderSystem.WeatherKind.Rain,
            Vector2.Zero,
            200f,
            200f,
            Camera2D.DefaultZoom,
            rects);

        Assert.Equal(4, count);
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(1, rects[i].Width);
            Assert.Equal(3, rects[i].Height);
        }
    }

    private static int CollectAndSort(EntityManager entities, RenderSystem.RenderEntry[] buffer)
    {
        int count = RenderSystem.CollectRenderEntries(
            entities.GetPool<SpriteComponent>().Entities,
            entities.GetPool<TransformComponent>(),
            entities.GetPool<ColliderComponent>(),
            buffer);

        RenderSystem.SortRenderEntries(buffer.AsSpan(0, count));
        return count;
    }
}
