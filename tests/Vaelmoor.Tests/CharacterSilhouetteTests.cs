using System.Diagnostics;
using System.Security.Cryptography;

using Microsoft.Xna.Framework;

using Vaelmoor.Services;
using Vaelmoor.Tests.Services;

using Xunit;

namespace Vaelmoor.Tests;

public sealed class CharacterSilhouetteTests : IDisposable
{
    private static readonly string[] _classes = { "vanguard", "stalker", "witchhunter" };
    private static readonly string[] _directions = { "down", "up", "side" };
    private static readonly string _spriteDirectory = Path.Combine(AssetManager.GetDefaultRawContentDirectory(), "Sprites");
    private readonly string _temporaryDirectory = Path.Combine(
        Path.GetTempPath(),
        "vaelmoor-silhouette-tests-" + Guid.NewGuid().ToString("N"));

    public CharacterSilhouetteTests()
    {
        Directory.CreateDirectory(_temporaryDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_temporaryDirectory))
        {
            Directory.Delete(_temporaryDirectory, recursive: true);
        }
    }

    [Fact]
    public void EveryPlayerSpriteKeepsDimensionsPaletteAlphaCenteringAndFootAnchor()
    {
        List<string> keys = BuildExpectedPlayerKeys();

        Assert.Equal(204, keys.Count);

        foreach (string key in keys)
        {
            SpriteMetrics metrics = Load(key);
            Assert.Equal(128, metrics.Width);
            Assert.Equal(128, metrics.Height);
            Assert.True(metrics.OpaqueCount > 0, $"Sprite '{key}' is fully transparent.");
            Assert.InRange(metrics.HeightPixels, 84, 96);
            Assert.InRange(metrics.Bottom, 104, 112);
            Assert.InRange(metrics.CentroidX, 58.0, 70.0);

            for (int i = 0; i < metrics.Pixels.Length; i++)
            {
                Color pixel = metrics.Pixels[i];

                if (pixel.A == 0)
                {
                    continue;
                }

                Assert.True(pixel.A == 255, $"Sprite '{key}' contains non-binary alpha {pixel.A}.");
                double distance = AssetIntegrityTests.NearestPaletteDistance(pixel);
                Assert.True(
                    distance <= AssetIntegrityTests.MaxPaletteDistance,
                    $"Sprite '{key}' contains off-palette pixel ({pixel.R},{pixel.G},{pixel.B}) at distance {distance:F1}.");
            }
        }
    }

    [Theory]
    [InlineData("vanguard", "down")]
    [InlineData("vanguard", "up")]
    [InlineData("vanguard", "side")]
    [InlineData("stalker", "down")]
    [InlineData("stalker", "up")]
    [InlineData("stalker", "side")]
    [InlineData("witchhunter", "down")]
    [InlineData("witchhunter", "up")]
    [InlineData("witchhunter", "side")]
    public void MaleAndFemaleSilhouettesDifferWithIdenticalFootAnchor(string characterClass, string direction)
    {
        for (int variant = 1; variant <= 8; variant++)
        {
            string maleKey = $"player_{characterClass}_male_{variant}_{direction}";
            string femaleKey = $"player_{characterClass}_female_{variant}_{direction}";
            SpriteMetrics male = Load(maleKey);
            SpriteMetrics female = Load(femaleKey);

            Assert.Equal(male.Bottom, female.Bottom);
            Assert.InRange(male.Bottom, 104, 112);
            Assert.InRange(Math.Abs(male.HeightPixels - female.HeightPixels), 0, 2);

            int maskDifference = MaskDifference(male, female);
            Assert.True(
                maskDifference >= 300,
                $"{maleKey}/{femaleKey} silhouettes differ by only {maskDifference} mask pixels.");

            if (direction == "side")
            {
                continue;
            }

            (int Left, int Right) shoulderMale = CenterRun(male, 0.30);
            (int Left, int Right) shoulderFemale = CenterRun(female, 0.30);
            (int Left, int Right) waistMale = CenterRun(male, 0.55);
            (int Left, int Right) waistFemale = CenterRun(female, 0.55);
            (int Left, int Right) hipMale = CenterRun(male, 0.82);
            (int Left, int Right) hipFemale = CenterRun(female, 0.82);

            int maleShoulderWidth = shoulderMale.Right - shoulderMale.Left + 1;
            int femaleShoulderWidth = shoulderFemale.Right - shoulderFemale.Left + 1;
            int maleWaistWidth = waistMale.Right - waistMale.Left + 1;
            int femaleWaistWidth = waistFemale.Right - waistFemale.Left + 1;
            int femaleTaper = hipFemale.Right - waistFemale.Right;
            int maleTaper = hipMale.Right - waistMale.Right;

            Assert.True(
                maleShoulderWidth - femaleShoulderWidth >= 10,
                $"{maleKey}/{femaleKey} shoulder width gap is {maleShoulderWidth - femaleShoulderWidth} px; expected >= 10.");
            Assert.True(
                maleWaistWidth - femaleWaistWidth >= 10,
                $"{maleKey}/{femaleKey} waist width gap is {maleWaistWidth - femaleWaistWidth} px; expected >= 10.");
            Assert.True(
                femaleTaper >= 4,
                $"{femaleKey} does not flare from waist to hip (right taper {femaleTaper} px).");
            Assert.True(
                maleTaper <= 0,
                $"{maleKey} has a feminine waist-to-hip flare (right taper {maleTaper} px).");
            Assert.True(
                femaleTaper - maleTaper >= 6,
                $"{maleKey}/{femaleKey} waist-to-hip taper gap is {femaleTaper - maleTaper} px; expected >= 6.");
        }
    }

    [Fact]
    public void GeneratorRegenerationIsDeterministicIdempotentAndMatchesShippedSprites()
    {
        string repositoryRoot = FindRepositoryRoot();
        string generator = Path.Combine(repositoryRoot, "tools", "art_pipeline", "generate_assets.py");

        RunGenerator(generator, _temporaryDirectory);
        Dictionary<string, string> firstHashes = HashPlayerSprites(_temporaryDirectory);
        Dictionary<string, string> shippedHashes = HashPlayerSprites(_spriteDirectory);

        Assert.Equal(204, firstHashes.Count);
        Assert.Equal(shippedHashes.Keys.OrderBy(key => key, StringComparer.Ordinal), firstHashes.Keys.OrderBy(key => key, StringComparer.Ordinal));

        foreach ((string key, string hash) in firstHashes)
        {
            Assert.True(shippedHashes.TryGetValue(key, out string? shipped));
            Assert.Equal(shipped, hash);
        }

        RunGenerator(generator, _temporaryDirectory);
        Dictionary<string, string> secondHashes = HashPlayerSprites(_temporaryDirectory);

        Assert.Equal(firstHashes.Count, secondHashes.Count);

        foreach ((string key, string hash) in firstHashes)
        {
            Assert.True(secondHashes.TryGetValue(key, out string? second));
            Assert.Equal(hash, second);
        }
    }

    private static List<string> BuildExpectedPlayerKeys()
    {
        List<string> keys = new();

        foreach (string characterClass in _classes)
        {
            keys.Add($"player_{characterClass}");
            keys.Add($"player_{characterClass}_down");
            keys.Add($"player_{characterClass}_up");
            keys.Add($"player_{characterClass}_side");

            foreach (string gender in new[] { "male", "female" })
            {
                for (int variant = 1; variant <= 8; variant++)
                {
                    keys.Add($"player_{characterClass}_{gender}_{variant}");

                    foreach (string direction in _directions)
                    {
                        keys.Add($"player_{characterClass}_{gender}_{variant}_{direction}");
                    }
                }
            }
        }

        return keys;
    }

    private static SpriteMetrics Load(string key)
    {
        return SpriteMetrics.Create(Path.Combine(_spriteDirectory, key + ".png"));
    }

    private static int MaskDifference(SpriteMetrics first, SpriteMetrics second)
    {
        int difference = 0;

        for (int i = 0; i < first.Pixels.Length; i++)
        {
            if ((first.Pixels[i].A != 0) != (second.Pixels[i].A != 0))
            {
                difference++;
            }
        }

        return difference;
    }

    private static (int Left, int Right) CenterRun(SpriteMetrics sprite, double fraction)
    {
        int y = sprite.Top + (int)((sprite.HeightPixels - 1) * fraction);
        Assert.InRange(y, 0, sprite.Height - 1);
        int center = Math.Min(64, sprite.Width - 1);
        int seed = -1;

        for (int distance = 0; distance < sprite.Width && seed < 0; distance++)
        {
            int left = center - distance;
            int right = center + distance;

            if (left >= 0 && sprite.IsOpaque(left, y))
            {
                seed = left;
            }
            else if (right < sprite.Width && sprite.IsOpaque(right, y))
            {
                seed = right;
            }
        }

        Assert.True(seed >= 0, $"Row y={y} has no opaque pixels near x=64.");

        int start = seed;
        int end = seed;

        while (start > 0 && sprite.IsOpaque(start - 1, y))
        {
            start--;
        }

        while (end < sprite.Width - 1 && sprite.IsOpaque(end + 1, y))
        {
            end++;
        }

        return (start, end);
    }

    private static void RunGenerator(string generator, string outputDirectory)
    {
        ProcessStartInfo start = new()
        {
            FileName = "python3",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        start.ArgumentList.Add(generator);
        start.ArgumentList.Add("--skip-audio");
        start.ArgumentList.Add("--sprites-dir");
        start.ArgumentList.Add(outputDirectory);

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start python3.");
        string standardOutput = process.StandardOutput.ReadToEnd();
        string standardError = process.StandardError.ReadToEnd();

        Assert.True(
            process.WaitForExit(180_000),
            $"Generator timed out.\n{standardOutput}\n{standardError}");
        Assert.True(
            process.ExitCode == 0,
            $"Generator exited with code {process.ExitCode}.\n{standardOutput}\n{standardError}");
    }

    private static Dictionary<string, string> HashPlayerSprites(string directory)
    {
        Dictionary<string, string> hashes = new(StringComparer.Ordinal);

        foreach (string path in Directory.GetFiles(directory, "player_*.png"))
        {
            string key = Path.GetFileNameWithoutExtension(path);
            Color[] pixels = PngMapReader.Read(path, out int width, out int height);
            byte[] raw = new byte[pixels.Length * 4];

            for (int i = 0; i < pixels.Length; i++)
            {
                raw[(i * 4) + 0] = pixels[i].R;
                raw[(i * 4) + 1] = pixels[i].G;
                raw[(i * 4) + 2] = pixels[i].B;
                raw[(i * 4) + 3] = pixels[i].A;
            }

            hashes[key] = Convert.ToHexString(SHA256.HashData(raw));
        }

        return hashes;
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

    private sealed record SpriteMetrics(
        Color[] Pixels,
        int Width,
        int Height,
        int Left,
        int Right,
        int Top,
        int Bottom,
        int OpaqueCount,
        double CentroidX)
    {
        public int HeightPixels => Bottom - Top + 1;

        public static SpriteMetrics Create(string path)
        {
            Color[] pixels = PngMapReader.Read(path, out int width, out int height);
            int left = width;
            int right = -1;
            int top = int.MaxValue;
            int bottom = -1;
            long sumX = 0;
            int count = 0;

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

            return new SpriteMetrics(
                pixels,
                width,
                height,
                left,
                right,
                top,
                bottom,
                count,
                count == 0 ? 0.0 : (double)sumX / count);
        }

        public bool IsOpaque(int x, int y)
        {
            return Pixels[(y * Width) + x].A != 0;
        }
    }
}
