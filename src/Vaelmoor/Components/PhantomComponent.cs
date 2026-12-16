namespace Vaelmoor.Components;

/// <summary>
/// Marker and fade state of a shadow stalker hallucination (T7.4). It is a real but inert entity: it carries no
/// faction, stats, AI, detection or action state, so combat, AI, stealth, loot and progression ignore it and it
/// can never be attacked. <see cref="Systems.DreadHallucinationSystem"/> writes every field and mirrors
/// <see cref="Opacity"/> into the sprite tint. Pure data: no gameplay rules live here.
/// </summary>
public struct PhantomComponent
{
    /// <summary>Player entity this hallucination belongs to; the stalker hunts that player and dies with the episode.</summary>
    public int OwnerPlayerId;

    /// <summary>Render alpha in the <c>0..1</c> range, mirrored into <see cref="SpriteComponent.Tint"/>.</summary>
    public float Opacity;

    /// <summary>Seconds since the stalker spawned, used for the fade-in.</summary>
    public float Age;

    /// <summary>Progress of the dissolve in the <c>0..1</c> range; <c>1</c> destroys the entity.</summary>
    public float DissolveProgress;

    /// <summary>True while the stalker is fading out after the lantern light reached it or the episode ended.</summary>
    public bool IsDissolving;

    /// <summary>Starts a fully transparent stalker that fades in over time.</summary>
    public PhantomComponent(int ownerPlayerId)
    {
        OwnerPlayerId = ownerPlayerId;
        Opacity = 0f;
        Age = 0f;
        DissolveProgress = 0f;
        IsDissolving = false;
    }
}
