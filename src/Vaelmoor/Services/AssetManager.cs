using System.Diagnostics;
using System.Text;
using System.Text.Json;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;

using NVorbis;

namespace Vaelmoor.Services;

/// <summary>Kind of raw asset that a manifest entry points at.</summary>
public enum AssetKind
{
    /// <summary>The extension is not a supported image or audio file.</summary>
    Unknown,

    /// <summary>PNG sprite or sprite sheet.</summary>
    Texture,

    /// <summary>WAV sound effect.</summary>
    SoundEffect,

    /// <summary>OGG streamed loop such as an ambient bed.</summary>
    Music,
}

/// <summary>One manifest mapping: a logical key and the raw file path under <c>Content/Raw/</c>.</summary>
public sealed class AssetEntry
{
    public AssetEntry(string key, string path, AssetKind kind)
    {
        Key = key ?? string.Empty;
        Path = path ?? string.Empty;
        Kind = kind;
    }

    /// <summary>Logical key as written in the manifest, for example <c>player_vanguard</c>.</summary>
    public string Key { get; }

    /// <summary>Raw file path relative to <c>Content/Raw/</c>, for example <c>Sprites/player_vanguard.png</c>.</summary>
    public string Path { get; }

    public AssetKind Kind { get; }
}

/// <summary>
/// Manifest of the raw art and audio pipeline, loaded from <c>Data/Assets/manifest.json</c>.
/// Keys are normalized by <see cref="NormalizeKey"/>, so the sprite keys of the game
/// (<c>player/vanguard</c>) and the flat manifest keys (<c>player_vanguard</c>) resolve to the same asset.
/// A missing file, bad JSON or broken entry is reported through the warning sink and skipped; loading never throws
/// because of user data (AGENTS.md fallback rule).
/// </summary>
public sealed class AssetManifest
{
    public const string ManifestFileName = "manifest.json";

    public const string AssetsFolderName = "Assets";

    public const string RawContentFolderName = "Raw";

    private const string TextureExtension = ".png";
    private const string SoundEffectExtension = ".wav";
    private const string MusicExtension = ".ogg";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, AssetEntry> _entries;

    private AssetManifest(Dictionary<string, AssetEntry> entries)
    {
        _entries = entries;
    }

    /// <summary>Manifest without any entry; every lookup misses, so the game falls back to greybox and silence.</summary>
    public static AssetManifest Empty { get; } = new(new Dictionary<string, AssetEntry>(StringComparer.OrdinalIgnoreCase));

    public int Count => _entries.Count;

    /// <summary>Every manifest entry, so validators and debug tools can walk the whole catalogue.</summary>
    public IReadOnlyCollection<AssetEntry> Entries => _entries.Values;

    /// <summary>Loads <c>{assetsDirectory}/manifest.json</c>, for example <c>Data/Assets</c>.</summary>
    public static AssetManifest LoadFromDirectory(string assetsDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetsDirectory);

