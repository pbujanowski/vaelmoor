namespace Vaelmoor.Components;

/// <summary>
/// The three authored high-Dread false signals (T26.3). Each one provokes a different reaction:
/// <see cref="FalseLoot"/> tempts greed, <see cref="MimicShade"/> feeds paranoia and <see cref="WhisperHint"/> offers
/// dread that helps before it unsettles.
/// </summary>
public enum HallucinationVariantKind : byte
{
    /// <summary>A shimmering pickup that dissolves on approach, lantern light or campfire rest.</summary>
    FalseLoot = 0,

    /// <summary>A harmless stalker shadow that mirrors the player's movement, then vanishes.</summary>
    MimicShade = 1,

    /// <summary>A directional whisper and wisp that points toward the nearest zone portal.</summary>
    WhisperHint = 2,
}

/// <summary>
/// Marker and fade state of one authored hallucination variant (T26.3). The entity is inert: it carries no
/// faction, stats, drop, quest or interaction component, so loot, progression, combat and quests ignore it and
/// it can never be attacked. <see cref="Systems.DreadHallucinationSystem"/> writes every field and mirrors
/// <see cref="Opacity"/> into the sprite tint. Pure data: no gameplay rules live here.
/// </summary>
public struct HallucinationVariantComponent
{
    /// <summary>Player entity this false signal belongs to; it vanishes when that player's episode ends.</summary>
    public int OwnerPlayerId;

    /// <summary>Which authored false signal this entity represents.</summary>
    public HallucinationVariantKind Kind;

    /// <summary>Render alpha in the <c>0..1</c> range, mirrored into <see cref="SpriteComponent.Tint"/>.</summary>
    public float Opacity;

    /// <summary>Seconds since the variant spawned, used for the fade-in and the lifetime.</summary>
    public float Age;

    /// <summary>Seconds the variant lives before it starts to fade away.</summary>
    public float Lifetime;

    /// <summary>Progress of the dissolve in the <c>0..1</c> range; <c>1</c> destroys the entity.</summary>
    public float DissolveProgress;

    /// <summary>True while the variant is fading out after approach, lifetime expiry or an ended episode.</summary>
    public bool IsDissolving;

    /// <summary>Starts a fully transparent variant that fades in over time.</summary>
    public HallucinationVariantComponent(int ownerPlayerId, HallucinationVariantKind kind, float lifetime)
    {
        OwnerPlayerId = ownerPlayerId;
        Kind = kind;
        Opacity = 0f;
        Age = 0f;
        Lifetime = lifetime > 0f ? lifetime : 0f;
        DissolveProgress = 0f;
        IsDissolving = false;
    }
}
