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
        Assert.Equal("wpn_vanguard_sword", EquipmentVisualRules.ResolveMainHandTextureKey("VanguardSword"));
        Assert.Equal("wpn_halberd", EquipmentVisualRules.ResolveMainHandTextureKey("WatchmanHalberd"));
        Assert.Equal("wpn_dagger", EquipmentVisualRules.ResolveMainHandTextureKey("StalkerDagger"));
        Assert.Equal("wpn_shadowfang_kris", EquipmentVisualRules.ResolveMainHandTextureKey("ShadowfangKris"));
        Assert.Equal("wpn_bow", EquipmentVisualRules.ResolveMainHandTextureKey("HunterLongbow"));
        Assert.Equal("wpn_crossbow", EquipmentVisualRules.ResolveMainHandTextureKey("WitchHunterCrossbow"));
        Assert.Equal("wpn_blessed_repeater", EquipmentVisualRules.ResolveMainHandTextureKey("BlessedRepeater"));
        Assert.Equal("shd_iron", EquipmentVisualRules.ResolveOffHandTextureKey("IronShield"));
        Assert.Equal("wpn_lantern", EquipmentVisualRules.ResolveOffHandTextureKey("Lantern"));
        Assert.Equal(string.Empty, EquipmentVisualRules.ResolveOffHandTextureKey(null));
    }

    [Fact]
    public void EquippedArmorMapsToModularOverlayKeys()
    {
        Assert.Equal("armor_ragged_cloak", EquipmentVisualRules.ResolveArmorTextureKey("RaggedCloak"));
        Assert.Equal("armor_vanguard_cuirass", EquipmentVisualRules.ResolveArmorTextureKey("VanguardCuirass"));
        Assert.Equal("armor_warden_chainmail", EquipmentVisualRules.ResolveArmorTextureKey("WardenChainmail"));
        Assert.Equal("armor_bogwalker_boots", EquipmentVisualRules.ResolveArmorTextureKey("BogwalkerBoots"));
        Assert.Equal(string.Empty, EquipmentVisualRules.ResolveArmorTextureKey(null));
        Assert.Equal(string.Empty, EquipmentVisualRules.ResolveArmorTextureKey(string.Empty));
        Assert.Equal(string.Empty, EquipmentVisualRules.ResolveArmorTextureKey("HealingDraught"));
        Assert.Equal("armor_ragged_cloak", EquipmentVisualRules.ResolveIconTextureKey("RaggedCloak"));
        Assert.Equal("icon_lantern_oil", EquipmentVisualRules.ResolveIconTextureKey("LanternOil"));
        Assert.Equal("icon_executioners_iron_brand", EquipmentVisualRules.ResolveIconTextureKey("ExecutionersIronBrand"));
        Assert.Equal(string.Empty, EquipmentVisualRules.ResolveIconTextureKey("UnknownItem"));
    }

    [Fact]
    public void ArmorOverlaySitsOnTorsoWhileBootsSitLowerOnTheLegs()
    {
        Assert.Equal(Vector2.Zero, RenderSystem.GetArmorOverlayOffset("armor_ragged_cloak", FacingCardinal.Down));
        Assert.Equal(Vector2.Zero, RenderSystem.GetArmorOverlayOffset("armor_vanguard_cuirass", FacingCardinal.Up));
        Assert.Equal(32f, RenderSystem.ArmorWorldSize);
        Vector2 bootsDown = RenderSystem.GetArmorOverlayOffset("armor_bogwalker_boots", FacingCardinal.Down);
        Vector2 bootsUp = RenderSystem.GetArmorOverlayOffset("armor_bogwalker_boots", FacingCardinal.Up);
        Assert.True(bootsDown.Y > 0f);
        Assert.True(bootsUp.Y > 0f);
        Assert.NotEqual(bootsDown, bootsUp);
    }

    [Fact]
    public void LitLanternEmitsWarmAmberCoreAndPulsingGlowAtTheSocket()
    {
        Color core = RenderSystem.GetLanternCoreColor();
        Assert.Equal(new Color(255, 210, 122), core);
        Assert.Equal(core, RenderSystem.GetLanternGlowColor(isLanternLit: true));
        Assert.Equal(Color.Transparent, RenderSystem.GetLanternGlowColor(isLanternLit: false));

        float minPulse = float.MaxValue;
        float maxPulse = float.MinValue;
        for (int i = 0; i < 100; i++)
        {
            float pulse = RenderSystem.GetLanternGlowPulse(i * 0.05f);
            minPulse = MathF.Min(minPulse, pulse);
            maxPulse = MathF.Max(maxPulse, pulse);
        }

        Assert.InRange(minPulse, 0f, 0.05f);
        Assert.InRange(maxPulse, 0.95f, 1f);
        Assert.True(RenderSystem.LanternGlowWorldSize > RenderSystem.LanternCoreWorldSize);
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
            _ = EquipmentVisualRules.ResolveArmorTextureKey("RaggedCloak");
            _ = EquipmentVisualRules.ResolveIconTextureKey("HealingDraught");
            _ = RenderSystem.GetGearTint("wpn_lantern", isLanternLit: true, baseTint);
            _ = RenderSystem.GetGearTint("wpn_lantern", isLanternLit: false, baseTint);
            _ = RenderSystem.GetLanternGlowColor(isLanternLit: true);
            _ = RenderSystem.GetLanternGlowColor(isLanternLit: false);
            _ = RenderSystem.GetLanternGlowPulse(0.5f);
            _ = RenderSystem.GetArmorOverlayOffset("armor_bogwalker_boots", FacingCardinal.Up);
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
        string lastArmorKey = string.Empty;
        string lastIconKey = string.Empty;
        Color lastLitGlow = default;
        Color lastUnlitGlow = default;
        Vector2 lastArmorOffset = default;
        float lastPulse = 0f;

        for (int i = 0; i < 200; i++)
        {
            lastCardinal = DirectionalSpriteRules.ResolveCardinal(diagonal, FacingCardinal.Right);
            lastSpriteKey = DirectionalSpriteRules.GetTextureKey("player/vanguard", lastCardinal);
            lastWeaponKey = EquipmentVisualRules.ResolveMainHandTextureKey("RustyBlade");
            string shieldKey = EquipmentVisualRules.ResolveOffHandTextureKey("Lantern");
            lastArmorKey = EquipmentVisualRules.ResolveArmorTextureKey("WardenChainmail");
            lastIconKey = EquipmentVisualRules.ResolveIconTextureKey("HealingDraught");
            lastTint = RenderSystem.GetGearTint(shieldKey, isLanternLit: true, baseTint);
            lastLitGlow = RenderSystem.GetLanternGlowColor(isLanternLit: true);
            lastUnlitGlow = RenderSystem.GetLanternGlowColor(isLanternLit: false);
            lastPulse = RenderSystem.GetLanternGlowPulse(i * 0.01f);
            lastArmorOffset = RenderSystem.GetArmorOverlayOffset("armor_bogwalker_boots", FacingCardinal.Up);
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
        Assert.Equal("armor_warden_chainmail", lastArmorKey);
        Assert.Equal("icon_healing_draught", lastIconKey);
        Assert.NotEqual(default, lastTint);
        Assert.NotEqual(default, lastLitGlow);
        Assert.Equal(Color.Transparent, lastUnlitGlow);
        Assert.InRange(lastPulse, 0f, 1f);
        Assert.NotEqual(default, lastArmorOffset);
        Assert.NotEqual(default, lastMain);
        Assert.NotEqual(default, lastOff);
        Assert.Equal(SpriteEffects.None, lastBody);
        Assert.Equal(SpriteEffects.None, lastGear);
        Assert.False(lastBehind);
    }
}
