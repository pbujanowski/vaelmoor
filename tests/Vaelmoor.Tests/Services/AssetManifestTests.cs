using Microsoft.Xna.Framework;

using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class AssetManifestTests : IDisposable
{
    private readonly string _directory;

    public AssetManifestTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-assets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void LoadReadsKeysAndPaths()
    {
        string path = WriteManifest("""
        {
          "assets": [
            { "key": "player_vanguard", "path": "Sprites/player_vanguard.png" },
            { "key": "sfx_parry", "path": "Audio/sfx_parry.wav" },
            { "key": "bgm_ash_swamp", "path": "Audio/bgm_ash_swamp.ogg" }
          ]
        }
        """);

        AssetManifest manifest = AssetManifest.Load(path);

        Assert.Equal(3, manifest.Count);
        Assert.True(manifest.TryGet("player_vanguard", out AssetEntry texture));
        Assert.Equal(AssetKind.Texture, texture.Kind);
        Assert.True(manifest.TryGet("sfx_parry", out AssetEntry sound));
        Assert.Equal(AssetKind.SoundEffect, sound.Kind);
        Assert.True(manifest.TryGet("bgm_ash_swamp", out AssetEntry music));
        Assert.Equal(AssetKind.Music, music.Kind);
    }

    [Theory]
    [InlineData("player/vanguard")]
    [InlineData("player_vanguard")]
    [InlineData("PLAYER/VANGUARD")]
    [InlineData("  player_Vanguard  ")]
    public void LookupNormalizesSlashCaseAndSpaces(string key)
    {
        string path = WriteManifest("""
        { "assets": [ { "key": "player_vanguard", "path": "Sprites/player_vanguard.png" } ] }
        """);

        AssetManifest manifest = AssetManifest.Load(path);

        Assert.True(manifest.TryGet(key, out AssetEntry entry));
        Assert.Equal("Sprites/player_vanguard.png", entry.Path);
    }

    [Fact]
    public void NormalizeKeyReplacesSeparators()
    {
        Assert.Equal("enemy_direwolf", AssetManifest.NormalizeKey("enemy/DireWolf"));
        Assert.Equal("zone_camp_ground", AssetManifest.NormalizeKey("zone\\camp\\ground"));
        Assert.Equal(string.Empty, AssetManifest.NormalizeKey(null));
        Assert.Equal(string.Empty, AssetManifest.NormalizeKey("   "));
    }

    [Theory]
    [InlineData("a.png", AssetKind.Texture)]
    [InlineData("a.PNG", AssetKind.Texture)]
    [InlineData("a.wav", AssetKind.SoundEffect)]
    [InlineData("a.ogg", AssetKind.Music)]
    [InlineData("a.txt", AssetKind.Unknown)]
    [InlineData("", AssetKind.Unknown)]
    public void GetKindUsesTheExtension(string path, AssetKind expected)
    {
        Assert.Equal(expected, AssetManifest.GetKind(path));
    }

    [Fact]
    public void MissingFileGivesEmptyManifestWithOneWarning()
    {
        List<string> warnings = new();

        AssetManifest manifest = AssetManifest.Load(Path.Combine(_directory, "absent.json"), warnings.Add);

        Assert.Same(AssetManifest.Empty, manifest);
        Assert.Equal(0, manifest.Count);
        Assert.Single(warnings);
    }

    [Fact]
    public void InvalidJsonGivesEmptyManifestWithoutThrowing()
    {
        string path = Path.Combine(_directory, AssetManifest.ManifestFileName);
        File.WriteAllText(path, "{ not json");
        List<string> warnings = new();

        AssetManifest manifest = AssetManifest.Load(path, warnings.Add);

        Assert.Equal(0, manifest.Count);
        Assert.Single(warnings);
    }

    [Fact]
    public void BrokenEntriesAreSkippedAndValidOnesLoad()
    {
        string path = WriteManifest("""
        {
          "assets": [
            null,
            { "path": "Sprites/no_key.png" },
            { "key": "no_path" },
            { "key": "unknown_type", "path": "Sprites/readme.txt" },
            { "key": "escape", "path": "../outside.png" },
            { "key": "absolute", "path": "/tmp/absolute.png" },
            { "key": "good", "path": "Sprites/good.png" }
          ]
        }
        """);
        List<string> warnings = new();

        AssetManifest manifest = AssetManifest.Load(path, warnings.Add);

        Assert.Equal(1, manifest.Count);
        Assert.True(manifest.TryGet("good", out _));
        Assert.False(manifest.TryGet("escape", out _));
        Assert.Equal(6, warnings.Count);
    }

    [Fact]
    public void DuplicateKeysKeepTheFirstEntry()
    {
        string path = WriteManifest("""
        {
          "assets": [
            { "key": "dup", "path": "Sprites/first.png" },
            { "key": "DUP", "path": "Sprites/second.png" }
          ]
        }
        """);
        List<string> warnings = new();

        AssetManifest manifest = AssetManifest.Load(path, warnings.Add);

        Assert.Equal(1, manifest.Count);
        Assert.True(manifest.TryGet("dup", out AssetEntry entry));
        Assert.Equal("Sprites/first.png", entry.Path);
        Assert.Single(warnings);
    }

    [Fact]
    public void TryResolvePathFindsAnExistingFileRelativeToTheRawFolder()
    {
        string path = WriteManifest("""
        { "assets": [ { "key": "player_vanguard", "path": "Sprites/player_vanguard.png" } ] }
        """);
        string sprites = Path.Combine(_directory, "Raw", "Sprites");
        Directory.CreateDirectory(sprites);
        File.WriteAllBytes(Path.Combine(sprites, "player_vanguard.png"), Array.Empty<byte>());
        AssetManifest manifest = AssetManifest.Load(path);

        bool found = manifest.TryResolvePath(Path.Combine(_directory, "Raw"), "player_vanguard", out string resolved);

        Assert.True(found);
        Assert.Equal(Path.Combine(sprites, "player_vanguard.png"), resolved);
    }

    [Fact]
    public void TryResolvePathReturnsFalseWhenTheFileIsMissingButStillReportsThePath()
    {
        string path = WriteManifest("""
        { "assets": [ { "key": "player_vanguard", "path": "Sprites/player_vanguard.png" } ] }
        """);
        AssetManifest manifest = AssetManifest.Load(path);

        bool found = manifest.TryResolvePath(Path.Combine(_directory, "Raw"), "player_vanguard", out string resolved);

        Assert.False(found);
        Assert.Equal(Path.Combine(_directory, "Raw", "Sprites", "player_vanguard.png"), resolved);
    }

    [Fact]
    public void ShippedManifestLoadsEveryRequiredKey()
    {
        string assetsDirectory = Path.Combine(AppContext.BaseDirectory, "Data", AssetManifest.AssetsFolderName);
        List<string> warnings = new();

        AssetManifest manifest = AssetManifest.LoadFromDirectory(assetsDirectory, warnings.Add);

        Assert.Empty(warnings);
        Assert.True(manifest.TryGet("player_vanguard", out _));
        Assert.True(manifest.TryGet("enemy/direwolf", out _));
        Assert.False(manifest.TryGet("tile_swamp_ground", out _));
        Assert.True(manifest.TryGet("sfx_sword_swing", out _));
        Assert.True(manifest.TryGet("sfx_parry", out _));
        Assert.True(manifest.TryGet("bgm_ash_swamp", out _));

        // Every key the game looks up must resolve, including the zone ambience and the greybox fallbacks.
        Assert.True(manifest.TryGet("ambient/camp", out _));
        Assert.True(manifest.TryGet("ambient/woods", out _));
        Assert.True(manifest.TryGet("ambient/swamp", out _));
        Assert.True(manifest.TryGet("zone/camp/ground", out _));
        Assert.True(manifest.TryGet("zone/woods/ground", out _));
        Assert.True(manifest.TryGet("zone/swamp/ground", out _));
        Assert.True(manifest.TryGet("world/wall", out _));
        Assert.True(manifest.TryGet("npc/warden", out _));
        Assert.True(manifest.TryGet("npc/mosswitch", out _));
        Assert.True(manifest.TryGet("loot/drop", out _));
        Assert.True(manifest.TryGet("npc/marker", out _));
        Assert.True(manifest.TryGet("sfx_entity_die", out _));
        Assert.True(manifest.TryGet("sfx_item_pickup", out _));
    }

    [Fact]
    public void PremultiplyAlphaScalesColorByAlpha()
    {
        Color[] pixels =
        [
            new Color(200, 100, 50, 128),
            new Color(200, 100, 50, 255),
            new Color(200, 100, 50, 0),
        ];

        AssetManager.PremultiplyAlpha(pixels);

        Assert.Equal(100, pixels[0].R);
        Assert.Equal(50, pixels[0].G);
        Assert.Equal(25, pixels[0].B);
        Assert.Equal(128, pixels[0].A);
        Assert.Equal(200, pixels[1].R);
        Assert.Equal(0, pixels[2].R);
        Assert.Equal(0, pixels[2].A);
    }

    [Fact]
    public void HeadlessAssetManagerReturnsNullAndWarnsOncePerKey()
    {
        string path = WriteManifest("""
        { "assets": [ { "key": "player_vanguard", "path": "Sprites/player_vanguard.png" } ] }
        """);
        List<string> warnings = new();
        using AssetManager assets = new(AssetManifest.Load(path), Path.Combine(_directory, "Raw"), warningSink: warnings.Add);

        Assert.True(assets.IsHeadless);
        Assert.Null(assets.GetTexture("player_vanguard"));
        Assert.Null(assets.GetTexture("player/vanguard"));
        Assert.Null(assets.GetTexture("unknown/key"));
        Assert.Null(assets.GetSoundEffect("player_vanguard"));
        Assert.Equal(2, warnings.Count);

        // A cached miss must not warn again or count as a loaded asset.
        Assert.Equal(0, assets.LoadedTextureCount);
        Assert.Equal(0, assets.LoadedSoundCount);
    }

    [Fact]
    public void MissingDirectionalVariantsFallBackToNullAndWarnOncePerKey()
    {
        string path = WriteManifest("""
        { "assets": [ { "key": "player_vanguard", "path": "Sprites/player_vanguard.png" } ] }
        """);
        List<string> warnings = new();
        using AssetManager assets = new(AssetManifest.Load(path), Path.Combine(_directory, "Raw"), warningSink: warnings.Add);

        Assert.Null(assets.GetTexture("player_vanguard_up"));
        Assert.Null(assets.GetTexture("player_vanguard_up"));
        Assert.Null(assets.GetTexture("player_vanguard_side"));
        Assert.Null(assets.GetTexture("player_vanguard_side"));
        Assert.Equal(2, warnings.Count);
    }

    [Fact]
    public void AssetManagerRejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new AssetManager(null!, _directory));
        Assert.Throws<ArgumentException>(() => new AssetManager(AssetManifest.Empty, " "));
    }

    private string WriteManifest(string json)
    {
        string path = Path.Combine(_directory, AssetManifest.ManifestFileName);
        File.WriteAllText(path, json);
        return path;
    }
}
