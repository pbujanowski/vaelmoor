using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vaelmoor.Components;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class DirectionalRenderTests
{
    private static Vector2 DirectionAt(float degrees)
    {
        float radians = degrees * (MathF.PI / 180f);
        return new Vector2(MathF.Cos(radians), MathF.Sin(radians));
    }

    [Fact]
    public void CardinalFacingResolvesFourDirections()
    {
        Assert.Equal(FacingCardinal.Down, DirectionalSpriteRules.ResolveCardinal(new Vector2(0f, 1f), FacingCardinal.Down));
        Assert.Equal(FacingCardinal.Up, DirectionalSpriteRules.ResolveCardinal(new Vector2(0f, -1f), FacingCardinal.Down));
        Assert.Equal(FacingCardinal.Right, DirectionalSpriteRules.ResolveCardinal(new Vector2(1f, 0f), FacingCardinal.Down));
        Assert.Equal(FacingCardinal.Left, DirectionalSpriteRules.ResolveCardinal(new Vector2(-1f, 0f), FacingCardinal.Down));
    }

    [Fact]
    public void DiagonalHysteresisKeepsPreviousCardinalInsideFiveDegreeBand()
    {
        Vector2 insideBand = DirectionAt(48f);
        Assert.Equal(FacingCardinal.Right, DirectionalSpriteRules.ResolveCardinal(insideBand, FacingCardinal.Right));
        Assert.Equal(FacingCardinal.Down, DirectionalSpriteRules.ResolveCardinal(insideBand, FacingCardinal.Down));
        Assert.Equal(FacingCardinal.Down, DirectionalSpriteRules.ResolveCardinal(DirectionAt(52f), FacingCardinal.Right));

        Vector2 otherSide = DirectionAt(42f);
        Assert.Equal(FacingCardinal.Down, DirectionalSpriteRules.ResolveCardinal(otherSide, FacingCardinal.Down));
        Assert.Equal(FacingCardinal.Right, DirectionalSpriteRules.ResolveCardinal(otherSide, FacingCardinal.Right));
        Assert.Equal(FacingCardinal.Right, DirectionalSpriteRules.ResolveCardinal(DirectionAt(38f), FacingCardinal.Down));

        Vector2 upRightBoundary = DirectionAt(-48f);
        Assert.Equal(FacingCardinal.Up, DirectionalSpriteRules.ResolveCardinal(upRightBoundary, FacingCardinal.Up));
        Assert.Equal(FacingCardinal.Right, DirectionalSpriteRules.ResolveCardinal(upRightBoundary, FacingCardinal.Right));
        Assert.Equal(FacingCardinal.Up, DirectionalSpriteRules.ResolveCardinal(DirectionAt(-52f), FacingCardinal.Right));
    }

    [Fact]
    public void SubtleGroundReticleUsesFeetRadiusAndLowAlphaColor()
    {
        Assert.Equal(36f, RenderSystem.GroundReticleRadius);
        Assert.Equal(0.30f, RenderSystem.GroundReticleAlpha, 3);

        // MonoGame primitives draw with premultiplied alpha under BlendState.AlphaBlend.
        Color reticle = RenderSystem.GetGroundReticleColor();
        Assert.Equal(new Color(0xCF, 0xC6, 0xB4) * RenderSystem.GroundReticleAlpha, reticle);
        Assert.InRange((int)reticle.A, 74, 79);
        Assert.Equal(62, reticle.R);
        Assert.Equal(59, reticle.G);
        Assert.Equal(54, reticle.B);
    }

    [Fact]
    public void EquippedGearDrawsBehindBodyOnlyWhenFacingUp()
    {
        Assert.True(RenderSystem.ShouldDrawGearBehindBody(FacingCardinal.Up));
        Assert.False(RenderSystem.ShouldDrawGearBehindBody(FacingCardinal.Down));
        Assert.False(RenderSystem.ShouldDrawGearBehindBody(FacingCardinal.Right));
        Assert.False(RenderSystem.ShouldDrawGearBehindBody(FacingCardinal.Left));
    }

    [Fact]
    public void LeftFacingMirrorsSideProfileAndGearHorizontally()
    {
        Assert.Equal(SpriteEffects.None, RenderSystem.GetCardinalSpriteEffects(FacingCardinal.Right, flipX: false));
        Assert.Equal(SpriteEffects.None, RenderSystem.GetCardinalSpriteEffects(FacingCardinal.Down, flipX: false));
        Assert.Equal(SpriteEffects.FlipHorizontally, RenderSystem.GetCardinalSpriteEffects(FacingCardinal.Left, flipX: false));
        Assert.Equal(SpriteEffects.None, RenderSystem.GetCardinalSpriteEffects(FacingCardinal.Left, flipX: true));

        Assert.Equal(SpriteEffects.FlipHorizontally, RenderSystem.GetGearSpriteEffects(FacingCardinal.Left));
        Assert.Equal(SpriteEffects.None, RenderSystem.GetGearSpriteEffects(FacingCardinal.Right));
        Assert.Equal(SpriteEffects.None, RenderSystem.GetGearSpriteEffects(FacingCardinal.Up));

        Assert.Equal("player_vanguard_side", DirectionalSpriteRules.GetTextureKey("player/vanguard", FacingCardinal.Left));
        Assert.Equal("player_vanguard_up", DirectionalSpriteRules.GetTextureKey("player_vanguard", FacingCardinal.Up));
        Assert.Equal("player_vanguard_down", DirectionalSpriteRules.GetTextureKey("player_vanguard", FacingCardinal.Down));
    }

    [Fact]
    public void EquippedItemsMapToWeaponAndShieldOverlayKeys()
    {
        Assert.Equal("wpn_sword", EquipmentVisualRules.ResolveMainHandTextureKey("RustyBlade"));
        Assert.Equal("wpn_dagger", EquipmentVisualRules.ResolveMainHandTextureKey("StalkerDagger"));
        Assert.Equal("wpn_crossbow", EquipmentVisualRules.ResolveMainHandTextureKey("WitchHunterCrossbow"));
        Assert.Equal("shd_iron", EquipmentVisualRules.ResolveOffHandTextureKey("IronShield"));
        Assert.Equal("wpn_lantern", EquipmentVisualRules.ResolveOffHandTextureKey("Lantern"));
        Assert.Equal(string.Empty, EquipmentVisualRules.ResolveOffHandTextureKey(null));
    }

    [Fact]
    public void LitLanternOverlayTintsBrightAmberWhileOtherGearKeepsBaseTint()
    {
        Color baseTint = Color.White;
        Color lit = RenderSystem.GetGearTint("wpn_lantern", isLanternLit: true, baseTint);
        Color unlit = RenderSystem.GetGearTint("wpn_lantern", isLanternLit: false, baseTint);
        Color swordLit = RenderSystem.GetGearTint("wpn_sword", isLanternLit: true, baseTint);

        Assert.NotEqual(baseTint, lit);
        Assert.True(lit.R > 200 && lit.G > 180 && lit.B < 200, "Lit lantern should read as a warm bright amber tint.");
        Assert.Equal(baseTint, unlit);
        Assert.Equal(baseTint, swordLit);
    }

    [Fact]
    public void DefaultZoomMapsDirectionalSpritesAndGearToWholeScreenPixels()
    {
        Point standardFrame = RenderSystem.GetWorldFrameSize("player_vanguard", 128, 128, new Point(64, 64));
        Point bossFrame = RenderSystem.GetWorldFrameSize("boss_mire_sovereign", 256, 256, new Point(128, 128));
        Vector2 weaponAnchor = RenderSystem.GetMainHandAnchor(FacingCardinal.Right);
        Vector2 shieldAnchor = RenderSystem.GetOffHandAnchor(FacingCardinal.Left);

        Assert.Equal(128f, standardFrame.X * Camera2D.DefaultZoom, 3);
        Assert.Equal(256f, bossFrame.X * Camera2D.DefaultZoom, 3);
        Assert.Equal(RenderSystem.WeaponWorldSize * Camera2D.DefaultZoom, MathF.Round(RenderSystem.WeaponWorldSize * Camera2D.DefaultZoom), 3);
        Assert.Equal(RenderSystem.ShieldWorldSize * Camera2D.DefaultZoom, MathF.Round(RenderSystem.ShieldWorldSize * Camera2D.DefaultZoom), 3);
        Assert.Equal(weaponAnchor.X * Camera2D.DefaultZoom, MathF.Round(weaponAnchor.X * Camera2D.DefaultZoom), 3);
        Assert.Equal(weaponAnchor.Y * Camera2D.DefaultZoom, MathF.Round(weaponAnchor.Y * Camera2D.DefaultZoom), 3);
        Assert.Equal(shieldAnchor.X * Camera2D.DefaultZoom, MathF.Round(shieldAnchor.X * Camera2D.DefaultZoom), 3);
        Assert.Equal(shieldAnchor.Y * Camera2D.DefaultZoom, MathF.Round(shieldAnchor.Y * Camera2D.DefaultZoom), 3);
    }

    [Fact]
    public void DirectionalRulesDoNotAllocateInSteadyState()
    {
        Vector2 diagonal = DirectionAt(48f);
        Color baseTint = Color.White;

        // Warm up static caches and JIT compilation before measuring.
        for (int i = 0; i < 20; i++)
        {
            _ = DirectionalSpriteRules.ResolveCardinal(diagonal, FacingCardinal.Right);
            _ = DirectionalSpriteRules.GetTextureKey("player/vanguard", FacingCardinal.Left);
            _ = EquipmentVisualRules.ResolveMainHandTextureKey("RustyBlade");
            _ = EquipmentVisualRules.ResolveOffHandTextureKey("Lantern");
            _ = RenderSystem.GetGearTint("wpn_lantern", isLanternLit: true, baseTint);
            _ = RenderSystem.GetMainHandAnchor(FacingCardinal.Left);
            _ = RenderSystem.GetOffHandAnchor(FacingCardinal.Up);
            _ = RenderSystem.GetCardinalSpriteEffects(FacingCardinal.Left, flipX: false);
            _ = RenderSystem.GetGearSpriteEffects(FacingCardinal.Left);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        FacingCardinal lastCardinal = FacingCardinal.Down;
        string lastSpriteKey = string.Empty;
        string lastWeaponKey = string.Empty;
        Color lastTint = default;
        Vector2 lastMain = default;
        Vector2 lastOff = default;
        SpriteEffects lastBody = SpriteEffects.None;
        SpriteEffects lastGear = SpriteEffects.None;
        bool lastBehind = false;

        for (int i = 0; i < 200; i++)
        {
            lastCardinal = DirectionalSpriteRules.ResolveCardinal(diagonal, FacingCardinal.Right);
            lastSpriteKey = DirectionalSpriteRules.GetTextureKey("player/vanguard", lastCardinal);
            lastWeaponKey = EquipmentVisualRules.ResolveMainHandTextureKey("RustyBlade");
            string shieldKey = EquipmentVisualRules.ResolveOffHandTextureKey("Lantern");
            lastTint = RenderSystem.GetGearTint(shieldKey, isLanternLit: true, baseTint);
            lastMain = RenderSystem.GetMainHandAnchor(lastCardinal);
            lastOff = RenderSystem.GetOffHandAnchor(lastCardinal);
            lastBody = RenderSystem.GetCardinalSpriteEffects(lastCardinal, flipX: false);
            lastGear = RenderSystem.GetGearSpriteEffects(lastCardinal);
            lastBehind = RenderSystem.ShouldDrawGearBehindBody(lastCardinal);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(FacingCardinal.Right, lastCardinal);
        Assert.Equal("player_vanguard_side", lastSpriteKey);
        Assert.Equal("wpn_sword", lastWeaponKey);
        Assert.NotEqual(default, lastTint);
        Assert.NotEqual(default, lastMain);
        Assert.NotEqual(default, lastOff);
        Assert.Equal(SpriteEffects.None, lastBody);
        Assert.Equal(SpriteEffects.None, lastGear);
        Assert.False(lastBehind);
    }
}
