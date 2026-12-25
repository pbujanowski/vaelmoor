namespace Vaelmoor.Components;

/// <summary>
/// Safety and lighting character of a zone, loaded from <c>Data/Zones/zones.json</c>.
/// A <see cref="Safe"/> zone never spawns enemies (the camp hub); a <see cref="Dark"/> zone
/// feeds the later Dread and lantern rules (T3.4).
/// </summary>
public enum ZoneKind
{
    /// <summary>Camp or hub: no enemy spawns and no Dread pressure.</summary>
    Safe,

    /// <summary>Hostile wilderness that can spawn enemies and drains light.</summary>
    Dark,
}

/// <summary>
/// Identity and presentation data of the zone the player is in. Pure data: the zone loader fills it
/// from the zone definition, and later systems read <see cref="Kind"/> and <see cref="BiomeTags"/>
/// for spawns, Dread and ambient audio.
/// </summary>
public struct ZoneComponent
{
    /// <summary>Zone id from the data file, for example <c>CursedWoods</c>.</summary>
    public string ZoneId;

    /// <summary>Safety and lighting character of the zone.</summary>
    public ZoneKind Kind;

    /// <summary>Texture key of the walkable ground tile.</summary>
    public string GroundTextureKey;

    /// <summary>Texture key of the solid wall tile.</summary>
    public string WallTextureKey;

    /// <summary>Audio key of the ambient loop played while the zone is active.</summary>
    public string AmbientAudioKey;

    /// <summary>Biomes of this zone; enemy spawns must share at least one tag.</summary>
    public string[] BiomeTags;

    /// <summary>Screen-space darkness strength of the zone in the <c>0..1</c> range; <c>0</c> is fully lit (T6.5).</summary>
    public float AmbientDarkness;

    /// <summary>Radius in pixels of the light circle when the Lantern is lit (T6.5).</summary>
    public float LanternLightRadius;

    /// <summary>Radius in pixels of the narrow visibility halo when the Lantern is unlit (T6.5).</summary>
    public float UnlitLightRadius;

    /// <summary>True for deep subterranean zones such as the Sunken Catacombs (T18.2).</summary>
    public bool IsSubterranean;

    public ZoneComponent(
        string zoneId,
        ZoneKind kind,
        string groundTextureKey,
        string wallTextureKey,
        string ambientAudioKey,
        string[]? biomeTags = null,
        float ambientDarkness = 0f,
        float lanternLightRadius = 260f,
        float unlitLightRadius = 90f,
        bool isSubterranean = false)
    {
        ZoneId = zoneId ?? string.Empty;
        Kind = kind;
        GroundTextureKey = groundTextureKey ?? string.Empty;
        WallTextureKey = wallTextureKey ?? string.Empty;
        AmbientAudioKey = ambientAudioKey ?? string.Empty;
        BiomeTags = biomeTags is null ? Array.Empty<string>() : (string[])biomeTags.Clone();
        AmbientDarkness = Math.Clamp(ambientDarkness, 0f, 1f);
        LanternLightRadius = MathF.Max(lanternLightRadius, 0f);
        UnlitLightRadius = MathF.Max(unlitLightRadius, 0f);
        IsSubterranean = isSubterranean;
    }

    /// <summary>True when the zone is a safe hub and never spawns enemies.</summary>
    public bool IsSafe => Kind == ZoneKind.Safe;
}
