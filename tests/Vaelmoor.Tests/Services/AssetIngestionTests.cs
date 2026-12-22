using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

using Microsoft.Xna.Framework;

using Vaelmoor.Tests.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class AssetIngestionTests : IDisposable
{
    private readonly string _repoRoot;
    private readonly string _fixtureRoot;
    private readonly string _scriptPath;
    private readonly string _palettePath;

    public AssetIngestionTests()
    {
        _repoRoot = FindRepoRoot();
        _scriptPath = Path.Combine(_repoRoot, "tools", "art_pipeline", "ingest_assets.py");
        _palettePath = Path.Combine(_repoRoot, "docs", "assets", "vaelmoor_palette.hex");
        _fixtureRoot = Path.Combine(Path.GetTempPath(), "vaelmoor-ingest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_fixtureRoot);
        Directory.CreateDirectory(Path.Combine(_fixtureRoot, "docs", "assets"));
        Directory.CreateDirectory(Path.Combine(_fixtureRoot, "src", "Vaelmoor", "Content", "Raw", "Incoming"));
        File.Copy(_palettePath, Path.Combine(_fixtureRoot, "docs", "assets", "vaelmoor_palette.hex"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_fixtureRoot))
        {
            Directory.Delete(_fixtureRoot, recursive: true);
        }
    }

    [Fact]
    public void IngestChromaKeysNearMagentaQuantizesAndResizesPngCategories()
    {
        WriteManifest(
            ("enemy_test", "Sprites/enemy_test.png"),
            ("boss_test", "Sprites/boss_test.png"),
            ("wpn_test", "Sprites/wpn_test.png"));

        Color[] palette = LoadPalette();
        Color paletteColor = new(palette[8].R, palette[8].G, palette[8].B);
        Color[,] enemyPixels = new Color[4, 4];

        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                enemyPixels[y, x] = paletteColor;
            }
        }

        enemyPixels[0, 0] = new Color(255, 0, 255);
        enemyPixels[0, 1] = new Color(210, 0, 255); // distance exactly 45 -> transparent
        enemyPixels[0, 2] = new Color(209, 0, 255); // distance 46 -> kept
        enemyPixels[0, 3] = new Color(0x68, 0x70, 0x7A);
        enemyPixels[1, 0] = new Color(250, 10, 250); // near-magenta fringe
        enemyPixels[1, 1] = new Color(255, 45, 255); // distance exactly 45 -> transparent
        enemyPixels[1, 2] = new Color(255, 46, 255); // distance 46 -> kept
        enemyPixels[1, 3] = new Color(0xEB, 0x9E, 0x38);

        WriteImageFromPpm(Path.Combine(Incoming, "enemy_test.png"), 4, 4, (x, y) => enemyPixels[y, x]);
        WriteImageFromPpm(Path.Combine(Incoming, "boss_test.png"), 3, 3, (_, _) => new Color(0x44, 0x61, 0x48));
        WriteImageFromPpm(Path.Combine(Incoming, "wpn_test.png"), 3, 3, (_, _) => new Color(0x9E, 0x3E, 0x42));

        ProcessResult result = RunIngest();
        Assert.Equal(0, result.ExitCode);
        Assert.Empty(Directory.GetFiles(Incoming, "*.png"));

        string enemyPath = TargetPath("Sprites/enemy_test.png");
        Color[] enemy = PngMapReader.Read(enemyPath, out int enemyWidth, out int enemyHeight);
        Assert.Equal(128, enemyWidth);
        Assert.Equal(128, enemyHeight);

        // 4x4 source -> 32x32 blocks. Sample the center of each source texel.
        Assert.Equal((byte)0, enemy[(16 * 128) + 16].A);
        Assert.Equal((byte)0, enemy[(16 * 128) + 48].A);
        Assert.Equal((byte)255, enemy[(16 * 128) + 80].A);
        Assert.Equal(new Color(0x68, 0x70, 0x7A), enemy[(16 * 128) + 112]);
        Assert.Equal((byte)0, enemy[(48 * 128) + 16].A);
        Assert.Equal((byte)0, enemy[(48 * 128) + 48].A);
        Assert.Equal((byte)255, enemy[(48 * 128) + 80].A);
        Assert.Equal((byte)0, enemy[0].A);
        Assert.Equal((byte)255, enemy[^1].A);
        Assert.Equal(paletteColor, enemy[^1]);

        foreach (Color pixel in enemy)
        {
            Assert.True(pixel.A is 0 or 255, "Output alpha must be binary.");

            if (pixel.A == 255)
            {
                Assert.Contains(palette, swatch => swatch.R == pixel.R && swatch.G == pixel.G && swatch.B == pixel.B);
            }
        }

        Color[] boss = PngMapReader.Read(TargetPath("Sprites/boss_test.png"), out int bossWidth, out int bossHeight);
        Assert.Equal(256, bossWidth);
        Assert.Equal(256, bossHeight);
        Assert.Equal(new Color(0x44, 0x61, 0x48), boss[(128 * 256) + 128]);

        Color[] weapon = PngMapReader.Read(TargetPath("Sprites/wpn_test.png"), out int weaponWidth, out int weaponHeight);
        Assert.Equal(64, weaponWidth);
        Assert.Equal(64, weaponHeight);
        Assert.Equal(new Color(0x9E, 0x3E, 0x42), weapon[(32 * 64) + 32]);
    }

    [Fact]
    public void IngestResolvesAliasedJpegToOpaqueHarmonizedGroundTile()
    {
        WriteManifest(("zone_camp_ground", "Sprites/zone_camp_ground.png"));
        WriteImageFromPpm(
            Path.Combine(Incoming, "tile_camp_ground.jpg"),
            16,
            16,
            (x, y) =>
            {
                byte value = (byte)((x + y) * 8);
                return new Color(value, (byte)(value * 0.85), (byte)(value * 0.7));
            });

        ProcessResult result = RunIngest();
        Assert.Equal(0, result.ExitCode);
        Assert.False(File.Exists(Path.Combine(Incoming, "tile_camp_ground.jpg")));

        string output = TargetPath("Sprites/zone_camp_ground.png");
        Assert.True(File.Exists(output));
        Color[] pixels = PngMapReader.Read(output, out int width, out int height);
        Assert.Equal(128, width);
        Assert.Equal(128, height);

        Color[] palette = LoadPalette();
        double minLuminance = double.MaxValue;
        double maxLuminance = double.MinValue;
        double totalLuminance = 0.0;

        foreach (Color pixel in pixels)
        {
            Assert.Equal((byte)255, pixel.A);
            Assert.Contains(palette, swatch => swatch.R == pixel.R && swatch.G == pixel.G && swatch.B == pixel.B);
            double luminance = (0.299 * pixel.R) + (0.587 * pixel.G) + (0.114 * pixel.B);
            minLuminance = Math.Min(minLuminance, luminance);
            maxLuminance = Math.Max(maxLuminance, luminance);
            totalLuminance += luminance;
        }

        Assert.True(maxLuminance - minLuminance <= 70.0);
        Assert.True(totalLuminance / pixels.Length <= 90.0);
    }

    [Fact]
    public void IngestTrimsNormalizesAndConvertsWavFormats()
    {
        WriteManifest(
            ("sfx_test", "Audio/sfx_test.wav"),
            ("sfx_step_test", "Audio/sfx_step_test.wav"),
            ("ambient_test", "Audio/ambient_test.wav"));

        short[] sfxSignal = new short[2205];
        for (int i = 0; i < sfxSignal.Length; i++)
        {
            sfxSignal[i] = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / 22050.0) * 8192.0);
        }

        WritePcm16Wav(Path.Combine(Incoming, "sfx_test.wav"), 22050, WithSilence(sfxSignal, 1102, 2205));
        WritePcm16Wav(
            Path.Combine(Incoming, "sfx_step_test.wav"),
            44100,
            WithSilence(ConstantAmplitude(4410, 3000), 2205, 2205));
        WritePcm16Wav(
            Path.Combine(Incoming, "ambient_test.wav"),
            44100,
            WithSilence(ConstantAmplitude(4410, 6000), 2205, 2205));

        ProcessResult result = RunIngest();
        Assert.Equal(0, result.ExitCode);
        Assert.Empty(Directory.GetFiles(Incoming, "*.wav"));

        WavData sfx = ReadWav(TargetPath("Audio/sfx_test.wav"));
        Assert.Equal(1, sfx.Format);
        Assert.Equal(1, sfx.Channels);
        Assert.Equal(44100, sfx.SampleRate);
        Assert.Equal(16, sfx.BitsPerSample);
        Assert.InRange(sfx.Samples.Length / 44100.0, 0.085, 0.14);
        Assert.InRange(PeakDb(sfx.Samples), -3.15, -2.85);
        Assert.True(Rms(sfx.Samples.AsSpan(0, Math.Min(220, sfx.Samples.Length))) > 1e-3);

        WavData step = ReadWav(TargetPath("Audio/sfx_step_test.wav"));
        Assert.Equal(44100, step.SampleRate);
        Assert.Equal(16, step.BitsPerSample);
        Assert.InRange(step.Samples.Length / 44100.0, 0.095, 0.105);
        Assert.InRange(PeakDb(step.Samples), -14.15, -13.85);

        WavData ambient = ReadWav(TargetPath("Audio/ambient_test.wav"));
        Assert.Equal(44100, ambient.SampleRate);
        Assert.InRange(ambient.Samples.Length / 44100.0, 0.095, 0.105);
        Assert.InRange(PeakDb(ambient.Samples), -14.15, -13.85);
    }

    [Fact]
    public void IngestRejectsUnmappedFilesWithoutWritingOrRemovingInputs()
    {
        WriteManifest(("enemy_test", "Sprites/enemy_test.png"));
        string input = Path.Combine(Incoming, "mystery_sprite.png");
        WriteImageFromPpm(input, 2, 2, (_, _) => new Color(10, 10, 10));

        ProcessResult result = RunIngest();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("mystery_sprite.png", result.StandardError);
        Assert.Contains("manifest", result.StandardError, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(input));
        Assert.False(File.Exists(TargetPath("Sprites/enemy_test.png")));
    }

    [Fact]
    public void IngestRejectsAmbiguousAliasAndDirectFileForSameKey()
    {
        WriteManifest(("zone_camp_ground", "Sprites/zone_camp_ground.png"));
        WriteImageFromPpm(Path.Combine(Incoming, "tile_camp_ground.png"), 2, 2, (_, _) => new Color(10, 10, 10));
        WriteImageFromPpm(Path.Combine(Incoming, "zone_camp_ground.png"), 2, 2, (_, _) => new Color(20, 20, 20));

        ProcessResult result = RunIngest();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("Ambiguous", result.StandardError);
        Assert.Contains("zone_camp_ground", result.StandardError);
        Assert.Equal(2, Directory.GetFiles(Incoming, "*.png").Length);
        Assert.False(File.Exists(TargetPath("Sprites/zone_camp_ground.png")));
    }

    [Fact]
    public void IngestIsDeterministicAndIdempotentOnRerun()
    {
        WriteManifest(("enemy_test", "Sprites/enemy_test.png"));
        string input = Path.Combine(Incoming, "enemy_test.png");
        byte[] sourceBytes = WriteImageFromPpm(
            input,
            8,
            8,
            (x, y) => x < 4 ? new Color(255, 0, 255) : new Color(0x44, 0x61, 0x48));

        Assert.Equal(0, RunIngest().ExitCode);
        string target = TargetPath("Sprites/enemy_test.png");
        byte[] first = File.ReadAllBytes(target);

        File.WriteAllBytes(input, sourceBytes);
        Assert.Equal(0, RunIngest().ExitCode);
        Assert.Equal(first, File.ReadAllBytes(target));

        ProcessResult emptyRun = RunIngest();
        Assert.Equal(0, emptyRun.ExitCode);
        Assert.Contains("No incoming assets", emptyRun.StandardOutput);
        Assert.Equal(first, File.ReadAllBytes(target));
    }

    [Fact]
    public void ManifestGroundKeysStayAlignedWithZonesAndLegacyTileIsRemoved()
    {
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(_repoRoot, "src", "Vaelmoor", "Data", "Assets", "manifest.json")));
        using JsonDocument zones = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(_repoRoot, "src", "Vaelmoor", "Data", "Zones", "zones.json")));

        HashSet<string> manifestKeys = new(StringComparer.OrdinalIgnoreCase);

        foreach (JsonElement asset in manifest.RootElement.GetProperty("assets").EnumerateArray())
        {
            manifestKeys.Add(asset.GetProperty("key").GetString()!);
        }

        Assert.DoesNotContain("tile_swamp_ground", manifestKeys);

        HashSet<string> zoneGroundKeys = new(StringComparer.OrdinalIgnoreCase);
        JsonElement zoneArray = zones.RootElement.ValueKind == JsonValueKind.Array
            ? zones.RootElement
            : zones.RootElement.GetProperty("zones");

        foreach (JsonElement zone in zoneArray.EnumerateArray())
        {
            if (zone.TryGetProperty("groundTextureKey", out JsonElement groundKey))
            {
                zoneGroundKeys.Add(groundKey.GetString()!);
            }
        }

        Assert.NotEmpty(zoneGroundKeys);
        Assert.All(zoneGroundKeys, key => Assert.Contains(key, manifestKeys));
        Assert.Equal(
            zoneGroundKeys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase),
            manifestKeys.Where(key => key.EndsWith("_ground", StringComparison.OrdinalIgnoreCase))
                .OrderBy(key => key, StringComparer.OrdinalIgnoreCase));
    }

    private string Incoming => Path.Combine(_fixtureRoot, "src", "Vaelmoor", "Content", "Raw", "Incoming");

    private string TargetPath(string relativePath) =>
        Path.Combine(_fixtureRoot, "src", "Vaelmoor", "Content", "Raw", relativePath.Replace('/', Path.DirectorySeparatorChar));

    private void WriteManifest(params (string Key, string Path)[] entries)
    {
        StringBuilder builder = new();
        builder.AppendLine("{");
        builder.AppendLine("  \"assets\": [");

        for (int i = 0; i < entries.Length; i++)
        {
            builder.Append("    { \"key\": \"");
            builder.Append(entries[i].Key);
            builder.Append("\", \"path\": \"");
            builder.Append(entries[i].Path);
            builder.Append("\" }");
            builder.AppendLine(i == entries.Length - 1 ? string.Empty : ",");
        }

        builder.AppendLine("  ]");
        builder.AppendLine("}");

        string manifestDirectory = Path.Combine(_fixtureRoot, "src", "Vaelmoor", "Data", "Assets");
        Directory.CreateDirectory(manifestDirectory);
        File.WriteAllText(Path.Combine(manifestDirectory, "manifest.json"), builder.ToString());
    }

    private ProcessResult RunIngest()
    {
        ProcessStartInfo start = new()
        {
            FileName = "python3",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(_scriptPath);
        start.ArgumentList.Add("--repo-root");
        start.ArgumentList.Add(_fixtureRoot);

        using Process process = Process.Start(start)!;
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return new ProcessResult(process.ExitCode, stdout, stderr);
    }

    private static byte[] WriteImageFromPpm(string outputPath, int width, int height, Func<int, int, Color> pixel)
    {
        string ppmPath = outputPath + ".ppm";
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        using (FileStream stream = File.Create(ppmPath))
        {
            byte[] header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
            stream.Write(header);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Color color = pixel(x, y);
                    stream.WriteByte(color.R);
                    stream.WriteByte(color.G);
                    stream.WriteByte(color.B);
                }
            }
        }

        ProcessStartInfo start = new()
        {
            FileName = "ffmpeg",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in new[]
        {
            "-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-i", ppmPath,
            "-frames:v", "1", "-pix_fmt", "rgba", outputPath,
        })
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        File.Delete(ppmPath);
        Assert.True(process.ExitCode == 0, $"ffmpeg failed to create fixture '{outputPath}': {error}");
        return File.ReadAllBytes(outputPath);
    }

    private static void WritePcm16Wav(string path, int sampleRate, short[] samples)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using FileStream stream = File.Create(path);
        using BinaryWriter writer = new(stream, Encoding.ASCII, leaveOpen: true);
        int dataLength = samples.Length * 2;
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(sampleRate);
        writer.Write(sampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);
        foreach (short sample in samples)
        {
            writer.Write(sample);
        }
    }

    private static short[] WithSilence(short[] signal, int leadingSilence, int trailingSilence)
    {
        short[] result = new short[leadingSilence + signal.Length + trailingSilence];
        Array.Copy(signal, 0, result, leadingSilence, signal.Length);
        return result;
    }

    private static short[] ConstantAmplitude(int length, short amplitude)
    {
        short[] result = new short[length];

        for (int i = 0; i < length; i++)
        {
            result[i] = (short)((i & 1) == 0 ? amplitude : -amplitude);
        }

        return result;
    }

    private static WavData ReadWav(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(file, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(file, 8, 4));

        int format = 0;
        int channels = 0;
        int sampleRate = 0;
        int bitsPerSample = 0;
        int dataOffset = -1;
        int dataLength = 0;
        int offset = 12;

        while (offset + 8 <= file.Length)
        {
            string id = Encoding.ASCII.GetString(file, offset, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset + 4, 4));

            if (id == "fmt ")
            {
                format = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(offset + 8, 2));
                channels = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(offset + 10, 2));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset + 12, 4));
                bitsPerSample = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(offset + 22, 2));
            }
            else if (id == "data")
            {
                dataOffset = offset + 8;
                dataLength = size;
                break;
            }

            offset += 8 + size + (size & 1);
        }

        Assert.True(dataOffset >= 0 && bitsPerSample == 16);
        short[] samples = new short[dataLength / 2];

        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(dataOffset + (i * 2), 2));
        }

        return new WavData(format, channels, sampleRate, bitsPerSample, samples);
    }

    private static double PeakDb(short[] samples)
    {
        double peak = 0.0;

        foreach (short sample in samples)
        {
            peak = Math.Max(peak, Math.Abs(sample / 32768.0));
        }

        return 20.0 * Math.Log10(Math.Max(peak, 1e-9));
    }

    private static double Rms(ReadOnlySpan<short> samples)
    {
        double energy = 0.0;

        foreach (short sample in samples)
        {
            double value = sample / 32768.0;
            energy += value * value;
        }

        return Math.Sqrt(energy / Math.Max(1, samples.Length));
    }

    private static Color[] LoadPalette()
    {
        string[] lines = File.ReadAllLines(Path.Combine(FindRepoRoot(), "docs", "assets", "vaelmoor_palette.hex"));
        List<Color> palette = new();

        foreach (string line in lines)
        {
            string value = line.Trim();

            if (value.Length == 0)
            {
                continue;
            }

            palette.Add(new Color(
                Convert.ToByte(value[0..2], 16),
                Convert.ToByte(value[2..4], 16),
                Convert.ToByte(value[4..6], 16)));
        }

        return palette.ToArray();
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "tools", "art_pipeline", "ingest_assets.py")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root.");
    }

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed record WavData(int Format, int Channels, int SampleRate, int BitsPerSample, short[] Samples);
}