        return Load(System.IO.Path.Combine(assetsDirectory, ManifestFileName), warningSink);
    }

    /// <summary>Loads a manifest file. A missing or broken file gives <see cref="Empty"/> with one warning.</summary>
    public static AssetManifest Load(string manifestPath, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);

        Action<string> warn = warningSink ?? DefaultWarningSink;

        if (!File.Exists(manifestPath))
        {
            warn($"Asset manifest not found: {manifestPath}");
            return Empty;
        }

        ManifestFileDto? file;

        try
        {
            string json = File.ReadAllText(manifestPath);
            file = JsonSerializer.Deserialize<ManifestFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Asset manifest has invalid JSON ({manifestPath}): {exception.Message}");
            return Empty;
        }
        catch (IOException exception)
        {
            warn($"Asset manifest could not be read ({manifestPath}): {exception.Message}");
            return Empty;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Asset manifest could not be read ({manifestPath}): {exception.Message}");
            return Empty;
        }

        if (file?.Assets is null)
        {
            warn(file is null
                ? $"Asset manifest is empty or null: {manifestPath}"
                : $"Asset manifest has no 'assets' array: {manifestPath}");

            return Empty;
        }

        Dictionary<string, AssetEntry> entries = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < file.Assets.Length; i++)
        {
            if (!TryCreateEntry(file.Assets[i], i, manifestPath, warn, out AssetEntry entry, out string normalizedKey))
            {
                continue;
            }

            if (!entries.TryAdd(normalizedKey, entry))
            {
                warn($"Skipping duplicate asset key '{entry.Key}' in {manifestPath}; the first entry wins.");
            }
        }

        return new AssetManifest(entries);
    }

    /// <summary>True when the manifest maps <paramref name="key"/> to an asset of a supported kind.</summary>
    public bool TryGet(string? key, out AssetEntry entry)
    {
        entry = null!;

        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        return _entries.TryGetValue(NormalizeKey(key), out entry!);
    }

    /// <summary>
    /// Resolves the full path of an asset. Returns <see langword="false"/> for an unknown key or when the raw file
    /// does not exist; <paramref name="path"/> still holds the expected path so callers can report it.
    /// </summary>
    public bool TryResolvePath(string rawContentDirectory, string? key, out string path)
    {
        if (string.IsNullOrWhiteSpace(rawContentDirectory))
        {
            throw new ArgumentException("The raw content directory is required.", nameof(rawContentDirectory));
        }

        path = string.Empty;

        if (!TryGet(key, out AssetEntry entry))
        {
            return false;
        }

        path = System.IO.Path.Combine(
            rawContentDirectory,
            entry.Path.Replace('/', System.IO.Path.DirectorySeparatorChar));

        return File.Exists(path);
    }

    /// <summary>
    /// Canonical form of a lookup key: trimmed, lower case, with <c>/</c> and <c>\</c> replaced by <c>_</c>.
    /// So <c>player/Vanguard</c> and <c>player_vanguard</c> are the same asset.
    /// </summary>
    public static string NormalizeKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return string.Empty;
        }

        return key.Trim()
            .Replace('/', '_')
            .Replace('\\', '_')
            .ToLowerInvariant();
    }

    /// <summary>Asset kind inferred from the file extension. Unknown extensions are skipped by the loader.</summary>
    public static AssetKind GetKind(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return AssetKind.Unknown;
        }

        string extension = System.IO.Path.GetExtension(path.Trim()).ToLowerInvariant();

        return extension switch
        {
            TextureExtension => AssetKind.Texture,
            SoundEffectExtension => AssetKind.SoundEffect,
            MusicExtension => AssetKind.Music,
            _ => AssetKind.Unknown,
        };
    }

    private static bool TryCreateEntry(
        AssetEntryDto? dto,
        int index,
        string manifestPath,
        Action<string> warn,
        out AssetEntry entry,
        out string normalizedKey)
    {
        entry = null!;
        normalizedKey = string.Empty;

        if (dto is null)
        {
            warn($"Skipping null asset entry at index {index} in {manifestPath}.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.Key))
        {
            warn($"Skipping asset entry at index {index} in {manifestPath}: missing 'key'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.Path))
        {
            warn($"Skipping asset '{dto.Key}' in {manifestPath}: missing 'path'.");
            return false;
        }

        string path = dto.Path.Trim();

        if (System.IO.Path.IsPathRooted(path) || path.Contains("..", StringComparison.Ordinal))
        {
            warn($"Skipping asset '{dto.Key}' in {manifestPath}: the path must stay inside the raw content folder.");
            return false;
        }

        AssetKind kind = GetKind(path);

        if (kind == AssetKind.Unknown)
        {
            warn($"Skipping asset '{dto.Key}' in {manifestPath}: unsupported file type '{path}'.");
            return false;
        }

        entry = new AssetEntry(dto.Key.Trim(), path, kind);
        normalizedKey = NormalizeKey(dto.Key);
        return true;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[AssetManifest] " + message);
    }

    private sealed class ManifestFileDto
    {
        public AssetEntryDto?[]? Assets { get; set; }
    }

    private sealed class AssetEntryDto
    {
        public string? Key { get; set; }

        public string? Path { get; set; }
    }
}

/// <summary>
/// Loads the raw asset files that <see cref="AssetManifest"/> maps, without MGCB compilation:
/// PNGs through <see cref="Texture2D.FromStream"/> (with a premultiplied-alpha fix for AI cutouts) and
/// WAVs through <see cref="SoundEffect.FromStream"/>. Loaded assets and missing keys are cached, so a lookup
/// costs one dictionary probe per frame. A missing file, a broken file or a headless context gives
/// <see langword="null"/> and one warning; it never crashes the game (AGENTS.md fallback rule).
/// </summary>
public sealed class AssetManager : IDisposable
{
    public const string ContentFolderName = "Content";

    private readonly AssetManifest _manifest;
    private readonly string _rawContentDirectory;
    private readonly GraphicsDevice? _graphicsDevice;
    private readonly Action<string> _warningSink;
    // A missing asset is cached as a null value too, so a lookup that already failed never touches the file system again.
    private readonly Dictionary<string, Texture2D?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SoundEffect?> _sounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _warnedKeys = new(StringComparer.OrdinalIgnoreCase);

    private bool _disposed;

    /// <summary>
    /// Creates the loader for one manifest. <paramref name="graphicsDevice"/> is optional so the service can run
    /// headless (tests, tooling) where every texture lookup simply misses.
    /// </summary>
    public AssetManager(
        AssetManifest manifest,
        string rawContentDirectory,
        GraphicsDevice? graphicsDevice = null,
        Action<string>? warningSink = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(rawContentDirectory);

        _manifest = manifest;
        _rawContentDirectory = rawContentDirectory;
        _graphicsDevice = graphicsDevice;
        _warningSink = warningSink ?? DefaultWarningSink;
    }

    public AssetManifest Manifest => _manifest;

    public string RawContentDirectory => _rawContentDirectory;

    /// <summary>True when no graphics device is available, so no texture can be loaded.</summary>
    public bool IsHeadless => _graphicsDevice is null;

    /// <summary>Number of textures that are loaded and cached.</summary>
    public int LoadedTextureCount => CountLoaded(_textures.Values);

    /// <summary>Number of sound effects that are loaded and cached.</summary>
    public int LoadedSoundCount => CountLoaded(_sounds.Values);

    /// <summary>Default raw folder shipped next to the executable: <c>Content/Raw</c>.</summary>
    public static string GetDefaultRawContentDirectory()
    {
        return Path.Combine(AppContext.BaseDirectory, ContentFolderName, AssetManifest.RawContentFolderName);
    }

    /// <summary>True when the manifest knows the key, whether or not the file exists.</summary>
    public bool Has(string? key)
    {
        return _manifest.TryGet(key, out _);
    }

    /// <summary>
    /// Returns the texture of <paramref name="key"/>, or <see langword="null"/> when the key is unknown, the file is
    /// missing or broken, the entry is not a PNG, or no graphics device is available. The texture is premultiplied
    /// once on load, so a cutout PNG with soft edges draws without dark fringes.
    /// </summary>
    public Texture2D? GetTexture(string? key)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        string cacheKey = AssetManifest.NormalizeKey(key);

        if (cacheKey.Length == 0)
        {
            return null;
        }

        if (_textures.TryGetValue(cacheKey, out Texture2D? cached))
        {
            return cached;
        }

        if (_graphicsDevice is null)
        {
            return WarnMissing(cacheKey, key, "no graphics device is available");
        }

        List<string> candidates = BuildTextureCandidates(cacheKey);
        string reason = "the manifest has no such asset";

        for (int i = 0; i < candidates.Count; i++)
        {
            string candidate = candidates[i];

            if (!_manifest.TryGet(candidate, out AssetEntry entry))
            {
                continue;
            }

            if (entry.Kind != AssetKind.Texture)
            {
                reason = $"'{entry.Path}' is not a PNG texture";
                continue;
            }

            if (!_manifest.TryResolvePath(_rawContentDirectory, candidate, out string path))
            {
                reason = $"the raw file is missing at '{path}'";
                continue;
            }

            try
            {
                using FileStream stream = File.OpenRead(path);
                Texture2D texture = Texture2D.FromStream(_graphicsDevice, stream);

                Color[] pixels = new Color[texture.Width * texture.Height];
                texture.GetData(pixels);
                PremultiplyAlpha(pixels);
                texture.SetData(pixels);

                _textures[cacheKey] = texture;
                return texture;
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or InvalidOperationException
                or ArgumentException
                or NotSupportedException)
            {
                reason = $"the raw file could not be read ({exception.Message})";
            }
        }

        return WarnMissing(cacheKey, key, reason);
    }

    /// <summary>
    /// Lookup order for textures: the exact key first, then for <c>_up</c>/<c>_side</c>/<c>_down</c> directional
    /// variants a silent fallback to <c>{base}_down</c> and finally the base sprite key (T10.5).
    /// </summary>
    private static List<string> BuildTextureCandidates(string cacheKey)
    {
        List<string> candidates = new(3) { cacheKey };
        string suffix;

        if (cacheKey.EndsWith("_down", StringComparison.Ordinal))
        {
            suffix = "_down";
        }
        else if (cacheKey.EndsWith("_up", StringComparison.Ordinal))
        {
            suffix = "_up";
        }
        else if (cacheKey.EndsWith("_side", StringComparison.Ordinal))
        {
            suffix = "_side";
        }
        else
        {
            return candidates;
        }

        string baseKey = cacheKey[..^suffix.Length];

        if (suffix != "_down")
        {
            candidates.Add(baseKey + "_down");
        }

        candidates.Add(baseKey);
        return candidates;
    }

    /// <summary>
    /// Returns the sound effect of <paramref name="key"/>, or <see langword="null"/> when the key is unknown, the
    /// file is missing or broken, or it is not audio. WAVs load directly; OGG loops are decoded in memory through
    /// NVorbis into PCM so the main menu and zone ambience play without an MGCB build (T10.3).
    /// </summary>
    public SoundEffect? GetSoundEffect(string? key)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        string cacheKey = AssetManifest.NormalizeKey(key);

        if (cacheKey.Length == 0)
        {
            return null;
        }

        if (_sounds.TryGetValue(cacheKey, out SoundEffect? cached))
        {
            return cached;
        }

        if (!_manifest.TryGet(key, out AssetEntry entry))
        {
            return WarnMissingSound(cacheKey, key, "the manifest has no such asset");
        }

        if (entry.Kind != AssetKind.SoundEffect && entry.Kind != AssetKind.Music)
        {
            return WarnMissingSound(cacheKey, key, $"'{entry.Path}' is not an audio asset");
        }

        if (!_manifest.TryResolvePath(_rawContentDirectory, key, out string path))
        {
            return WarnMissingSound(cacheKey, key, $"the raw file is missing at '{path}'");
        }

        try
        {
            if (entry.Kind == AssetKind.Music)
            {
                using MemoryStream wave = DecodeVorbisToWave(path);
                SoundEffect decoded = SoundEffect.FromStream(wave);
                _sounds[cacheKey] = decoded;
                return decoded;
            }

            using FileStream stream = File.OpenRead(path);
            SoundEffect sound = SoundEffect.FromStream(stream);

            _sounds[cacheKey] = sound;
            return sound;
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or NotSupportedException
            or InvalidDataException
            or NoAudioHardwareException)
        {
            return WarnMissingSound(cacheKey, key, $"the raw file could not be read ({exception.Message})");
        }
    }

    /// <summary>Decodes an Ogg Vorbis stream into a mono/stereo 16-bit PCM WAVE stream in memory (T10.3).</summary>
    private static MemoryStream DecodeVorbisToWave(string path)
    {
        using VorbisReader reader = new(path);
        int channels = Math.Max(1, reader.Channels);
        int sampleRate = Math.Max(1, reader.SampleRate);
        float[] buffer = new float[channels * 4096];
        MemoryStream wave = new();

        try
        {
            wave.Position = 44;
            using (BinaryWriter writer = new(wave, Encoding.UTF8, leaveOpen: true))
            {
                int read;

                while ((read = reader.ReadSamples(buffer, 0, buffer.Length)) > 0)
                {
                    for (int i = 0; i < read; i++)
                    {
                        float value = Math.Clamp(buffer[i], -1f, 1f);
                        writer.Write((short)Math.Round(value * 32767f));
                    }
                }

                long dataLength = wave.Position - 44;
                wave.Position = 0;
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write((int)(36 + dataLength));
                writer.Write(Encoding.ASCII.GetBytes("WAVE"));
                writer.Write(Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)channels);
                writer.Write(sampleRate);
                writer.Write(sampleRate * channels * 2);
                writer.Write((short)(channels * 2));
                writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write((int)dataLength);
            }

            wave.Position = 0;
            return wave;
        }
        catch
        {
            wave.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Premultiplies straight-alpha pixels in place. <see cref="Texture2D.FromStream"/> returns straight alpha, while
    /// the sprite batch blends premultiplied alpha; AI cutouts with soft edges show dark fringes without this step.
    /// </summary>
    public static void PremultiplyAlpha(Span<Color> pixels)
    {
        for (int i = 0; i < pixels.Length; i++)
        {
            Color pixel = pixels[i];

            if (pixel.A == 255)
            {
                continue;
            }

            pixels[i] = new Color(
                (byte)((pixel.R * pixel.A) / 255),
                (byte)((pixel.G * pixel.A) / 255),
                (byte)((pixel.B * pixel.A) / 255),
                pixel.A);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        foreach (Texture2D? texture in _textures.Values)
        {
            texture?.Dispose();
        }

        foreach (SoundEffect? sound in _sounds.Values)
        {
            sound?.Dispose();
        }

        _textures.Clear();
        _sounds.Clear();
    }

    private Texture2D? WarnMissing(string cacheKey, string? key, string reason)
    {
        if (_warnedKeys.Add(cacheKey))
        {
            _warningSink($"Asset '{key}' has no texture: {reason}. Drawing a greybox instead.");
        }

        _textures[cacheKey] = null;
        return null;
    }

    private SoundEffect? WarnMissingSound(string cacheKey, string? key, string reason)
    {
        if (_warnedKeys.Add(cacheKey))
        {
            _warningSink($"Asset '{key}' has no sound: {reason}. Playing silence instead.");
        }

        _sounds[cacheKey] = null;
        return null;
    }

    /// <summary>Counts cached assets that loaded; cached misses are null and do not count.</summary>
    private static int CountLoaded<T>(Dictionary<string, T?>.ValueCollection values)
        where T : class
    {
        int count = 0;

        foreach (T? value in values)
        {
            if (value is not null)
            {
                count++;
            }
        }

        return count;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[AssetManager] " + message);
    }
}
