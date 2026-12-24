namespace Vaelmoor.Services;

/// <summary>
/// Canonical sprite texel-density policy (T13.2). Every shipped sprite is authored at
/// <see cref="TexelsPerWorldUnit"/> source pixels per world unit, so its canvas size and its world
/// footprint stay tied: <c>canvas_px = world_frame_u * 2</c> on each axis. Sprite-sheet strips keep
/// square cells, so the rule applies to one cell, never to the whole strip.
/// </summary>
public static class AssetResolution
{
    /// <summary>Source pixels per world unit for every shipped sprite (T13.2).</summary>
    public const int TexelsPerWorldUnit = 2;

    /// <summary>Canvas of characters, NPCs, enemies, walls, props and ground tiles.</summary>
    public const int CharacterCanvas = 128;

    /// <summary>World footprint of a character-sized sprite: one <c>WorldTileSize</c>.</summary>
    public const int CharacterWorldFrame = CharacterCanvas / TexelsPerWorldUnit;

    /// <summary>Canvas of boss sprites; bosses cover two world tiles.</summary>
    public const int BossCanvas = 256;

    /// <summary>World footprint of a boss sprite.</summary>
    public const int BossWorldFrame = BossCanvas / TexelsPerWorldUnit;

    /// <summary>Canvas of detached weapon and shield overlays.</summary>
    public const int GearCanvas = 64;

    /// <summary>World size of a detached weapon or shield overlay.</summary>
    public const int GearWorldFrame = GearCanvas / TexelsPerWorldUnit;

    /// <summary>Canvas of world drop pickups.</summary>
    public const int LootCanvas = 32;

    /// <summary>World footprint of a world drop pickup.</summary>
    public const int LootWorldFrame = LootCanvas / TexelsPerWorldUnit;

    /// <summary>Canvas of entity-tint-free inventory icons, relic icons and armor overlays (T15.1).</summary>
    public const int IconCanvas = 64;

    /// <summary>World footprint of a 64 px item icon/armor overlay at the canonical 2 px/u tier.</summary>
    public const int IconWorldFrame = IconCanvas / TexelsPerWorldUnit;

    /// <summary>Canvas of projectile sprites (greybox only today; no bolt texture ships yet).</summary>
    public const int ProjectileCanvas = 24;

    /// <summary>World footprint of a projectile sprite.</summary>
    public const int ProjectileWorldFrame = ProjectileCanvas / TexelsPerWorldUnit;

    private const string BossPrefix = "boss_";
    private const string GearPrefix = "wpn_";
    private const string ShieldPrefix = "shd_";
    private const string ArmorPrefix = "armor_";
    private const string IconPrefix = "icon_";
    private const string LootPrefix = "loot";
    private const string ProjectilePrefix = "projectile";

    /// <summary>True for <c>boss_*</c> keys.</summary>
    public static bool IsBoss(string? key) =>
        key is not null && key.StartsWith(BossPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for detached weapon (<c>wpn_*</c>) and shield (<c>shd_*</c>) overlays.</summary>
    public static bool IsGear(string? key) =>
        IsWeapon(key) || IsShield(key);

    /// <summary>True for weapon overlays.</summary>
    public static bool IsWeapon(string? key) =>
        key is not null && key.StartsWith(GearPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for shield overlays.</summary>
    public static bool IsShield(string? key) =>
        key is not null && key.StartsWith(ShieldPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for modular armor overlays and their inventory icons (<c>armor_*</c>, T15.1).</summary>
    public static bool IsArmor(string? key) =>
        key is not null && key.StartsWith(ArmorPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for 64x64 inventory/relic icons (<c>icon_*</c>, T15.1).</summary>
    public static bool IsIcon(string? key) =>
        key is not null && key.StartsWith(IconPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for world drop pickups (<c>loot_drop</c>, <c>loot/drop</c>).</summary>
    public static bool IsLoot(string? key) =>
        key is not null && key.StartsWith(LootPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for projectile sprites (<c>projectile/bolt</c>).</summary>
    public static bool IsProjectile(string? key) =>
        key is not null && key.StartsWith(ProjectilePrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Canonical canvas side in pixels for the category of <paramref name="key"/>.</summary>
    public static int GetCanvasSize(string? key)
    {
        if (IsBoss(key))
        {
            return BossCanvas;
        }

        if (IsGear(key) || IsArmor(key) || IsIcon(key))
        {
            return GearCanvas;
        }

        if (IsLoot(key))
        {
            return LootCanvas;
        }

        if (IsProjectile(key))
        {
            return ProjectileCanvas;
        }

        return CharacterCanvas;
    }

    /// <summary>Canonical world footprint side in world units for the category of <paramref name="key"/>.</summary>
    public static int GetWorldFrameSize(string? key)
    {
        if (IsBoss(key))
        {
            return BossWorldFrame;
        }

        if (IsGear(key) || IsArmor(key) || IsIcon(key))
        {
            return GearWorldFrame;
        }

        if (IsLoot(key))
        {
            return LootWorldFrame;
        }

        if (IsProjectile(key))
        {
            return ProjectileWorldFrame;
        }

        return CharacterWorldFrame;
    }

    /// <summary>Source pixels per world unit of <paramref name="key"/>; always the canonical tier.</summary>
    public static float GetDensity(string? key)
    {
        int frame = GetWorldFrameSize(key);
        return frame > 0 ? GetCanvasSize(key) / (float)frame : 0f;
    }

    /// <summary>True when the canvas of <paramref name="key"/> is exactly <c>world_frame * 2</c>.</summary>
    public static bool HasCanonicalDensity(string? key) =>
        GetCanvasSize(key) == GetWorldFrameSize(key) * TexelsPerWorldUnit;
}
