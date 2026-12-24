using System.Diagnostics;
using System.Security.Cryptography;

using Microsoft.Xna.Framework;

using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.Tests.Services;

using Xunit;

namespace Vaelmoor.Tests;

public sealed class CharacterSilhouetteTests : IDisposable
{
    // Art QA gates for Phase 12 (T12.3). Thresholds are chosen below the measured
    // shipped minimums with a safety margin so small palette/lighting tweaks do not
    // break the suite, while real regressions (identical presets, hidden gender cues,
    // unreadable 64px silhouettes) still fail loudly.

    /// <summary>Minimum changed pixels between any two presets at full 128px resolution.</summary>
    private const int MinimumPresetPixelDifference = 500;

    /// <summary>Minimum changed silhouette-mask pixels between presets (blocks palette-only swaps).</summary>
    private const int MinimumPresetMaskDifference = 3;

    /// <summary>Minimum L1 distance between normalized palette-use histograms for two presets.</summary>
    private const double MinimumPresetPaletteDistance = 0.20;

    /// <summary>Side-profile symmetric-difference / union fraction required between male and female.</summary>
    private const double MinimumSideNonOverlapFraction = 0.08;

    /// <summary>Minimum 64x64 silhouette-mask difference fraction between male and female presets.</summary>
    private const double MinimumDownscaledGenderDifference = 0.06;

    /// <summary>At least one class pair must reach this 64x64 silhouette difference for every preset.</summary>
    private const double MinimumDownscaledClassDifference = 0.08;

    /// <summary>Minimum skin-tone pixels in the face opening (down/side) to prove headgear does not erase the face.</summary>
    private const int MinimumFaceSkinPixels = 20;

    /// <summary>Minimum distinct opaque colours in the head band so eyes/hair/headgear detail is present.</summary>
    private const int MinimumHeadColors = 6;

    /// <summary>Minimum opaque pixels in the head band (x 36..92, y 14..50).</summary>
    private const int MinimumHeadOpaquePixels = 400;

    /// <summary>Minimum hair-accent pixels expected in visible head regions.</summary>
    private const int MinimumHairPixels = 8;

    /// <summary>Minimum beard pixels expected on male faces (down/side).</summary>
    private const int MinimumBeardPixels = 3;

    private static readonly string[] _classes = { "vanguard", "stalker", "witchhunter" };
    private static readonly string[] _directions = { "down", "up", "side" };
    private static readonly string _spriteDirectory = Path.Combine(AssetManager.GetDefaultRawContentDirectory(), "Sprites");

    // Skin tones used by the generator's eight appearance presets (variant_skins).
    private static readonly Color[] _skinTones =
    {
        new(0xC2, 0xA1, 0x82),
        new(0x93, 0x75, 0x5C),
        new(0xB7, 0xAA, 0x8C),
        new(0x83, 0x78, 0x68),
    };

    private static readonly Color _beardColor = new(0x3E, 0x36, 0x2E); // generator ASH_DARK beard/jaw shading

