using System.Buffers.Binary;
using System.Text;

using Microsoft.Xna.Framework;

using Vaelmoor.Services;
using Vaelmoor.Tests.Services;

using Xunit;

namespace Vaelmoor.Tests;

/// <summary>
/// Raw asset gate for T6.3. It scans the real asset manifest and the shipped <c>Content/Raw</c> folder without a
/// graphics device: every sprite must be a 64 px multiple with an alpha channel, cutouts must have transparent
/// corners and hard alpha, full-bleed tiles must stay opaque, humanoid bodies must hit the art-bible metrics, and
/// every WAV/Ogg file must carry a real PCM/Vorbis header with the expected format, length and start transient.
/// </summary>
public sealed class AssetIntegrityTests
{
    private static readonly string _manifestDirectory = Path.Combine(
        AppContext.BaseDirectory,
        DataLoader.DataDirectoryName,
        AssetManifest.AssetsFolderName);

    private static readonly string _rawContentDirectory = AssetManager.GetDefaultRawContentDirectory();

    private static readonly Lazy<AssetManifest> _shippedManifest = new(() =>
        AssetManifest.LoadFromDirectory(_manifestDirectory));

    /// <summary>Textures that intentionally fill the whole 64x64 canvas and therefore keep opaque corners.</summary>
    private static readonly HashSet<string> _fullBleedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "world_wall",
        "wall_camp",
        "wall_woods",
        "wall_swamp",
        "zone_camp_ground",
        "zone_woods_ground",
        "zone_swamp_ground",
        "tile_swamp_ground",
    };

    /// <summary>Every sprite listed by T6.3, including the legacy aliases of the manifest.</summary>
    private static readonly string[] _requiredSpriteKeys =
    {
        "player_vanguard",
        "player_stalker",
        "player_witchhunter",
        "enemy_direwolf",
        "enemy_deserterbandit",
        "enemy_banditarcher",
        "enemy_mireghoul",
        "npc_warden",
        "npc_quartermaster",
        "npc_mosswitch",
        "npc_marker",
        "world_campfire",
        "world_portal",
        "loot_drop",
        "world_wall",
        "wall_camp",
        "wall_woods",
        "wall_swamp",
        "tile_swamp_ground",
        "zone_camp_ground",
        "zone_woods_ground",
        "zone_swamp_ground",
    };

    /// <summary>Every audio key of T6.3 plus the legacy swamp score.</summary>
    private static readonly string[] _requiredAudioKeys =
    {
        "sfx_sword_swing",
        "sfx_parry",
        "sfx_entity_die",
        "sfx_item_pickup",
        "sfx_bow_shoot",
        "sfx_lantern_toggle",
        "sfx_portal_enter",
        "sfx_dread_rattled",
        "sfx_dread_terrified",
        "ambient_camp",
        "ambient_woods",
        "ambient_swamp",
        "bgm_ash_swamp",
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
    public void EverySpriteIsA64PixelMultipleWithAnAlphaChannel()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture)
            {
                continue;
            }

            PngHeader header = ReadPngHeader(ResolvePath(entry));

            Assert.Equal(8, header.BitDepth);
            Assert.Equal(6, header.ColorType);
            Assert.Equal(0, header.Interlace);
            Assert.True(header.Width > 0 && header.Height > 0, $"Sprite '{entry.Key}' has an empty canvas.");
            Assert.True(
                header.Width % 64 == 0 && header.Height % 64 == 0,
                $"Sprite '{entry.Key}' is {header.Width}x{header.Height}; expected multiples of 64.");
            Assert.True(
                header.Width == 64 && header.Height == 64,
                $"Sprite '{entry.Key}' is {header.Width}x{header.Height}; this pack ships single 64x64 frames.");
        }
    }

    [Fact]
    public void CutoutSpritesHaveTransparentCornersHardAlphaAndNoHalo()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture || _fullBleedKeys.Contains(entry.Key))
            {
                continue;
            }

            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out int width, out int height);

            Assert.Equal((byte)0, pixels[0].A);
            Assert.Equal((byte)0, pixels[width - 1].A);
            Assert.Equal((byte)0, pixels[(height - 1) * width].A);
            Assert.Equal((byte)0, pixels[(height * width) - 1].A);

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

            Assert.True(softPixels == 0, $"Sprite '{entry.Key}' has {softPixels} semi-transparent fringe pixels.");
            Assert.True(haloPixels == 0, $"Sprite '{entry.Key}' has {haloPixels} white/magenta background pixels.");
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
    public void CharacterSpritesMatchBodyHeightFootAnchorAndCentering()
    {
        foreach (AssetEntry entry in Manifest.Entries)
        {
            if (entry.Kind != AssetKind.Texture || !IsCharacter(entry.Key))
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

            Assert.True(count > 0, $"Character sprite '{entry.Key}' is fully transparent.");

            int height = bottom - top + 1;
            double centroidX = (double)sumX / count;

            Assert.True(
                height is >= 42 and <= 48,
                $"Character sprite '{entry.Key}' is {height} px tall; the art bible requires 42-48 px.");
            Assert.True(
                bottom is >= 52 and <= 56,
                $"Character sprite '{entry.Key}' has its feet at y={bottom}; the art bible requires y≈54.");
            Assert.True(
                centroidX is >= 29 and <= 35,
                $"Character sprite '{entry.Key}' has its body centroid at x={centroidX:F1}; the art bible requires x≈32.");
        }
    }

    [Fact]
    public void GroundTilesKeepLowContrastSoActorsReadClearly()
    {
        foreach (string key in new[] { "zone_camp_ground", "zone_woods_ground", "zone_swamp_ground", "tile_swamp_ground" })
        {
            Assert.True(Manifest.TryGet(key, out AssetEntry entry), $"Ground key '{key}' is missing.");
            Color[] pixels = PngMapReader.Read(ResolvePath(entry), out _, out _);
            double min = double.MaxValue;
            double max = double.MinValue;

            for (int i = 0; i < pixels.Length; i++)
            {
                double luminance = (0.299 * pixels[i].R) + (0.587 * pixels[i].G) + (0.114 * pixels[i].B);
                min = Math.Min(min, luminance);
                max = Math.Max(max, luminance);
            }

            Assert.True(
                max - min <= 70.0,
                $"Ground tile '{key}' spans {max - min:F1} luminance; the art bible wants a low-contrast floor.");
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
