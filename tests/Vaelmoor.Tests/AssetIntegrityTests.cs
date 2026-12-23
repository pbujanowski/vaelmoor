using System.Buffers.Binary;
using System.Text;

using Microsoft.Xna.Framework;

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
        "boss_mire_sovereign",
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
        "world_wall",
        "wall_camp",
        "wall_woods",
        "wall_swamp",
        "zone_camp_ground",
        "zone_woods_ground",
        "zone_swamp_ground",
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

            Assert.Equal(8, header.BitDepth);
            Assert.Equal(6, header.ColorType);
            Assert.Equal(0, header.Interlace);
            Assert.True(header.Width > 0 && header.Height > 0, $"Sprite '{entry.Key}' has an empty canvas.");
            Assert.True(
                header.Width == expectedSize && header.Height == expectedSize,
                $"Sprite '{entry.Key}' is {header.Width}x{header.Height}; expected {expectedSize}x{expectedSize}.");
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
            PngHeader header = ReadPngHeader(ResolvePath(entry));

            Assert.True(
                AssetResolution.HasCanonicalDensity(entry.Key),
                $"Sprite '{entry.Key}' breaks the 2 px/u policy: canvas {expectedCanvas} px, world frame {AssetResolution.GetWorldFrameSize(entry.Key)} u.");
            Assert.Equal(2f, AssetResolution.GetDensity(entry.Key), 3);
            Assert.True(
                header.Width == expectedCanvas && header.Height == expectedCanvas,
                $"Sprite '{entry.Key}' is {header.Width}x{header.Height}; its category density requires {expectedCanvas}x{expectedCanvas} for a {AssetResolution.GetWorldFrameSize(entry.Key)} u frame.");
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
        Assert.Equal(128, shadowHeader.Width);
        Assert.Equal(128, shadowHeader.Height);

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
            Assert.Equal(128, header.Width);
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

            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out int width, out int height);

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
    public void EverySpriteAdheresToTheVaelmoorColorPalette()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture)
            {
                continue;
            }

            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out _, out _);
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

                        Color[] pixels = PngMapReader.Read(path, out int width, out int height);
                        Assert.Equal(128, width);
                        Assert.Equal(128, height);

                        int left = width;
                        int right = -1;
                        int top = int.MaxValue;
                        int bottom = -1;
                        long sumX = 0;
                        long opaque = 0;

                        for (int i = 0; i < pixels.Length; i++)
                        {
                            Color pixel = pixels[i];

                            if (pixel.A == 0)
                            {
                                continue;
                            }

                            Assert.True(pixel.A == 255, $"Preset asset '{key}' contains semi-transparent alpha {pixel.A}.");
                            Assert.True(
                                NearestPaletteDistance(pixel) <= MaxPaletteDistance,
                                $"Preset asset '{key}' contains off-palette pixel ({pixel.R},{pixel.G},{pixel.B}).");

                            int x = i % width;
                            int y = i / width;
                            left = Math.Min(left, x);
                            right = Math.Max(right, x);
                            top = Math.Min(top, y);
                            bottom = Math.Max(bottom, y);
                            sumX += x;
                            opaque++;
                        }

                        Assert.True(opaque > 0, $"Preset asset '{key}' is fully transparent.");
                        Assert.Equal((byte)0, pixels[0].A);
                        Assert.Equal((byte)0, pixels[width - 1].A);
                        Assert.Equal((byte)0, pixels[(height - 1) * width].A);
                        Assert.Equal((byte)0, pixels[(height * width) - 1].A);

                        int spriteHeight = bottom - top + 1;
                        double centroidX = (double)sumX / opaque;
                        Assert.InRange(spriteHeight, 84, 96);
                        Assert.InRange(bottom, 104, 112);
                        Assert.InRange(centroidX, 58.0, 70.0);
                        Assert.True(right >= left);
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

    internal static double NearestPaletteDistance(Color pixel)
    {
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

        return Math.Sqrt(bestSquared);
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