    // Hair colours per class and preset (1..8), matching generate_assets.py profile_palettes.
    private static readonly Dictionary<string, Color[]> _presetHairColors = new(StringComparer.Ordinal)
    {
        ["vanguard"] = new[]
        {
            new Color(0x63, 0x5A, 0x4E), new Color(0x9C, 0x93, 0x82),
            new Color(0x3B, 0x31, 0x28), new Color(0x3E, 0x36, 0x2E),
            new Color(0x5C, 0x4A, 0x38), new Color(0x63, 0x5A, 0x4E),
            new Color(0xCF, 0xC6, 0xB4), new Color(0x3B, 0x31, 0x28),
        },
        ["stalker"] = new[]
        {
            new Color(0x3E, 0x36, 0x2E), new Color(0x9C, 0x93, 0x82),
            new Color(0x63, 0x5A, 0x4E), new Color(0xCF, 0xC6, 0xB4),
            new Color(0x3E, 0x36, 0x2E), new Color(0x5C, 0x4A, 0x38),
            new Color(0x63, 0x5A, 0x4E), new Color(0x3B, 0x31, 0x28),
        },
        ["witchhunter"] = new[]
        {
            new Color(0x3E, 0x36, 0x2E), new Color(0x9C, 0x93, 0x82),
            new Color(0x63, 0x5A, 0x4E), new Color(0x5C, 0x4A, 0x38),
            new Color(0x3E, 0x36, 0x2E), new Color(0xCF, 0xC6, 0xB4),
            new Color(0x63, 0x5A, 0x4E), new Color(0x3B, 0x31, 0x28),
        },
    };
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
            Color[] pixels = PngMapReader.Read(Path.Combine(_spriteDirectory, key + ".png"), out int width, out int height);
            Assert.Equal(PlayerSpriteSheetRules.SheetWidth, width);
            Assert.Equal(PlayerSpriteSheetRules.FrameSize, height);

