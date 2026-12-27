using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.Tests.Services;

using Xunit;

namespace Vaelmoor.Tests;

/// <summary>
/// Raw asset gate for T7.1 (HD 128x128/256x256/64x64 standard). Scans the real asset manifest and shipped
/// <c>Content/Raw</c> folder without a graphics device: enforces per-category dimensions (128x128 standard,
/// 256x256 bosses, 64x64 weapons/shields), strict binary alpha, Vaelmoor palette adherence, humanoid/boss
/// art-bible proportions, muted low-contrast floor tiles with seamless edge continuity, and valid WAV/Ogg headers.
/// </summary>
public sealed class AssetIntegrityTests
{
    internal const double MaxPaletteDistance = 40.0;

    private static readonly string _manifestDirectory = Path.Combine(
        AppContext.BaseDirectory,
        DataLoader.DataDirectoryName,
        AssetManifest.AssetsFolderName);

    private static readonly string _rawContentDirectory = AssetManager.GetDefaultRawContentDirectory();

    private static readonly Lazy<AssetManifest> _shippedManifest = new(() =>
        AssetManifest.LoadFromDirectory(_manifestDirectory));

    /// <summary>Textures that intentionally fill the whole 128x128 canvas and therefore keep opaque corners.</summary>
    private static readonly HashSet<string> _fullBleedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "world_wall",
        "wall_camp",
        "wall_woods",
        "wall_swamp",
        "zone_camp_ground",
        "zone_woods_ground",
        "zone_swamp_ground",
    };

    /// <summary>Every sprite required by T7.1, including existing entities, tiles, boss, and detached gear.</summary>
    private static readonly string[] _requiredSpriteKeys =
    {
        "player_vanguard",
        "player_stalker",
        "player_witchhunter",
        "enemy_direwolf",
        "enemy_deserterbandit",
        "enemy_banditarcher",
        "enemy_mireghoul",
        "enemy_cursedstag",
        "enemy_cultistacolyte",
        "enemy_swamplurker",
        "enemy_shadowstalker",
        "enemy_boneshieldbearer",
        "boss_ashen_inquisitor",
        "boss_crypt_warden",
        "boss_mire_sovereign",
        "boss_void_shepherd",
        "npc_warden",
        "npc_quartermaster",
        "npc_mosswitch",
        "npc_marker",
        "wpn_sword",
        "wpn_dagger",
        "wpn_bow",
        "wpn_crossbow",
        "wpn_halberd",
        "wpn_staff",
        "shd_iron",
        "world_campfire",
        "world_portal",
        "loot_drop",
        "prop_bear_trap",
        "prop_oil_barrel",
        "prop_one_way_gate",
        "prop_lore_tablet",
        "prop_corpse_clue",
        "prop_lore_altar",
        "world_wall",
        "wall_camp",
        "wall_woods",
        "wall_swamp",
        "zone_camp_ground",
        "zone_woods_ground",
        "zone_swamp_ground",
    };

    /// <summary>World interactables and hazards reviewed by the Phase 13 contact sheet (T13.3).</summary>
    private static readonly string[] _worldPropKeys =
    {
        "prop_bear_trap",
        "prop_oil_barrel",
        "prop_one_way_gate",
        "prop_lore_tablet",
        "prop_corpse_clue",
        "prop_lore_altar",
        "world_campfire",
        "world_portal",
    };

    /// <summary>Environment ground scatter sprites added in T15.5.</summary>
    private static readonly string[] _decorKeys =
    {
        "decor_camp_cobbles",
        "decor_woods_roots",
        "decor_swamp_bones",
    };

    /// <summary>Solid tactical cover prop sprites added in T15.5.</summary>
    private static readonly string[] _coverPropKeys =
    {
        "prop_supply_crates",
        "prop_gnarled_tree",
        "prop_ruined_pillar",
    };

    /// <summary>Every audio key in the manifest.</summary>
    private static readonly string[] _requiredAudioKeys =
    {
        "sfx_sword_swing",
        "sfx_parry",
        "sfx_hit_light",
        "sfx_hit_heavy",
        "sfx_block_thud",
        "sfx_backstab_critical",
        "sfx_dodge",
        "sfx_enemy_attack_windup",
        "sfx_guard_clank",
        "sfx_guard_break",
        "sfx_backstep",
        "sfx_telegraph_glint",
        "sfx_step_camp",
        "sfx_step_woods",
        "sfx_step_swamp",
        "sfx_entity_die",
        "sfx_item_pickup",
        "sfx_bow_shoot",
        "sfx_lantern_toggle",
        "sfx_portal_enter",
        "sfx_dread_pulse",
        "sfx_dread_rattled",
        "sfx_dread_terrified",
        "sfx_phantom_whisper",
        "sfx_phantom_footstep",
        "sfx_phantom_breath",
        "ambient_camp",
        "ambient_woods",
        "ambient_swamp",
        "bgm_ash_swamp",
    };

    /// <summary>Style-locked Vaelmoor dark-fantasy color palette from <c>docs/art_bible_prompts.md</c>.</summary>
    internal static readonly Color[] _vaelmoorPalette =
    {
        new(0x12, 0x10, 0x16), // Ink / outline
        new(0x53, 0x5D, 0x6B), // Steel
        new(0x7A, 0x86, 0x95), // Steel light
        new(0x39, 0x40, 0x4B), // Steel dark
        new(0x3F, 0x4A, 0x59), // Slate
        new(0x3F, 0x5A, 0x7A), // Warden tunic
        new(0x8A, 0x2F, 0x36), // Crimson
        new(0x5A, 0x1F, 0x26), // Crimson dark
        new(0xF2, 0xA1, 0x3C), // Amber
        new(0xFF, 0xD2, 0x7A), // Amber light
        new(0xFF, 0xEF, 0xBE), // Ember core
        new(0xC8, 0x53, 0x27), // Flame orange
        new(0xB0, 0x8A, 0x3E), // Brass trim
        new(0x8A, 0x6A, 0x3E), // Aged brass
        new(0xC8, 0x8A, 0x2E), // Marker gold
        new(0x8A, 0x5E, 0x2A), // Marker bronze
        new(0x3B, 0x31, 0x28), // Leather
        new(0x5C, 0x4A, 0x38), // Leather light
        new(0x4A, 0x3B, 0x2C), // Quartermaster cloak
        new(0x5E, 0x4A, 0x35), // Quartermaster coat
        new(0x39, 0x2E, 0x24), // Dark leather
        new(0x28, 0x22, 0x1B), // Boot leather
        new(0x46, 0x55, 0x3F), // Moss
        new(0x6D, 0x7A, 0x55), // Moss light
        new(0x30, 0x3B, 0x2E), // Moss dark
        new(0x2E, 0x33, 0x28), // Moss leg
        new(0x26, 0x2A, 0x22), // Moss boot
        new(0xB7, 0xAA, 0x8C), // Witch pale skin
        new(0xCF, 0xC6, 0xB4), // Bone
        new(0x9C, 0x93, 0x82), // Bone dark
        new(0x63, 0x5A, 0x4E), // Ash
        new(0x83, 0x78, 0x68), // Ash light
        new(0x3E, 0x36, 0x2E), // Ash dark
        new(0x2B, 0x2A, 0x26), // Stalker leg
        new(0x20, 0x1E, 0x1B), // Stalker boot
        new(0x7A, 0x3A, 0x32), // Rust
        new(0x51, 0x26, 0x24), // Rust dark
        new(0x4A, 0x2C, 0x28), // Archer cloak
        new(0x33, 0x2B, 0x25), // Bandit leg
        new(0x24, 0x1F, 0x1A), // Bandit boot
        new(0x4A, 0x39, 0x2C), // Bandit hood
        new(0x8C, 0x94, 0x88), // Ghoul
        new(0x5F, 0x68, 0x5F), // Ghoul dark
        new(0x3D, 0x44, 0x3E), // Grave shroud
        new(0x2E, 0x24, 0x3A), // Cultist cloak
        new(0x3E, 0x30, 0x4E), // Cultist robe
        new(0x24, 0x1E, 0x2C), // Cultist leg
        new(0x1A, 0x16, 0x22), // Cultist boot
        new(0x3A, 0x33, 0x39), // Hunter cloak
        new(0x4B, 0x40, 0x42), // Hunter coat
        new(0x2C, 0x27, 0x2A), // Hunter leg
        new(0x1F, 0x1C, 0x21), // Hunter boot
        new(0x2C, 0x2A, 0x33), // Hunter hat
        new(0x4F, 0x8F, 0x7A), // Teal
        new(0x7F, 0xCF, 0xB8), // Teal light
        new(0x2E, 0x5E, 0x51), // Teal dark
        new(0x18, 0x2A, 0x2C), // Portal abyss
        new(0x12, 0x1E, 0x22), // Portal core
        new(0x5A, 0x41, 0x2E), // Wood
        new(0x3B, 0x2A, 0x1E), // Wood dark
        new(0x7A, 0x5C, 0x40), // Wood light
        new(0x4A, 0x4C, 0x52), // Stone
        new(0x68, 0x6B, 0x71), // Stone light
        new(0x32, 0x34, 0x3A), // Stone dark
        new(0x26, 0x2A, 0x30), // Steel boot
        new(0x2E, 0x35, 0x40), // Guard leg
        new(0x25, 0x29, 0x30), // Guard boot
        new(0x1C, 0x1F, 0x22), // Cowl shadow
        new(0x16, 0x18, 0x1E), // Visor slit
        new(0xC2, 0xA1, 0x82), // Skin
        new(0x93, 0x75, 0x5C), // Skin dark
        new(0xC0, 0x3A, 0x2E), // Feral red eye
        new(0x3F, 0x3C, 0x32), // Camp floor
        new(0x4C, 0x48, 0x3C), // Camp speckle
        new(0x4A, 0x47, 0x3E), // Camp pebble dark
        new(0x5A, 0x57, 0x4C), // Camp pebble light
        new(0x2C, 0x37, 0x2D), // Woods floor
        new(0x3B, 0x47, 0x37), // Woods speckle
        new(0x2E, 0x38, 0x33), // Swamp floor
        new(0x3B, 0x48, 0x42), // Swamp speckle
        new(0x2C, 0x33, 0x2D), // Mire puddle rim
        new(0x33, 0x45, 0x40), // Mire puddle
        new(0x3B, 0x55, 0x4C), // Mire puddle highlight
        new(0x5E, 0x5A, 0x50), // Mire stone
        new(0x2F, 0x39, 0x32), // Tile swamp floor
        new(0x3C, 0x47, 0x3F), // Tile swamp speckle
        new(0x3E, 0x46, 0x40), // Woods wall stone
        new(0x55, 0x5F, 0x52), // Woods wall highlight
        new(0x35, 0x3A, 0x36), // Swamp wall mortar
        new(0x43, 0x4A, 0x44), // Swamp wall stone
        new(0x59, 0x63, 0x58), // Swamp wall highlight
        new(0x28, 0x2D, 0x29), // Swamp wall crack
    };

    private static AssetManifest Manifest => _shippedManifest.Value;

    [Fact]
    public void ThePipelineShipsEveryKeyFromTheTaskBrief()
    {
        foreach (string key in _requiredSpriteKeys)
        {
            Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"Sprite key '{key}' is missing from the manifest.");
            Assert.Equal(AssetKind.Texture, entry.Kind);
            Assert.True(File.Exists(ResolvePath(entry)), $"Sprite file for '{key}' is missing.");
        }

        foreach (string key in _requiredAudioKeys)
        {
            Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"Audio key '{key}' is missing from the manifest.");
            Assert.NotEqual(AssetKind.Unknown, entry.Kind);
            Assert.True(File.Exists(ResolvePath(entry)), $"Audio file for '{key}' is missing.");
        }
    }

    [Fact]
    public void EveryManifestEntryResolvesToAShippedFile()
    {
        Assert.NotEmpty(Manifest.Entries);

        foreach (AssetEntry entry in Manifest.Entries)
        {
            string path = ResolvePath(entry);

            Assert.True(File.Exists(path), $"Manifest key '{entry.Key}' points at a missing file: {path}");
            Assert.True(new FileInfo(path).Length > 0, $"Manifest key '{entry.Key}' points at an empty file: {path}");
        }
    }

    [Fact]
    public void EverySpriteMatchesItsHdCategoryDimensionsWithAnAlphaChannel()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture)
            {
                continue;
            }

            PngHeader header = ReadPngHeader(ResolvePath(entry));
            int expectedSize = GetExpectedCanvasSize(entry.Key);
            int expectedWidth = GetExpectedSpriteWidth(entry.Key, expectedSize);

            Assert.Equal(8, header.BitDepth);
            Assert.Equal(6, header.ColorType);
            Assert.Equal(0, header.Interlace);
            Assert.True(header.Width > 0 && header.Height > 0, $"Sprite '{entry.Key}' has an empty canvas.");
            Assert.True(
                header.Width == expectedWidth && header.Height == expectedSize,
                $"Sprite '{entry.Key}' is {header.Width}x{header.Height}; expected {expectedWidth}x{expectedSize}.");
        }
    }

    [Fact]
    public void EverySpriteCanvasMatchesItsCategoryDensityOfTwoPixelsPerWorldUnit()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture)
            {
                continue;
            }

            int expectedCanvas = AssetResolution.GetCanvasSize(entry.Key);
            int expectedWidth = GetExpectedSpriteWidth(entry.Key, expectedCanvas);
            PngHeader header = ReadPngHeader(ResolvePath(entry));

            Assert.True(
                AssetResolution.HasCanonicalDensity(entry.Key),
                $"Sprite '{entry.Key}' breaks the 2 px/u policy: canvas {expectedCanvas} px, world frame {AssetResolution.GetWorldFrameSize(entry.Key)} u.");
            Assert.Equal(2f, AssetResolution.GetDensity(entry.Key), 3);
            Assert.True(
                header.Width == expectedWidth && header.Height == expectedCanvas,
                $"Sprite '{entry.Key}' is {header.Width}x{header.Height}; its category density requires {expectedWidth}x{expectedCanvas} for a {AssetResolution.GetWorldFrameSize(entry.Key)} u frame.");
        }
    }

    [Fact]
    public void ManifestResolutionBlockMatchesTheCodePolicy()
    {
        string manifestPath = Path.Combine(_manifestDirectory, AssetManifest.ManifestFileName);
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath));

        Assert.True(document.RootElement.TryGetProperty("resolution", out System.Text.Json.JsonElement resolution));
        Assert.Equal(AssetResolution.TexelsPerWorldUnit, resolution.GetProperty("texelsPerWorldUnit").GetInt32());
        Assert.Empty(resolution.GetProperty("exceptions").EnumerateArray());

        System.Text.Json.JsonElement categories = resolution.GetProperty("categories");

        Assert.Equal(AssetResolution.BossCanvas, FindCategoryCanvas(categories, "boss_"));
        Assert.Equal(AssetResolution.GearCanvas, FindCategoryCanvas(categories, "wpn_"));
        Assert.Equal(AssetResolution.GearCanvas, FindCategoryCanvas(categories, "shd_"));
        Assert.Equal(AssetResolution.LootCanvas, FindCategoryCanvas(categories, "loot"));
        Assert.Equal(AssetResolution.ProjectileCanvas, FindCategoryCanvas(categories, "projectile"));
        Assert.Equal(AssetResolution.CharacterCanvas, FindCategoryCanvas(categories, "*"));

        foreach (System.Text.Json.JsonElement category in categories.EnumerateArray())
        {
            string prefix = category.GetProperty("prefix").GetString() ?? string.Empty;
            int canvas = category.GetProperty("canvas").GetInt32();
            int worldFrame = category.GetProperty("worldFrame").GetInt32();

            Assert.Equal(AssetResolution.TexelsPerWorldUnit, canvas / worldFrame);
            Assert.Equal(canvas / AssetResolution.TexelsPerWorldUnit, worldFrame);
            Assert.Equal(
                canvas,
                string.Equals(prefix, "*", StringComparison.Ordinal) ? AssetResolution.CharacterCanvas : AssetResolution.GetCanvasSize(prefix));
        }
    }

    [Fact]
    public void DetachedGearUsesTheSameDensityAsTheCharacterBody()
    {
        Assert.Equal(AssetResolution.GearWorldFrame, RenderSystem.WeaponWorldSize, 3);
        Assert.Equal(AssetResolution.GearWorldFrame, RenderSystem.ShieldWorldSize, 3);
        Assert.Equal(AssetResolution.TexelsPerWorldUnit, RenderSystem.WeaponTexturePixelSize / RenderSystem.WeaponWorldSize, 3);
        Assert.Equal(AssetResolution.TexelsPerWorldUnit, RenderSystem.TexturePixelSize / RenderSystem.WorldTileSize, 3);
        Assert.Equal(RenderSystem.TexturePixelSize, RenderSystem.BossTexturePixelSize / 2);
    }

    private static int FindCategoryCanvas(System.Text.Json.JsonElement categories, string prefix)
    {
        foreach (System.Text.Json.JsonElement category in categories.EnumerateArray())
        {
            if (string.Equals(category.GetProperty("prefix").GetString(), prefix, StringComparison.Ordinal))
            {
                return category.GetProperty("canvas").GetInt32();
            }
        }

        throw new Xunit.Sdk.XunitException($"Manifest resolution block has no category '{prefix}'.");
    }

    [Fact]
    public void DirectionalVariantsAndShadowStalkerUseThe128Standard()
    {
        Assert.True(Manifest.TryGet("enemy_shadowstalker", out AssetEntry shadow), "The shadow stalker sprite is missing.");
        PngHeader shadowHeader = ReadPngHeader(ResolvePath(shadow));
        Assert.Equal(EnemySpriteSheetRules.SheetWidth, shadowHeader.Width);
        Assert.Equal(EnemySpriteSheetRules.FrameSize, shadowHeader.Height);

        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture
                || !(entry.Key.EndsWith("_down", StringComparison.OrdinalIgnoreCase)
                    || entry.Key.EndsWith("_up", StringComparison.OrdinalIgnoreCase)
                    || entry.Key.EndsWith("_side", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            Assert.Equal(128, GetExpectedCanvasSize(entry.Key));
            PngHeader header = ReadPngHeader(ResolvePath(entry));
            int expectedWidth = IsPlayerSprite(entry.Key)
                ? PlayerSpriteSheetRules.SheetWidth
                : IsEnemySprite(entry.Key)
                    ? EnemySpriteSheetRules.SheetWidth
                    : 128;
            Assert.Equal(expectedWidth, header.Width);
            Assert.Equal(128, header.Height);
        }
    }

    [Fact]
    public void CutoutSpritesHaveTransparentCornersHardAlphaAndNoHalo()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture)
            {
                continue;
            }

            Color[] pixels = ReadSpritePixels(entry.Key, ResolvePath(entry), out int width, out int height);

            if (!_fullBleedKeys.Contains(entry.Key))
            {
                Assert.Equal((byte)0, pixels[0].A);
                Assert.Equal((byte)0, pixels[width - 1].A);
                Assert.Equal((byte)0, pixels[(height - 1) * width].A);
                Assert.Equal((byte)0, pixels[(height * width) - 1].A);
            }

            int softPixels = 0;
            int haloPixels = 0;

            for (int i = 0; i < pixels.Length; i++)
            {
                Color pixel = pixels[i];

                if (pixel.A != 0 && pixel.A != 255)
                {
                    softPixels++;
                }

                if (pixel.A == 0)
                {
                    continue;
                }

                if ((pixel.R >= 245 && pixel.G >= 245 && pixel.B >= 245)
                    || (pixel.R >= 245 && pixel.G <= 10 && pixel.B >= 245))
                {
                    haloPixels++;
                }
            }

            Assert.True(softPixels == 0, $"Sprite '{entry.Key}' has {softPixels} semi-transparent fringe pixels (expected strict binary alpha 0 or 255).");
            Assert.True(haloPixels == 0, $"Sprite '{entry.Key}' has {haloPixels} white/magenta background pixels.");
        }
    }

    [Fact]
    public void EnvironmentDecorAndCoverSpritesAre128pxWithHardAlphaAndPaletteColors()
    {
        string[] keys = _decorKeys.Concat(_coverPropKeys).ToArray();

        foreach (string key in keys)
        {
            Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"Environment sprite '{key}' is missing from the manifest.");
            Assert.Equal(AssetKind.Texture, entry.Kind);
            PngHeader header = ReadPngHeader(ResolvePath(entry));
            Assert.Equal(128, header.Width);
            Assert.Equal(128, header.Height);
            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out int width, out int height);
            Assert.Equal(128, width);
            Assert.Equal(128, height);
            Assert.Equal((byte)0, pixels[0].A);
            Assert.Equal((byte)0, pixels[width - 1].A);
            Assert.Equal((byte)0, pixels[(height - 1) * width].A);
            Assert.Equal((byte)0, pixels[(height * width) - 1].A);
            int opaquePixels = 0;

            for (int i = 0; i < pixels.Length; i++)
            {
                Color pixel = pixels[i];
                Assert.True(pixel.A == 0 || pixel.A == 255, $"Environment sprite '{key}' has a semi-transparent pixel at {i}.");

                if (pixel.A == 0)
                {
                    continue;
                }

                opaquePixels++;
                Assert.True(
                    NearestPaletteDistance(pixel) <= MaxPaletteDistance,
                    $"Environment sprite '{key}' has off-palette pixel ({pixel.R},{pixel.G},{pixel.B}) at {i}.");
            }

            Assert.True(opaquePixels > 0, $"Environment sprite '{key}' is fully transparent.");
            Assert.True(opaquePixels < (pixels.Length / 2), $"Environment sprite '{key}' covers too much of its canvas; it must stay a scatter or cutout sprite.");
        }

        foreach (string key in _decorKeys)
        {
            Assert.True(Manifest.TryGet(key, out AssetEntry decorEntry));
            Color[] pixels = PngMapReader.Read(ResolvePath(decorEntry), out _, out _);
            double total = 0.0;
            int opaque = 0;

            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].A == 0)
                {
                    continue;
                }

                total += (0.299 * pixels[i].R) + (0.587 * pixels[i].G) + (0.114 * pixels[i].B);
                opaque++;
            }

            Assert.True(total / opaque <= 110.0, $"Ground scatter '{key}' is too bright to stay low-contrast beneath actors.");
        }
    }

    [Fact]
    public void EverySpriteAdheresToTheVaelmoorColorPalette()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture)
            {
                continue;
            }

            Color[] pixels = ReadSpritePixels(entry.Key, ResolvePath(entry), out _, out _);
            double worstDistance = 0.0;
            Color worstColor = default;

            for (int i = 0; i < pixels.Length; i++)
            {
                Color pixel = pixels[i];

                if (pixel.A == 0)
                {
                    continue;
                }

                double distance = NearestPaletteDistance(pixel);

                if (distance > worstDistance)
                {
                    worstDistance = distance;
                    worstColor = pixel;
                }
            }

            Assert.True(
                worstDistance <= MaxPaletteDistance,
                $"Sprite '{entry.Key}' contains off-palette pixel ({worstColor.R},{worstColor.G},{worstColor.B}) at RGB distance {worstDistance:F1} > {MaxPaletteDistance}.");
        }
    }

    [Fact]
    public void FullBleedTilesAndWallsStayOpaque()
    {
        foreach (string key in _fullBleedKeys)
        {
            Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"Full-bleed key '{key}' is missing.");
            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out int width, out int height);

            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].A != 255)
                {
                    int x = i % width;
                    int y = i / width;
                    Assert.Fail($"Full-bleed texture '{key}' is transparent at ({x}, {y}).");
                }
            }
        }
    }

    [Fact]
    public void CharacterAndBossSpritesMatchBodyHeightFootAnchorAndCentering()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture || (!IsCharacter(entry.Key) && !IsBoss(entry.Key)))
            {
                continue;
            }

            if (IsPlayerSprite(entry.Key))
            {
                ValidateSheetSpriteHeadersAndAnchor(entry.Key, PlayerSpriteSheetRules.FrameCount, PlayerSpriteSheetRules.FrameSize, isBoss: false);
                continue;
            }

            if (IsEnemySprite(entry.Key))
            {
                ValidateSheetSpriteHeadersAndAnchor(entry.Key, EnemySpriteSheetRules.FrameCount, EnemySpriteSheetRules.FrameSize, isBoss: false);
                continue;
            }

            if (IsBoss(entry.Key))
            {
                ValidateSheetSpriteHeadersAndAnchor(entry.Key, BossSpriteSheetRules.FrameCount, BossSpriteSheetRules.FrameSize, isBoss: true);
                continue;
            }

            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out int width, out _);
            int left = width;
            int right = -1;
            int top = int.MaxValue;
            int bottom = -1;
            long sumX = 0;
            long count = 0;

            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].A == 0)
                {
                    continue;
                }

                int x = i % width;
                int y = i / width;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                sumX += x;
                count++;
            }

            Assert.True(count > 0, $"Sprite '{entry.Key}' is fully transparent.");

            int height = bottom - top + 1;
            double centroidX = (double)sumX / count;

            if (IsBoss(entry.Key))
            {
                Assert.True(
                    height is >= 168 and <= 196,
                    $"Boss sprite '{entry.Key}' is {height} px tall; expected 168-196 px on a 256x256 canvas.");
                Assert.True(
                    bottom is >= 210 and <= 222,
                    $"Boss sprite '{entry.Key}' has its feet at y={bottom}; the art bible requires y≈216.");
                Assert.True(
                    centroidX is >= 116 and <= 140,
                    $"Boss sprite '{entry.Key}' has its body centroid at x={centroidX:F1}; the art bible requires x≈128.");
            }
            else
            {
                Assert.True(
                    height is >= 84 and <= 96,
                    $"Character sprite '{entry.Key}' is {height} px tall; the HD art bible requires 84-96 px.");
                Assert.True(
                    bottom is >= 104 and <= 112,
                    $"Character sprite '{entry.Key}' has its feet at y={bottom}; the HD art bible requires y≈108.");
                Assert.True(
                    centroidX is >= 58 and <= 70,
                    $"Character sprite '{entry.Key}' has its body centroid at x={centroidX:F1}; the HD art bible requires x≈64.");
            }
        }
    }

    [Fact]
    public void EveryPlayerSheetCellHasTransparentCornersHardAlphaPaletteAndFootAnchor()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture || !IsPlayerSprite(entry.Key))
            {
                continue;
            }

            PngHeader header = ReadPngHeader(ResolvePath(entry));
            Assert.Equal(PlayerSpriteSheetRules.SheetWidth, header.Width);
            Assert.Equal(PlayerSpriteSheetRules.FrameSize, header.Height);

            Color[] pixels = ReadSpritePixels(entry.Key, ResolvePath(entry), out int width, out int height);
            Assert.Equal(PlayerSpriteSheetRules.FrameSize, height);

            for (int frame = 0; frame < PlayerSpriteSheetRules.FrameCount; frame++)
            {
                ValidatePlayerSpriteCell(entry.Key, frame, pixels, width);

                int cellLeft = frame * PlayerSpriteSheetRules.FrameSize;
                Assert.Equal((byte)0, pixels[cellLeft].A);
                Assert.Equal((byte)0, pixels[cellLeft + PlayerSpriteSheetRules.FrameSize - 1].A);
                Assert.Equal((byte)0, pixels[((height - 1) * width) + cellLeft].A);
                Assert.Equal((byte)0, pixels[((height - 1) * width) + cellLeft + PlayerSpriteSheetRules.FrameSize - 1].A);
            }

            for (int first = 0; first < PlayerSpriteSheetRules.FrameCount; first++)
            {
                for (int second = first + 1; second < PlayerSpriteSheetRules.FrameCount; second++)
                {
                    int differing = 0;

                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0; x < PlayerSpriteSheetRules.FrameSize; x++)
                        {
                            int firstIndex = (y * width) + (first * PlayerSpriteSheetRules.FrameSize) + x;
                            int secondIndex = (y * width) + (second * PlayerSpriteSheetRules.FrameSize) + x;

                            if (pixels[firstIndex] != pixels[secondIndex])
                            {
                                differing++;
                            }
                        }
                    }

                    Assert.True(
                        differing >= 40,
                        $"Player sheet '{entry.Key}' frames {first} and {second} differ by only {differing} pixels.");
                }
            }
        }
    }

    [Fact]
    public void EveryEnemyAndBossSheetCellHasTransparentCornersHardAlphaPaletteAndAnchors()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            bool isEnemy = IsEnemySprite(entry.Key);
            bool isBoss = IsBoss(entry.Key);

            if (entry.Kind != AssetKind.Texture || (!isEnemy && !isBoss))
            {
                continue;
            }

            int frameCount = isEnemy ? EnemySpriteSheetRules.FrameCount : BossSpriteSheetRules.FrameCount;
            int frameSize = isEnemy ? EnemySpriteSheetRules.FrameSize : BossSpriteSheetRules.FrameSize;
            PngHeader header = ReadPngHeader(ResolvePath(entry));
            Assert.Equal(frameSize * frameCount, header.Width);
            Assert.Equal(frameSize, header.Height);

            Color[] pixels = ReadSpritePixels(entry.Key, ResolvePath(entry), out int width, out int height);
            Assert.Equal(frameSize * frameCount, width);
            Assert.Equal(frameSize, height);

            for (int frame = 0; frame < frameCount; frame++)
            {
                int cellLeft = frame * frameSize;
                ValidateSheetSpriteCell(
                    entry.Key,
                    frame,
                    pixels,
                    width,
                    frameSize,
                    isBoss ? 168 : 84,
                    isBoss ? 196 : 96,
                    isBoss ? 210 : 104,
                    isBoss ? 222 : 112,
                    isBoss ? 116 : 58,
                    isBoss ? 140 : 70,
                    validatePixels: true);

                Assert.Equal((byte)0, pixels[cellLeft].A);
                Assert.Equal((byte)0, pixels[cellLeft + frameSize - 1].A);
                Assert.Equal((byte)0, pixels[((height - 1) * width) + cellLeft].A);
                Assert.Equal((byte)0, pixels[((height - 1) * width) + cellLeft + frameSize - 1].A);
            }

            for (int first = 0; first < frameCount; first++)
            {
                for (int second = first + 1; second < frameCount; second++)
                {
                    int differing = 0;

                    for (int y = 0; y < frameSize; y++)
                    {
                        int rowStart = y * width;

                        for (int x = 0; x < frameSize; x++)
                        {
                            if (pixels[rowStart + (first * frameSize) + x] != pixels[rowStart + (second * frameSize) + x])
                            {
                                differing++;
                            }
                        }
                    }

                    Assert.True(
                        differing >= 200,
                        $"Sprite sheet '{entry.Key}' frames {first} and {second} differ by only {differing} pixels.");
                }
            }
        }
    }

    [Fact]
    public void BoneShieldbearerSheetsPassSixFramePaletteAndAnchorValidation()
    {
        string[] keys = { "enemy_boneshieldbearer", "enemy_boneshieldbearer_down", "enemy_boneshieldbearer_up", "enemy_boneshieldbearer_side" };

        foreach (string key in keys)
        {
            Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"Bone Shieldbearer sprite '{key}' is missing from the manifest.");
            Assert.Equal(AssetKind.Texture, entry.Kind);
            PngHeader header = ReadPngHeader(ResolvePath(entry));
            Assert.Equal(768, header.Width);
            Assert.Equal(128, header.Height);
            ValidateSheetSpriteHeadersAndAnchor(key, EnemySpriteSheetRules.FrameCount, EnemySpriteSheetRules.FrameSize, isBoss: false);

            Color[] pixels = ReadSpritePixels(key, ResolvePath(entry), out int width, out int height);
            Assert.Equal(768, width);
            Assert.Equal(128, height);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Color pixel = pixels[(y * width) + x];

                    if (pixel.A == 0)
                    {
                        continue;
                    }

                    Assert.True(pixel.A == 255, $"Bone Shieldbearer sheet '{key}' has semi-transparent alpha {pixel.A} at ({x},{y}).");
                    Assert.True(
                        NearestPaletteDistance(pixel) <= MaxPaletteDistance,
                        $"Bone Shieldbearer sheet '{key}' has off-palette pixel ({pixel.R},{pixel.G},{pixel.B}) at ({x},{y}).");
                }
            }
        }
    }

    [Fact]
    public void CryptWardenSheetPasses1536x256PaletteAndAnchorValidation()
    {
        const string key = "boss_crypt_warden";
        Assert.True(Manifest.TryGet(key, out AssetEntry entry), "Crypt Warden sprite is missing from the manifest.");
        Assert.Equal(AssetKind.Texture, entry.Kind);
        PngHeader header = ReadPngHeader(ResolvePath(entry));
        Assert.Equal(1536, header.Width);
        Assert.Equal(256, header.Height);
        ValidateSheetSpriteHeadersAndAnchor(key, BossSpriteSheetRules.FrameCount, BossSpriteSheetRules.FrameSize, isBoss: true);

        Color[] pixels = ReadSpritePixels(key, ResolvePath(entry), out int width, out int height);
        Assert.Equal(1536, width);
        Assert.Equal(256, height);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Color pixel = pixels[(y * width) + x];

                if (pixel.A == 0)
                {
                    continue;
                }

                Assert.True(pixel.A == 255, $"Crypt Warden sheet has semi-transparent alpha {pixel.A} at ({x},{y}).");
                Assert.True(
                    NearestPaletteDistance(pixel) <= MaxPaletteDistance,
                    $"Crypt Warden sheet has off-palette pixel ({pixel.R},{pixel.G},{pixel.B}) at ({x},{y}).");
            }
        }
    }

    [Fact]
    public void AshenInquisitorSheetPasses1536x256PaletteAndAnchorValidation()
    {
        const string key = "boss_ashen_inquisitor";
        Assert.True(Manifest.TryGet(key, out AssetEntry entry), "Ashen Inquisitor sprite is missing from the manifest.");
        Assert.Equal(AssetKind.Texture, entry.Kind);
        PngHeader header = ReadPngHeader(ResolvePath(entry));
        Assert.Equal(1536, header.Width);
        Assert.Equal(256, header.Height);
        ValidateSheetSpriteHeadersAndAnchor(key, BossSpriteSheetRules.FrameCount, BossSpriteSheetRules.FrameSize, isBoss: true);

        Color[] pixels = ReadSpritePixels(key, ResolvePath(entry), out int width, out int height);
        Assert.Equal(1536, width);
        Assert.Equal(256, height);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Color pixel = pixels[(y * width) + x];

                if (pixel.A == 0)
                {
                    continue;
                }

                Assert.True(pixel.A == 255, $"Ashen Inquisitor sheet has semi-transparent alpha {pixel.A} at ({x},{y}).");
                Assert.True(
                    NearestPaletteDistance(pixel) <= MaxPaletteDistance,
                    $"Ashen Inquisitor sheet has off-palette pixel ({pixel.R},{pixel.G},{pixel.B}) at ({x},{y}).");
            }
        }
    }

    [Fact]
    public void VoidShepherdSheetPasses1536x256PaletteAndAnchorValidation()
    {
        const string key = "boss_void_shepherd";
        Assert.True(Manifest.TryGet(key, out AssetEntry entry), "Void Shepherd sprite is missing from the manifest.");
        Assert.Equal(AssetKind.Texture, entry.Kind);
        PngHeader header = ReadPngHeader(ResolvePath(entry));
        Assert.Equal(1536, header.Width);
        Assert.Equal(256, header.Height);
        ValidateSheetSpriteHeadersAndAnchor(key, BossSpriteSheetRules.FrameCount, BossSpriteSheetRules.FrameSize, isBoss: true);

        Color[] pixels = ReadSpritePixels(key, ResolvePath(entry), out int width, out int height);
        Assert.Equal(1536, width);
        Assert.Equal(256, height);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Color pixel = pixels[(y * width) + x];

                if (pixel.A == 0)
                {
                    continue;
                }

                Assert.True(pixel.A == 255, $"Void Shepherd sheet has semi-transparent alpha {pixel.A} at ({x},{y}).");
                Assert.True(
                    NearestPaletteDistance(pixel) <= MaxPaletteDistance,
                    $"Void Shepherd sheet has off-palette pixel ({pixel.R},{pixel.G},{pixel.B}) at ({x},{y}).");
            }
        }
    }

    [Fact]
    public void BrazierWickReducesOilDrainByTwentyPercentWithZeroAllocations()
    {
        EntityManager entities = new();
        IdleInputSource source = new();
        InputService input = new(source);
        EventBus events = new();
        StealthSystem stealth = new(entities, input, events: events);

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new VelocityComponent(180f));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            LanternFuel = 100f,
        });
        entities.AddComponent(player, new StealthComponent(isLanternLit: true));
        InventoryComponent inventory = new();
        inventory.Items.Add(new InventorySlot("BrazierWick", 1));
        entities.AddComponent(player, inventory);

        for (int warmup = 0; warmup < 5; warmup++)
        {
            input.Update();
            stealth.Update(FrameTime);
        }

        float fuelBefore = entities.GetPool<StatsComponent>().Get(player).LanternFuel;
        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int frame = 0; frame < 60; frame++)
        {
            input.Update();
            stealth.Update(FrameTime);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        float drained = fuelBefore - entities.GetPool<StatsComponent>().Get(player).LanternFuel;
        float expectedDrain = StealthSystem.LanternFuelDrainPerSecond * StealthSystem.BrazierWickDrainMultiplier;

        Assert.Equal(0L, allocated);
        Assert.Equal(expectedDrain, drained, 3);
        Assert.False(string.IsNullOrEmpty(StealthSystem.BrazierWickItemId));

        // Stacks cleanly with the Lantern of Dawn efficiency multiplier.
        entities.GetPool<StatsComponent>().Get(player).LanternFuelEfficiencyMultiplier = 1.35f;
        entities.GetPool<StatsComponent>().Get(player).LanternFuel = 100f;
        input.Update();
        stealth.Update(10f);
        float expectedStacked = 100f - (StealthSystem.LanternFuelDrainPerSecond * 10f * StealthSystem.BrazierWickDrainMultiplier / 1.35f);
        Assert.Equal(expectedStacked, entities.GetPool<StatsComponent>().Get(player).LanternFuel, 3);
    }

    private const float FrameTime = 1f / 60f;

    [Fact]
    public void SunkenCatacombsAppliesHeightenedDarknessWhenUnlit()
    {
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();
        Assert.True(zones.TryGetValue("SunkenCatacombs", out ZoneDefinition? catacombs));
        Assert.True(catacombs!.IsSubterranean);
        ZoneComponent component = ZoneLoaderService.CreateZoneComponent(catacombs);

        Assert.True(component.IsSubterranean);
        Assert.Equal(240f, RenderSystem.GetLightRadius(in component, isLanternLit: true), 3);
        Assert.Equal(RenderSystem.SubterraneanUnlitLightRadius, RenderSystem.GetLightRadius(in component, isLanternLit: false), 3);
        Assert.Equal(40f, RenderSystem.SubterraneanUnlitLightRadius, 3);

        foreach (string zoneId in new[] { "VaelmoorCamp", "CursedWoods", "AshSwamp" })
        {
            Assert.False(zones[zoneId].IsSubterranean, $"Zone '{zoneId}' must not be subterranean.");
        }
    }

    [Fact]
    public void AppearancePresetsExistValidateAndArePairwiseDistinct()
    {
        string[] classes = { "vanguard", "stalker", "witchhunter" };
        string[] genders = { "male", "female" };
        string[] directions = { string.Empty, "_down", "_up", "_side" };

        foreach (string characterClass in classes)
        {
            foreach (string gender in genders)
            {
                foreach (string direction in directions)
                {
                    Color[][] presets = new Color[PlayerProfileRules.AppearanceVariantCount][];

                    for (int preset = 0; preset < presets.Length; preset++)
                    {
                        string key = $"player_{characterClass}_{gender}_{preset + 1}{direction}";
                        Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"Preset asset '{key}' is missing from the manifest.");
                        string path = ResolvePath(entry);
                        Assert.True(File.Exists(path), $"Preset asset '{key}' is missing at '{path}'.");

                        Color[] pixels = ReadSpritePixels(key, path, out int width, out int height);
                        Assert.Equal(PlayerSpriteSheetRules.SheetWidth, width);
                        Assert.Equal(PlayerSpriteSheetRules.FrameSize, height);

                        for (int frame = 0; frame < PlayerSpriteSheetRules.FrameCount; frame++)
                        {
                            ValidatePlayerSpriteCell(key, frame, pixels, width, validatePixels: false);
                        }

                        presets[preset] = pixels;
                    }

                    for (int first = 0; first < presets.Length; first++)
                    {
                        for (int second = first + 1; second < presets.Length; second++)
                        {
                            int differingPixels = 0;

                            for (int i = 0; i < presets[first].Length; i++)
                            {
                                if (presets[first][i] != presets[second][i])
                                {
                                    differingPixels++;
                                }
                            }

                            Assert.True(
                                differingPixels >= 200,
                                $"Presets {first + 1} and {second + 1} for {characterClass}/{gender}{direction} differ by only {differingPixels} pixels.");
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void RitualCatalystAndDreadTotemSpritesExistWithDimensionsPaletteAndHardAlpha()
    {
        (string Key, int Width, int Height)[] assets =
        {
            ("wpn_cinder_censer", 64, 64),
            ("wpn_void_idol", 64, 64),
            ("wpn_blood_chalice", 64, 64),
            ("prop_dread_totem", 128, 128),
        };

        foreach ((string key, int width, int height) in assets)
        {
            Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"T17.3 asset '{key}' is missing from the manifest.");
            Assert.Equal(AssetKind.Texture, entry.Kind);
            string path = ResolvePath(entry);
            Assert.True(File.Exists(path), $"T17.3 asset '{key}' is missing at '{path}'.");

            PngHeader header = ReadPngHeader(path);
            Assert.Equal(width, header.Width);
            Assert.Equal(height, header.Height);
            Assert.Equal(8, header.BitDepth);
            Assert.Equal(6, header.ColorType);

            Color[] pixels = PngMapReader.Read(path, out int pixelWidth, out int pixelHeight);
            Assert.Equal(width, pixelWidth);
            Assert.Equal(height, pixelHeight);
            Assert.Equal((byte)0, pixels[0].A);
            Assert.Equal((byte)0, pixels[width - 1].A);
            Assert.Equal((byte)0, pixels[(height - 1) * width].A);
            Assert.Equal((byte)0, pixels[(height * width) - 1].A);

            int opaque = 0;

            for (int i = 0; i < pixels.Length; i++)
            {
                Color pixel = pixels[i];
                Assert.True(pixel.A == 0 || pixel.A == 255, $"T17.3 asset '{key}' has semi-transparent alpha {pixel.A} at {i}.");

                if (pixel.A == 0)
                {
                    continue;
                }

                opaque++;
                Assert.True(
                    NearestPaletteDistance(pixel) <= MaxPaletteDistance,
                    $"T17.3 asset '{key}' has off-palette pixel ({pixel.R},{pixel.G},{pixel.B}) at {i}.");
            }

            Assert.True(opaque > 0, $"T17.3 asset '{key}' is fully transparent.");
        }
    }

    [Fact]
    public void RitualCatalystsRenderInTheOffHandTextureSlot()
    {
        Assert.Equal("wpn_cinder_censer", EquipmentVisualRules.ResolveOffHandTextureKey("CinderCenser"));
        Assert.Equal("wpn_void_idol", EquipmentVisualRules.ResolveOffHandTextureKey("VoidIdol"));
        Assert.Equal("wpn_blood_chalice", EquipmentVisualRules.ResolveOffHandTextureKey("BloodChalice"));
    }

    [Fact]
    public void WeaponAndShieldOverlaysCenterOnGripPivot()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture || (!IsWeapon(entry.Key) && !IsShield(entry.Key)))
            {
                continue;
            }

            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out int width, out int height);
            Assert.Equal(64, width);
            Assert.Equal(64, height);

            int minX = width;
            int maxX = -1;
            int minY = height;
            int maxY = -1;

            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].A == 0)
                {
                    continue;
                }

                int x = i % width;
                int y = i / width;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            Assert.True(minX <= 32 && maxX >= 32, $"Gear overlay '{entry.Key}' does not span pivot x=32.");
            Assert.True(minY <= 32 && maxY >= 32, $"Gear overlay '{entry.Key}' does not span pivot y=32.");
        }
    }

    [Fact]
    public void EveryItemAndRelicDefinesAUniqueNonDuplicate64x64Sprite()
    {
        List<string> warnings = new();
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(warnings.Add);
        IReadOnlyDictionary<string, RelicDefinition> relics = RelicLoader.LoadRelics(warnings.Add);
        Assert.Empty(warnings);
        Assert.NotEmpty(items);
        Assert.NotEmpty(relics);

        HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> fingerprints = new(StringComparer.Ordinal);
        int total = 0;

        foreach (ItemDefinition item in items.Values)
        {
            VerifySprite(item.Id, item.IconKey, item.SpriteKey);
        }

        foreach (RelicDefinition relic in relics.Values)
        {
            VerifySprite(relic.Id, relic.IconKey, relic.SpriteKey);
        }

        Assert.Equal(items.Count + relics.Count, total);
        Assert.Equal(total, keys.Count);
        Assert.Equal(total, fingerprints.Count);

        void VerifySprite(string id, string iconKey, string spriteKey)
        {
            Assert.False(string.IsNullOrWhiteSpace(iconKey), $"Item/relic '{id}' has no IconKey.");
            Assert.False(string.IsNullOrWhiteSpace(spriteKey), $"Item/relic '{id}' has no SpriteKey.");
            Assert.Equal(iconKey, spriteKey, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(iconKey, EquipmentVisualRules.ResolveIconTextureKey(id), StringComparer.OrdinalIgnoreCase);
            Assert.True(keys.Add(iconKey), $"Item/relic '{id}' reuses sprite key '{iconKey}'.");
            Assert.True(
                AssetResolution.IsIcon(iconKey) || AssetResolution.IsArmor(iconKey) || AssetResolution.IsGear(iconKey),
                $"Item/relic '{id}' sprite '{iconKey}' must use an icon/gear/armor key.");
            Assert.Equal(64, AssetResolution.GetCanvasSize(iconKey));
            Assert.True(Manifest.TryGet(iconKey, out AssetEntry entry), $"Item/relic '{id}' sprite '{iconKey}' is missing from the manifest.");
            Assert.Equal(AssetKind.Texture, entry.Kind);

            string path = ResolvePath(entry);
            PngHeader header = ReadPngHeader(path);
            Assert.Equal(64, header.Width);
            Assert.Equal(64, header.Height);

            Color[] pixels = PngMapReader.Read(path, out int width, out int height);
            Assert.Equal(64, width);
            Assert.Equal(64, height);

            StringBuilder fingerprintBuilder = new(pixels.Length * 8);
            for (int i = 0; i < pixels.Length; i++)
            {
                fingerprintBuilder.Append(pixels[i].PackedValue.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
            }

            string fingerprint = fingerprintBuilder.ToString();
            Assert.False(
                fingerprints.TryGetValue(fingerprint, out string? duplicateOf),
                $"Item/relic '{id}' sprite '{iconKey}' duplicates '{duplicateOf}' pixel-for-pixel.");
            fingerprints.Add(fingerprint, iconKey);
            total++;
        }
    }

    [Fact]
    public void ModularArmorOverlaysExistForEveryArmorItem()
    {
        List<string> warnings = new();
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(warnings.Add);
        Assert.Empty(warnings);

        (string ItemId, string TextureKey)[] expectedArmor =
        {
            ("RaggedCloak", "armor_ragged_cloak"),
            ("VanguardCuirass", "armor_vanguard_cuirass"),
            ("WardenChainmail", "armor_warden_chainmail"),
            ("BogwalkerBoots", "armor_bogwalker_boots"),
        };

        foreach ((string itemId, string textureKey) in expectedArmor)
        {
            Assert.True(items.ContainsKey(itemId), $"Armor item '{itemId}' is missing from items.json.");
            ItemDefinition item = items[itemId];
            Assert.Equal(textureKey, item.IconKey);
            Assert.Equal(textureKey, item.SpriteKey);
            Assert.Equal(textureKey, EquipmentVisualRules.ResolveArmorTextureKey(itemId));
            Assert.True(AssetResolution.IsArmor(textureKey));
            Assert.Equal(64, AssetResolution.GetCanvasSize(textureKey));
            Assert.Equal(32, AssetResolution.GetWorldFrameSize(textureKey));
            Assert.True(Manifest.TryGet(textureKey, out AssetEntry entry), $"Armor overlay '{textureKey}' is missing from the manifest.");
            Assert.Equal(AssetKind.Texture, entry.Kind);

            PngHeader header = ReadPngHeader(ResolvePath(entry));
            Assert.Equal(64, header.Width);
            Assert.Equal(64, header.Height);
        }

        Assert.Equal(string.Empty, EquipmentVisualRules.ResolveArmorTextureKey(null));
        Assert.Equal(string.Empty, EquipmentVisualRules.ResolveArmorTextureKey("HealingDraught"));
    }

    [Fact]
    public void GroundTilesKeepLowContrastSoActorsReadClearly()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture || !IsFloorTile(entry.Key))
            {
                continue;
            }

            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out _, out _);
            double min = double.MaxValue;
            double max = double.MinValue;
            double total = 0.0;

            for (int i = 0; i < pixels.Length; i++)
            {
                double luminance = (0.299 * pixels[i].R) + (0.587 * pixels[i].G) + (0.114 * pixels[i].B);
                min = Math.Min(min, luminance);
                max = Math.Max(max, luminance);
                total += luminance;
            }

            double mean = total / pixels.Length;

            Assert.True(
                max - min <= 70.0,
                $"Ground tile '{entry.Key}' spans {max - min:F1} luminance; the art bible wants a low-contrast floor.");
            Assert.True(
                mean <= 90.0,
                $"Ground tile '{entry.Key}' has mean luminance {mean:F1}; expected muted dark floor tones <= 90.");
        }
    }

    [Fact]
    public void FloorTilesAreSeamlessOnAllEdges()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture || !IsFloorTile(entry.Key))
            {
                continue;
            }

            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out int width, out int height);

            double interiorHDiff = 0.0;
            double seamHDiff = 0.0;

            for (int y = 0; y < height; y++)
            {
                seamHDiff += LuminanceDiff(pixels[(y * width) + (width - 1)], pixels[y * width]);

                for (int x = 0; x < width - 1; x++)
                {
                    interiorHDiff += LuminanceDiff(pixels[(y * width) + x], pixels[(y * width) + x + 1]);
                }
            }

            double interiorVDiff = 0.0;
            double seamVDiff = 0.0;

            for (int x = 0; x < width; x++)
            {
                seamVDiff += LuminanceDiff(pixels[((height - 1) * width) + x], pixels[x]);

                for (int y = 0; y < height - 1; y++)
                {
                    interiorVDiff += LuminanceDiff(pixels[(y * width) + x], pixels[((y + 1) * width) + x]);
                }
            }

            double avgIntH = interiorHDiff / (height * (width - 1));
            double avgSeamH = seamHDiff / height;
            double avgIntV = interiorVDiff / (width * (height - 1));
            double avgSeamV = seamVDiff / width;

            Assert.True(
                avgSeamH <= Math.Max(avgIntH * 2.0, 8.0),
                $"Floor tile '{entry.Key}' has a horizontal wrap seam ({avgSeamH:F2} vs interior {avgIntH:F2}).");
            Assert.True(
                avgSeamV <= Math.Max(avgIntV * 2.0, 8.0),
                $"Floor tile '{entry.Key}' has a vertical wrap seam ({avgSeamV:F2} vs interior {avgIntV:F2}).");
        }
    }

    [Fact]
    public void EverySoundEffectIsAShortMonoPcmWavThatStartsImmediately()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.SoundEffect)
            {
                continue;
            }

            WavInfo wav = ReadWav(ResolvePath(entry));

            Assert.Equal(1, wav.AudioFormat);
            Assert.Equal(1, wav.Channels);
            Assert.Equal(44100, wav.SampleRate);
            Assert.Equal(16, wav.BitsPerSample);
            Assert.True(wav.DataLength > 0, $"WAV '{entry.Key}' has no sample data.");

            double duration = wav.DataLength / (double)(wav.SampleRate * wav.Channels * (wav.BitsPerSample / 8));
            Assert.True(duration > 0.05, $"WAV '{entry.Key}' is only {duration:F3} s long.");
            Assert.True(duration < 1.0, $"WAV '{entry.Key}' is {duration:F3} s long; one-shots must stay below 1 s.");

            int windowSamples = Math.Min(wav.SampleCount, wav.SampleRate / 200);
            double energy = 0.0;
            byte[] file = File.ReadAllBytes(ResolvePath(entry));

            for (int i = 0; i < windowSamples; i++)
            {
                short sample = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(wav.DataOffset + (i * 2), 2));
                energy += sample * (double)sample;
            }

            double rms = Math.Sqrt(energy / windowSamples) / 32768.0;
            Assert.True(rms > 1e-4, $"WAV '{entry.Key}' starts with silence (first 5 ms RMS {rms:E2}).");
        }
    }

    [Theory]
    [InlineData("sfx_step_camp", 0.095)]
    [InlineData("sfx_step_woods", 0.105)]
    [InlineData("sfx_step_swamp", 0.110)]
    public void OrganicFootstepsAreShortSoftLowFrequencyAndQuiet(string key, double expectedDuration)
    {
        Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"Footstep key '{key}' is missing.");
        string path = ResolvePath(entry);
        WavInfo wav = ReadWav(path);
        byte[] file = File.ReadAllBytes(path);
        int sampleCount = wav.DataLength / 2;
        int window = Math.Min(sampleCount, wav.SampleRate / 200);

        Assert.Equal(1, wav.Channels);
        Assert.InRange(sampleCount / (double)wav.SampleRate, expectedDuration - 0.001, expectedDuration + 0.001);
        Assert.InRange(sampleCount / (double)wav.SampleRate, 0.085, 0.110);

        double peak = 0.0;
        double energy = 0.0;
        double diffEnergy = 0.0;
        double startEnergy = 0.0;
        int zeroCrossings = 0;
        double previous = 0.0;

        for (int i = 0; i < sampleCount; i++)
        {
            short sample = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(wav.DataOffset + (i * 2), 2));
            double value = sample / 32768.0;
            peak = Math.Max(peak, Math.Abs(value));
            energy += value * value;

            if (i < window)
            {
                startEnergy += value * value;
            }

            if (i > 0)
            {
                double delta = value - previous;
                diffEnergy += delta * delta;

                if ((sample < 0) != (previous < 0.0))
                {
                    zeroCrossings++;
                }
            }

            previous = value;
        }

        double peakDb = 20.0 * Math.Log10(Math.Max(peak, 1e-9));
        double rms = Math.Sqrt(energy / sampleCount);
        double diffRms = Math.Sqrt(diffEnergy / (sampleCount - 1));
        double startRms = Math.Sqrt(startEnergy / window);

        Assert.InRange(peakDb, -16.0, -12.0);
        Assert.True(startRms > 1e-3, $"Footstep '{key}' starts with silence (first 5 ms RMS {startRms:E2}).");
        Assert.True(
            diffRms / rms < 0.2,
            $"Footstep '{key}' has a harsh high-frequency ratio of {diffRms / rms:F3}; expected soft low-passed noise.");
        Assert.True(
            zeroCrossings / (double)(sampleCount - 1) < 0.02,
            $"Footstep '{key}' has too many zero crossings ({zeroCrossings}); expected a low-frequency body.");
    }

    [Fact]
    public void EveryOggFileIsAThirtyToSixtySecondVorbisLoop()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Music)
            {
                continue;
            }

            OggInfo ogg = ReadOgg(ResolvePath(entry));

            Assert.True(ogg.HasVorbisHeader, $"Ogg '{entry.Key}' has no Vorbis identification header.");
            Assert.Equal(1, ogg.Channels);
            Assert.Equal(44100u, ogg.SampleRate);
            Assert.True(ogg.LastGranule > 0, $"Ogg '{entry.Key}' has no final granule position.");

            double duration = ogg.LastGranule / (double)ogg.SampleRate;
            Assert.True(
                duration is >= 30.0 and <= 60.0,
                $"Ogg '{entry.Key}' is {duration:F1} s long; ambient loops must last 30-60 s.");
        }
    }

    [Fact]
    public void WorldPropsHaveReadableCenteredSilhouettesUnderLightAndDark()
    {
        bool[][] masks = new bool[_worldPropKeys.Length][];
        Color[][] content = new Color[_worldPropKeys.Length][];

        for (int index = 0; index < _worldPropKeys.Length; index++)
        {
            string key = _worldPropKeys[index];
            Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"World prop '{key}' is missing from the manifest.");

            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out int width, out int height);
            Assert.Equal(AssetResolution.CharacterCanvas, width);
            Assert.Equal(AssetResolution.CharacterCanvas, height);

            bool[] mask = new bool[pixels.Length];
            int left = width;
            int right = -1;
            int top = height;
            int bottom = -1;
            long sumX = 0;
            int opaque = 0;
            double minLuminance = double.MaxValue;
            double maxLuminance = double.MinValue;

            for (int i = 0; i < pixels.Length; i++)
            {
                Color pixel = pixels[i];

                if (pixel.A == 0)
                {
                    continue;
                }

                Assert.True(pixel.A == 255, $"World prop '{key}' has semi-transparent alpha {pixel.A}.");
                Assert.True(
                    NearestPaletteDistance(pixel) <= MaxPaletteDistance,
                    $"World prop '{key}' contains off-palette pixel ({pixel.R},{pixel.G},{pixel.B}).");

                int x = i % width;
                int y = i / width;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                sumX += x;
                opaque++;
                mask[i] = true;

                double luminance = (0.299 * pixel.R) + (0.587 * pixel.G) + (0.114 * pixel.B);
                minLuminance = Math.Min(minLuminance, luminance);
                maxLuminance = Math.Max(maxLuminance, luminance);
            }

            Assert.True(opaque > 0, $"World prop '{key}' is fully transparent.");
            Assert.Equal((byte)0, pixels[0].A);
            Assert.Equal((byte)0, pixels[width - 1].A);
            Assert.Equal((byte)0, pixels[(height - 1) * width].A);
            Assert.Equal((byte)0, pixels[(height * width) - 1].A);

            double coverage = opaque / (double)pixels.Length;
            Assert.InRange(coverage, 0.08, 0.70);
            Assert.True(
                left >= 8 && top >= 8 && right <= width - 9 && bottom <= height - 9,
                $"World prop '{key}' reaches the footprint edge (bbox {left},{top}-{right},{bottom}); its 1 px outline would clip.");

            double centroidX = (double)sumX / opaque;
            Assert.InRange(centroidX, 54.0, 74.0);

            // Lit and unlit readability: each prop needs a dark mass and a bright focal above ambient light levels.
            Assert.True(minLuminance <= 45.0, $"World prop '{key}' has no dark silhouette mass (min luminance {minLuminance:F1}).");
            Assert.True(maxLuminance >= 110.0, $"World prop '{key}' has no bright focal (max luminance {maxLuminance:F1}); it would vanish under ambient darkness.");

            masks[index] = mask;
            content[index] = pixels;
        }

        for (int first = 0; first < masks.Length; first++)
        {
            for (int second = first + 1; second < masks.Length; second++)
            {
                int union = 0;
                int intersection = 0;
                int differingPixels = 0;

                for (int i = 0; i < masks[first].Length; i++)
                {
                    if (masks[first][i] || masks[second][i])
                    {
                        union++;
                    }

                    if (masks[first][i] && masks[second][i])
                    {
                        intersection++;
                    }

                    if (content[first][i] != content[second][i])
                    {
                        differingPixels++;
                    }
                }

                double difference = 1.0 - (intersection / (double)union);
                Assert.True(
                    difference >= 0.28,
                    $"World props '{_worldPropKeys[first]}' and '{_worldPropKeys[second]}' have near-identical silhouettes (difference {difference:P0}).");
                Assert.True(
                    differingPixels >= 1200,
                    $"World props '{_worldPropKeys[first]}' and '{_worldPropKeys[second]}' differ by only {differingPixels} pixels; they must not be colour swaps.");
            }
        }
    }

    [Fact]
    public void EveryZoneGroundWallAndPropKeyResolvesToValidatedWorldArt()
    {
        IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones();
        Assert.NotEmpty(zones);

        foreach (ZoneDefinition zone in zones.Values)
        {
            Assert.True(Manifest.TryGet(zone.GroundTextureKey, out AssetEntry ground), $"Zone '{zone.Id}' ground key '{zone.GroundTextureKey}' is missing.");
            Assert.True(IsFloorTile(ground.Key), $"Zone '{zone.Id}' ground key '{zone.GroundTextureKey}' is not a floor tile.");
            Assert.True(File.Exists(ResolvePath(ground)), $"Zone '{zone.Id}' ground tile file is missing.");

            Assert.True(Manifest.TryGet(zone.WallTextureKey, out AssetEntry wall), $"Zone '{zone.Id}' wall key '{zone.WallTextureKey}' is missing.");
            Color[] wallPixels = PngMapReader.Read(ResolvePath(wall), out int wallWidth, out int wallHeight);
            Assert.Equal(AssetResolution.CharacterCanvas, wallWidth);
            Assert.Equal(AssetResolution.CharacterCanvas, wallHeight);

            for (int i = 0; i < wallPixels.Length; i++)
            {
                Assert.True(wallPixels[i].A == 255, $"Wall '{wall.Key}' is transparent at pixel {i}; walls are full-bleed.");
                Assert.True(NearestPaletteDistance(wallPixels[i]) <= MaxPaletteDistance, $"Wall '{wall.Key}' contains off-palette pixel {i}.");
            }
        }

        string[] propKeys =
        {
            ZoneLoaderService.BearTrapTextureKey,
            ZoneLoaderService.OilBarrelTextureKey,
            ZoneLoaderService.OneWayGateTextureKey,
            ZoneLoaderService.LoreTabletTextureKey,
            ZoneLoaderService.CorpseClueTextureKey,
            ZoneLoaderService.LoreAltarTextureKey,
            ZoneLoaderService.CampfireTextureKey,
            ZoneLoaderService.PortalTextureKey,
        };

        foreach (string key in propKeys)
        {
            Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"World prop key '{key}' from the zone loader is missing from the manifest.");
            Assert.True(File.Exists(ResolvePath(entry)), $"World prop key '{key}' points at a missing sprite.");
        }
    }

    [Fact]
    public void WorldEnvironmentSpritesRegenerateDeterministicallyAndMatchTheShippedFiles()
    {
        string repositoryRoot = FindRepositoryRoot();
        string generator = Path.Combine(repositoryRoot, "tools", "art_pipeline", "generate_assets.py");
        string firstRun = Directory.CreateTempSubdirectory("vaelmoor-world-a-").FullName;
        string secondRun = Directory.CreateTempSubdirectory("vaelmoor-world-b-").FullName;

        try
        {
            RunPythonScript(generator, "--skip-audio", "--sprites-dir", firstRun);
            RunPythonScript(generator, "--skip-audio", "--sprites-dir", secondRun);

            string[] keys =
            {
                "prop_bear_trap",
                "prop_oil_barrel",
                "prop_one_way_gate",
                "prop_lore_tablet",
                "prop_corpse_clue",
                "prop_lore_altar",
                "world_wall",
                "wall_camp",
                "wall_woods",
                "wall_swamp",
                "zone_camp_ground",
                "zone_woods_ground",
                "zone_swamp_ground",
            };

            foreach (string key in keys)
            {
                Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"World key '{key}' is missing from the manifest.");
                string shipped = ResolvePath(entry);
                string first = Path.Combine(firstRun, Path.GetFileName(shipped));
                string second = Path.Combine(secondRun, Path.GetFileName(shipped));

                Assert.True(File.Exists(first), $"Generator did not write '{key}'.");
                AssertWorldPixelsEqual(key, shipped, first, "the shipped file");
                AssertWorldPixelsEqual(key, first, second, "a second generator run");
            }
        }
        finally
        {
            Directory.Delete(firstRun, recursive: true);
            Directory.Delete(secondRun, recursive: true);
        }
    }

    [Fact]
    public void WorldContactSheetMatchesTheGeneratorAndCoversTilesPropsAndUnlitReadability()
    {
        string repositoryRoot = FindRepositoryRoot();
        string script = Path.Combine(repositoryRoot, "tools", "art_pipeline", "generate_world_contact_sheet.py");
        string shippedPath = Path.Combine(repositoryRoot, "docs", "assets", "review", "phase13_world_assets.png");
        string generatedDirectory = Directory.CreateTempSubdirectory("vaelmoor-world-sheet-").FullName;
        string generatedPath = Path.Combine(generatedDirectory, "phase13_world_assets.png");

        try
        {
            Assert.True(File.Exists(shippedPath), $"World review sheet is missing at '{shippedPath}'.");
            RunPythonScript(script, "--output", generatedPath);

            Color[] generated = PngMapReader.Read(generatedPath, out int generatedWidth, out int generatedHeight);
            Color[] shipped = PngMapReader.Read(shippedPath, out int shippedWidth, out int shippedHeight);

            Assert.Equal(shippedWidth, generatedWidth);
            Assert.Equal(shippedHeight, generatedHeight);
            Assert.Equal(generated, shipped);

            Assert.True(generatedWidth >= 2400, $"World review sheet is only {generatedWidth} px wide; expected all zone tiles at full 128 px scale.");
            Assert.True(generatedHeight >= 1800, $"World review sheet is only {generatedHeight} px tall; expected every zone panel and prop row.");
        }
        finally
        {
            Directory.Delete(generatedDirectory, recursive: true);
        }
    }

    private static void AssertWorldPixelsEqual(string key, string firstPath, string secondPath, string context)
    {
        Color[] first = PngMapReader.Read(firstPath, out int firstWidth, out int firstHeight);
        Color[] second = PngMapReader.Read(secondPath, out int secondWidth, out int secondHeight);

        Assert.Equal(firstWidth, secondWidth);
        Assert.Equal(firstHeight, secondHeight);

        for (int i = 0; i < first.Length; i++)
        {
            if (first[i] != second[i])
            {
                Assert.Fail($"World sprite '{key}' differs from {context} at pixel {i}.");
            }
        }
    }

    private static void RunPythonScript(string script, params string[] arguments)
    {
        ProcessStartInfo start = new()
        {
            FileName = "python3",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        start.ArgumentList.Add(script);

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start python3.");
        string standardOutput = process.StandardOutput.ReadToEnd();
        string standardError = process.StandardError.ReadToEnd();

        Assert.True(process.WaitForExit(180_000), $"Python script timed out.\n{standardOutput}\n{standardError}");
        Assert.True(process.ExitCode == 0, $"Python script exited with code {process.ExitCode}.\n{standardOutput}\n{standardError}");
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);

        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "tools", "art_pipeline", "generate_assets.py")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root from the test output directory.");
    }

    private static int GetExpectedCanvasSize(string key) => AssetResolution.GetCanvasSize(key);

    private static bool IsBoss(string key) =>
        key.StartsWith("boss_", StringComparison.OrdinalIgnoreCase);

    private static bool IsWeapon(string key) =>
        key.StartsWith("wpn_", StringComparison.OrdinalIgnoreCase);

    private static bool IsShield(string key) =>
        key.StartsWith("shd_", StringComparison.OrdinalIgnoreCase);

    private static bool IsFloorTile(string key) =>
        key.StartsWith("floor_", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("_ground", StringComparison.OrdinalIgnoreCase);

    private static bool IsEnemySprite(string key) =>
        key.StartsWith("enemy_", StringComparison.OrdinalIgnoreCase);

    private static bool IsPlayerSprite(string key) =>
        key.StartsWith("player_", StringComparison.OrdinalIgnoreCase);

    private static bool IsSheetSprite(string key) =>
        IsPlayerSprite(key) || IsEnemySprite(key) || IsBoss(key);

    private static int GetExpectedSpriteWidth(string key, int cellSize)
    {
        if (IsPlayerSprite(key))
        {
            return PlayerSpriteSheetRules.SheetWidth;
        }

        if (IsEnemySprite(key))
        {
            return EnemySpriteSheetRules.SheetWidth;
        }

        if (IsBoss(key))
        {
            return BossSpriteSheetRules.SheetWidth;
        }

        return cellSize;
    }

    private static void ValidateSheetSpriteHeadersAndAnchor(string key, int frameCount, int frameSize, bool isBoss)
    {
        Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"Sprite '{key}' is missing from the manifest.");
        PngHeader header = ReadPngHeader(ResolvePath(entry));
        Assert.Equal(frameSize * frameCount, header.Width);
        Assert.Equal(frameSize, header.Height);

        Color[] sheetPixels = ReadSpritePixels(key, ResolvePath(entry), out int sheetWidth, out int sheetHeight);
        Assert.Equal(frameSize * frameCount, sheetWidth);
        Assert.Equal(frameSize, sheetHeight);

        for (int frame = 0; frame < frameCount; frame++)
        {
            ValidateSheetSpriteCell(
                key,
                frame,
                sheetPixels,
                sheetWidth,
                frameSize,
                isBoss ? 168 : 84,
                isBoss ? 196 : 96,
                isBoss ? 210 : 104,
                isBoss ? 222 : 112,
                isBoss ? 116 : 58,
                isBoss ? 140 : 70,
                validatePixels: false);
        }
    }

    private static void ValidateSheetSpriteCell(
        string key,
        int frame,
        Color[] sheetPixels,
        int sheetWidth,
        int cellSize,
        int minHeight,
        int maxHeight,
        int minBottom,
        int maxBottom,
        int minCentroid,
        int maxCentroid,
        bool validatePixels)
    {
        int cellLeft = frame * cellSize;
        int top = int.MaxValue;
        int bottom = -1;
        long sumX = 0;
        long opaque = 0;

        for (int y = 0; y < cellSize; y++)
        {
            int rowStart = y * sheetWidth;

            for (int x = 0; x < cellSize; x++)
            {
                Color pixel = sheetPixels[rowStart + cellLeft + x];

                if (pixel.A == 0)
                {
                    continue;
                }

                if (validatePixels)
                {
                    Assert.True(pixel.A == 255, $"Sprite sheet '{key}' frame {frame} contains semi-transparent alpha {pixel.A}.");
                    Assert.True(
                        NearestPaletteDistance(pixel) <= MaxPaletteDistance,
                        $"Sprite sheet '{key}' frame {frame} contains off-palette pixel ({pixel.R},{pixel.G},{pixel.B}).");
                }

                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                sumX += x;
                opaque++;
            }
        }

        Assert.True(opaque > 0, $"Sprite sheet '{key}' frame {frame} is fully transparent.");
        int spriteHeight = bottom - top + 1;
        double centroidX = (double)sumX / opaque;
        Assert.InRange(spriteHeight, minHeight, maxHeight);
        Assert.InRange(bottom, minBottom, maxBottom);
        Assert.InRange(centroidX, minCentroid, (double)maxCentroid);
    }

    private static void ValidatePlayerSpriteCell(
        string key,
        int frame,
        Color[] sheetPixels,
        int sheetWidth,
        bool validatePixels = true)
    {
        int cellSize = PlayerSpriteSheetRules.FrameSize;
        int cellLeft = frame * cellSize;
        int top = int.MaxValue;
        int bottom = -1;
        long sumX = 0;
        long opaque = 0;

        for (int y = 0; y < cellSize; y++)
        {
            int rowStart = y * sheetWidth;

            for (int x = 0; x < cellSize; x++)
            {
                Color pixel = sheetPixels[rowStart + cellLeft + x];

                if (pixel.A == 0)
                {
                    continue;
                }

                if (validatePixels)
                {
                    Assert.True(pixel.A == 255, $"Player sheet '{key}' frame {frame} contains semi-transparent alpha {pixel.A}.");
                    Assert.True(
                        NearestPaletteDistance(pixel) <= MaxPaletteDistance,
                        $"Player sheet '{key}' frame {frame} contains off-palette pixel ({pixel.R},{pixel.G},{pixel.B}).");
                }

                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                sumX += x;
                opaque++;
            }
        }

        Assert.True(opaque > 0, $"Player sheet '{key}' frame {frame} is fully transparent.");
        int spriteHeight = bottom - top + 1;
        double centroidX = (double)sumX / opaque;
        Assert.InRange(spriteHeight, 84, 96);
        Assert.InRange(bottom, 104, 112);
        Assert.InRange(centroidX, 58.0, 70.0);
    }

    private static bool IsCharacter(string key)
    {
        if (string.Equals(key, "npc_marker", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return key.StartsWith("player_", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("enemy_", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("npc_", StringComparison.OrdinalIgnoreCase);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (Color[] Pixels, int Width, int Height)> _playerSheetCache = new();

    private static Color[] ReadSpritePixels(string key, string path, out int width, out int height)
    {
        if (!IsSheetSprite(key))
        {
            return PngMapReader.Read(path, out width, out height);
        }

        (Color[] Pixels, int Width, int Height) cached = _playerSheetCache.GetOrAdd(path, static resolved =>
        {
            Color[] decoded = PngMapReader.Read(resolved, out int decodedWidth, out int decodedHeight);
            return (decoded, decodedWidth, decodedHeight);
        });
        width = cached.Width;
        height = cached.Height;
        return cached.Pixels;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, double> _paletteDistanceCache = new();

    internal static double NearestPaletteDistance(Color pixel)
    {
        int key = (pixel.R << 16) | (pixel.G << 8) | pixel.B;

        if (_paletteDistanceCache.TryGetValue(key, out double cached))
        {
            return cached;
        }

        double bestSquared = double.MaxValue;

        for (int i = 0; i < _vaelmoorPalette.Length; i++)
        {
            Color swatch = _vaelmoorPalette[i];
            double dr = pixel.R - swatch.R;
            double dg = pixel.G - swatch.G;
            double db = pixel.B - swatch.B;
            double sq = (dr * dr) + (dg * dg) + (db * db);

            if (sq < bestSquared)
            {
                bestSquared = sq;
            }
        }

        double distance = Math.Sqrt(bestSquared);
        _paletteDistanceCache.TryAdd(key, distance);
        return distance;
    }

    private static double LuminanceDiff(Color a, Color b)
    {
        double la = (0.299 * a.R) + (0.587 * a.G) + (0.114 * a.B);
        double lb = (0.299 * b.R) + (0.587 * b.G) + (0.114 * b.B);
        return Math.Abs(la - lb);
    }

    private static string ResolvePath(AssetEntry entry)
    {
        return Path.Combine(
            _rawContentDirectory,
            entry.Path.Replace('/', Path.DirectorySeparatorChar));
    }

    private static PngHeader ReadPngHeader(string path)
    {
        byte[] file = File.ReadAllBytes(path);

        Assert.True(file.Length >= 33, $"'{path}' is too short to be a PNG.");
        Assert.Equal(137, file[0]);
        Assert.Equal((byte)'P', file[1]);
        Assert.Equal((byte)'N', file[2]);
        Assert.Equal((byte)'G', file[3]);
        Assert.Equal(13, BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(8, 4)));
        Assert.Equal("IHDR", Encoding.ASCII.GetString(file, 12, 4));

        return new PngHeader(
            BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(16, 4)),
            BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(20, 4)),
            file[24],
            file[25],
            file[28]);
    }

    private static WavInfo ReadWav(string path)
    {
        byte[] file = File.ReadAllBytes(path);

        Assert.True(file.Length > 44, $"'{path}' is too short to be a RIFF/WAVE file.");
        Assert.Equal("RIFF", Encoding.ASCII.GetString(file, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(file, 8, 4));

        int formatOffset = -1;
        int dataOffset = -1;
        int dataLength = 0;
        int offset = 12;

        while (offset + 8 <= file.Length)
        {
            string id = Encoding.ASCII.GetString(file, offset, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset + 4, 4));
            Assert.True(size >= 0 && offset + 8 + size <= file.Length, $"'{path}' has a truncated '{id}' chunk.");

            if (id == "fmt ")
            {
                formatOffset = offset + 8;
            }
            else if (id == "data")
            {
                dataOffset = offset + 8;
                dataLength = size;
                break;
            }

            offset += 8 + size + (size & 1);
        }

        Assert.True(formatOffset >= 0, $"'{path}' has no 'fmt ' chunk.");
        Assert.True(dataOffset >= 0, $"'{path}' has no 'data' chunk.");
        Assert.True(formatOffset + 16 <= file.Length, $"'{path}' has a truncated 'fmt ' chunk.");

        int audioFormat = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(formatOffset, 2));
        int channels = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(formatOffset + 2, 2));
        int sampleRate = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(formatOffset + 4, 4));
        int bitsPerSample = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(formatOffset + 14, 2));
        int bytesPerSample = Math.Max(1, bitsPerSample / 8);
        int sampleCount = dataLength / bytesPerSample;

        return new WavInfo(audioFormat, channels, sampleRate, bitsPerSample, dataOffset, dataLength, sampleCount);
    }

    private static OggInfo ReadOgg(string path)
    {
        byte[] file = File.ReadAllBytes(path);

        Assert.True(file.Length > 64, $"'{path}' is too short to be an Ogg Vorbis file.");
        Assert.Equal("OggS", Encoding.ASCII.GetString(file, 0, 4));

        int vorbisOffset = FindSequence(file, new byte[] { 0x01, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s' });
        int channels = 0;
        uint sampleRate = 0;

        if (vorbisOffset >= 0 && vorbisOffset + 16 <= file.Length)
        {
            channels = file[vorbisOffset + 11];
            sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(vorbisOffset + 12, 4));
        }

        long lastGranule = 0;
        int offset = 0;

        while (offset + 27 <= file.Length && Encoding.ASCII.GetString(file, offset, 4) == "OggS")
        {
            int segments = file[offset + 26];
            int bodyLength = 0;

            for (int i = 0; i < segments; i++)
            {
                bodyLength += file[offset + 27 + i];
            }

            int next = offset + 27 + segments + bodyLength;

            if (next > file.Length)
            {
                break;
            }

            long granule = BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(offset + 6, 8));

            if (granule > 0)
            {
                lastGranule = granule;
            }

            offset = next;
        }

        return new OggInfo(vorbisOffset >= 0, channels, sampleRate, lastGranule);
    }

    private static int FindSequence(byte[] haystack, byte[] needle)
    {
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            bool match = true;

            for (int j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return i;
            }
        }

        return -1;
    }

    private sealed class IdleInputSource : IInputSource
    {
        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = default,
                Mouse = default,
                GamePad = default,
            };
        }
    }

    private readonly record struct PngHeader(int Width, int Height, int BitDepth, int ColorType, int Interlace);

    private readonly record struct WavInfo(
        int AudioFormat,
        int Channels,
        int SampleRate,
        int BitsPerSample,
        int DataOffset,
        int DataLength,
        int SampleCount);

    private readonly record struct OggInfo(bool HasVorbisHeader, int Channels, uint SampleRate, long LastGranule);
}