            for (int frame = 0; frame < PlayerSpriteSheetRules.FrameCount; frame++)
            {
                int cellLeft = frame * PlayerSpriteSheetRules.FrameSize;
                int top = int.MaxValue;
                int bottom = -1;
                long sumX = 0;
                int opaque = 0;

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < PlayerSpriteSheetRules.FrameSize; x++)
                    {
                        Color pixel = pixels[(y * width) + cellLeft + x];

                        if (pixel.A == 0)
                        {
                            continue;
                        }

                        Assert.True(pixel.A == 255, $"Sprite '{key}' frame {frame} contains non-binary alpha {pixel.A}.");
                        double distance = AssetIntegrityTests.NearestPaletteDistance(pixel);
                        Assert.True(
                            distance <= AssetIntegrityTests.MaxPaletteDistance,
                            $"Sprite '{key}' frame {frame} contains off-palette pixel ({pixel.R},{pixel.G},{pixel.B}) at distance {distance:F1}.");
                        top = Math.Min(top, y);
                        bottom = Math.Max(bottom, y);
                        sumX += x;
                        opaque++;
                    }
                }

                Assert.True(opaque > 0, $"Sprite '{key}' frame {frame} is fully transparent.");
                Assert.InRange(bottom - top + 1, 84, 96);
                Assert.InRange(bottom, 104, 112);
                Assert.InRange((double)sumX / opaque, 58.0, 70.0);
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
                int union = MaskUnion(male, female);
                double nonOverlap = union == 0 ? 0.0 : maskDifference / (double)union;
                Assert.True(
                    nonOverlap >= MinimumSideNonOverlapFraction,
                    $"{maleKey}/{femaleKey} side silhouettes only differ on {nonOverlap:P1} of their union; expected >= {MinimumSideNonOverlapFraction:P0}.");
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

    [Fact]
    public void PresetsArePairwiseDistinctInPixelsSilhouetteAndPaletteUsage()
    {
        foreach (string characterClass in _classes)
        {
            foreach (string gender in new[] { "male", "female" })
            {
                foreach (string direction in _directions)
                {
                    SpriteMetrics[] sprites = new SpriteMetrics[8];
                    bool[][] masks = new bool[8][];
                    double[][] palettes = new double[8][];

                    for (int preset = 0; preset < 8; preset++)
                    {
                        string key = $"player_{characterClass}_{gender}_{preset + 1}_{direction}";
                        sprites[preset] = Load(key);
                        masks[preset] = BuildMask(sprites[preset]);
                        palettes[preset] = BuildPaletteHistogram(sprites[preset]);
                    }

                    for (int first = 0; first < 8; first++)
                    {
                        for (int second = first + 1; second < 8; second++)
                        {
                            string label = $"{characterClass}/{gender}/{direction} presets {first + 1} and {second + 1}";
                            int pixelDifference = PixelDifference(sprites[first], sprites[second]);
                            int maskDifference = MaskDifference(masks[first], masks[second]);
                            double paletteDistance = PaletteDistance(palettes[first], palettes[second]);

                            Assert.True(
                                pixelDifference >= MinimumPresetPixelDifference,
                                $"{label} differ by only {pixelDifference} pixels; expected >= {MinimumPresetPixelDifference}.");
                            Assert.True(
                                maskDifference >= MinimumPresetMaskDifference,
                                $"{label} are a palette-only swap: silhouette masks differ by only {maskDifference} pixels; expected >= {MinimumPresetMaskDifference}.");
                            Assert.True(
                                paletteDistance >= MinimumPresetPaletteDistance,
                                $"{label} reuse almost the same palette usage (L1 distance {paletteDistance:F3}; expected >= {MinimumPresetPaletteDistance:F2}).");
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void HeadFaceHairAndBeardDetailsReadUnderEveryHeadgearVariant()
    {
        foreach (string characterClass in _classes)
        {
            Color[] hairColors = _presetHairColors[characterClass];

            foreach (string gender in new[] { "male", "female" })
            {
                foreach (string direction in _directions)
                {
                    for (int preset = 0; preset < 8; preset++)
                    {
                        string key = $"player_{characterClass}_{gender}_{preset + 1}_{direction}";
                        SpriteMetrics sprite = Load(key);

                        int headOpaque = 0;
                        HashSet<Color> distinct = new();

                        for (int y = 14; y <= 50; y++)
                        {
                            for (int x = 36; x <= 92; x++)
                            {
                                Color pixel = sprite.Pixels[(y * sprite.Width) + x];

                                if (pixel.A == 0)
                                {
                                    continue;
                                }

                                headOpaque++;
                                distinct.Add(pixel);
                            }
                        }

                        Assert.True(headOpaque >= MinimumHeadOpaquePixels, $"{key} has only {headOpaque} opaque pixels in the head band.");
                        Assert.True(
                            distinct.Count >= MinimumHeadColors,
                            $"{key} head has only {distinct.Count} distinct colours; expected >= {MinimumHeadColors} for face/hair/headgear detail.");

                        Color hairColor = hairColors[preset];
                        int hairPixels = CountColor(sprite, hairColor, 36, 14, 92, 50);

                        // Hair accents are expected from the front/back on both genders and on
                        // female side profiles (where long hair reads outside the hood/hat/helm).
                        if (direction != "side" || gender == "female")
                        {
                            Assert.True(
                                hairPixels >= MinimumHairPixels,
                                $"{key} shows only {hairPixels} pixels of preset hair colour; headgear must not hide all hair cues.");
                        }

                        if (direction != "up")
                        {
                            int skinPixels = CountPaletteColors(sprite, _skinTones, 48, 28, 80, 52);
                            Assert.True(
                                skinPixels >= MinimumFaceSkinPixels,
                                $"{key} exposes only {skinPixels} face/skin pixels under its headgear; expected >= {MinimumFaceSkinPixels}.");
                        }

                        if (gender == "male" && direction != "up")
                        {
                            int beardPixels = CountColor(sprite, _beardColor, 50, 41, 78, 50);
                            Assert.True(
                                beardPixels >= MinimumBeardPixels,
                                $"{key} shows only {beardPixels} jaw/beard pixels; expected >= {MinimumBeardPixels} on male sprites.");
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void Downscaled64pxSilhouettesPreserveGenderAndClassReadability()
    {
        foreach (string direction in _directions)
        {
            foreach (string characterClass in _classes)
            {
                for (int preset = 1; preset <= 8; preset++)
                {
                    string maleKey = $"player_{characterClass}_male_{preset}_{direction}";
                    string femaleKey = $"player_{characterClass}_female_{preset}_{direction}";
                    bool[] male = DownscaleMask(Load(maleKey));
                    bool[] female = DownscaleMask(Load(femaleKey));
                    double genderDifference = MaskJaccardDistance(male, female);

                    Assert.True(
                        genderDifference >= MinimumDownscaledGenderDifference,
                        $"{maleKey}/{femaleKey} differ on only {genderDifference:P1} of the 64x64 silhouette; expected >= {MinimumDownscaledGenderDifference:P0}.");
                }
            }

            foreach (string gender in new[] { "male", "female" })
            {
                for (int preset = 1; preset <= 8; preset++)
                {
                    bool[][] classMasks = new bool[3][];

                    for (int index = 0; index < _classes.Length; index++)
                    {
                        classMasks[index] = DownscaleMask(Load($"player_{_classes[index]}_{gender}_{preset}_{direction}"));
                    }

                    double bestPairDifference = 0.0;

                    for (int first = 0; first < classMasks.Length; first++)
                    {
                        for (int second = first + 1; second < classMasks.Length; second++)
                        {
                            bestPairDifference = Math.Max(bestPairDifference, MaskJaccardDistance(classMasks[first], classMasks[second]));
                        }
                    }

                    Assert.True(
                        bestPairDifference >= MinimumDownscaledClassDifference,
                        $"Class silhouettes for {gender}/preset {preset}/{direction} are too similar at 64px (best pair differs by {bestPairDifference:P1}; expected >= {MinimumDownscaledClassDifference:P0}).");
                }
            }
        }
    }

    [Fact]
    public void ContactSheetMatchesGeneratorAndIsSafeToReview()
    {
        string repositoryRoot = FindRepositoryRoot();
        string script = Path.Combine(repositoryRoot, "tools", "art_pipeline", "generate_character_contact_sheet.py");
        string shippedPath = Path.Combine(repositoryRoot, "docs", "assets", "review", "phase12_character_presets.png");
        string generatedPath = Path.Combine(_temporaryDirectory, "phase12_character_presets.png");

        Assert.True(File.Exists(shippedPath), $"Review contact sheet is missing at '{shippedPath}'.");
        RunPythonScript(script, "--output", generatedPath);

        Color[] generatedPixels = PngMapReader.Read(generatedPath, out int generatedWidth, out int generatedHeight);
        Color[] shippedPixels = PngMapReader.Read(shippedPath, out int shippedWidth, out int shippedHeight);

        Assert.Equal(generatedWidth, shippedWidth);
        Assert.Equal(generatedHeight, shippedHeight);
        Assert.Equal(generatedPixels.Length, shippedPixels.Length);

        for (int i = 0; i < generatedPixels.Length; i++)
        {
            Assert.Equal(generatedPixels[i].R, shippedPixels[i].R);
            Assert.Equal(generatedPixels[i].G, shippedPixels[i].G);
            Assert.Equal(generatedPixels[i].B, shippedPixels[i].B);
            Assert.Equal(generatedPixels[i].A, shippedPixels[i].A);
        }

        PngMapReader.Read(shippedPath, out int width, out int height);
        Assert.True(width >= 2500 && height >= 1200, $"Contact sheet is only {width}x{height}; expected the full Phase 12 review grid.");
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
        return MaskDifference(BuildMask(first), BuildMask(second));
    }

    private static int MaskDifference(bool[] first, bool[] second)
    {
        int difference = 0;

        for (int i = 0; i < first.Length; i++)
        {
            if (first[i] != second[i])
            {
                difference++;
            }
        }

        return difference;
    }

    private static int MaskUnion(SpriteMetrics first, SpriteMetrics second)
    {
        int union = 0;

        for (int i = 0; i < first.Pixels.Length; i++)
        {
            if (first.Pixels[i].A != 0 || second.Pixels[i].A != 0)
            {
                union++;
            }
        }

        return union;
    }

    private static bool[] BuildMask(SpriteMetrics sprite)
    {
        bool[] mask = new bool[sprite.Pixels.Length];

        for (int i = 0; i < mask.Length; i++)
        {
            mask[i] = sprite.Pixels[i].A != 0;
        }

        return mask;
    }

    private static bool[] DownscaleMask(SpriteMetrics sprite)
    {
        const int size = 64;
        bool[] mask = new bool[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int sourceX = x * 2;
                int sourceY = y * 2;
                mask[(y * size) + x] = sprite.IsOpaque(sourceX, sourceY)
                    || sprite.IsOpaque(sourceX + 1, sourceY)
                    || sprite.IsOpaque(sourceX, sourceY + 1)
                    || sprite.IsOpaque(sourceX + 1, sourceY + 1);
            }
        }

        return mask;
    }

    private static double MaskJaccardDistance(bool[] first, bool[] second)
    {
        int difference = 0;
        int union = 0;

        for (int i = 0; i < first.Length; i++)
        {
            if (first[i] || second[i])
            {
                union++;
            }

            if (first[i] != second[i])
            {
                difference++;
            }
        }

        return union == 0 ? 0.0 : difference / (double)union;
    }

    private static int PixelDifference(SpriteMetrics first, SpriteMetrics second)
    {
        int difference = 0;

        for (int i = 0; i < first.Pixels.Length; i++)
        {
            if (first.Pixels[i] != second.Pixels[i])
            {
                difference++;
            }
        }

        return difference;
    }

    private static double[] BuildPaletteHistogram(SpriteMetrics sprite)
    {
        double[] counts = new double[AssetIntegrityTests._vaelmoorPalette.Length];
        int total = 0;

        for (int i = 0; i < sprite.Pixels.Length; i++)
        {
            Color pixel = sprite.Pixels[i];

            if (pixel.A == 0)
            {
                continue;
            }

            counts[NearestPaletteIndex(pixel)]++;
            total++;
        }

        if (total > 0)
        {
            for (int i = 0; i < counts.Length; i++)
            {
                counts[i] /= total;
            }
        }

        return counts;
    }

    private static double PaletteDistance(double[] first, double[] second)
    {
        double distance = 0.0;

        for (int i = 0; i < first.Length; i++)
        {
            distance += Math.Abs(first[i] - second[i]);
        }

        return distance;
    }

    private static int NearestPaletteIndex(Color pixel)
    {
        int bestIndex = 0;
        int bestSquared = int.MaxValue;
        Color[] palette = AssetIntegrityTests._vaelmoorPalette;

        for (int i = 0; i < palette.Length; i++)
        {
            int dr = pixel.R - palette[i].R;
            int dg = pixel.G - palette[i].G;
            int db = pixel.B - palette[i].B;
            int squared = (dr * dr) + (dg * dg) + (db * db);

            if (squared < bestSquared)
            {
                bestSquared = squared;
                bestIndex = i;
            }
        }

        return bestIndex;
    }

    private static int CountColor(SpriteMetrics sprite, Color color, int x0, int y0, int x1, int y1)
    {
        int count = 0;

        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                Color pixel = sprite.Pixels[(y * sprite.Width) + x];

                if (pixel.A != 0 && pixel == color)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static int CountPaletteColors(SpriteMetrics sprite, Color[] colors, int x0, int y0, int x1, int y1)
    {
        int count = 0;

        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                Color pixel = sprite.Pixels[(y * sprite.Width) + x];

                if (pixel.A == 0)
                {
                    continue;
                }

                for (int i = 0; i < colors.Length; i++)
                {
                    if (pixel == colors[i])
                    {
                        count++;
                        break;
                    }
                }
            }
        }

        return count;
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

        Assert.True(
            process.WaitForExit(180_000),
            $"Python script timed out.\n{standardOutput}\n{standardError}");
        Assert.True(
            process.ExitCode == 0,
            $"Python script exited with code {process.ExitCode}.\n{standardOutput}\n{standardError}");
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
