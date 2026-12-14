namespace Vaelmoor.Components;

/// <summary>
/// Marks a safe-zone campfire that the player can rest at (T5.2). Pure data: <see cref="Systems.CampfireSystem"/>
/// reads the interact range and the flags when the player presses the interact key, while the campfire position
/// comes from its <see cref="TransformComponent"/> and is drawn at the entity center (center-origin rule).
/// </summary>
public struct CampfireComponent
{
    /// <summary>Default distance in pixels in which the player may rest at the campfire.</summary>
    public const float DefaultInteractRange = 72f;

    /// <summary>Identifier of the campfire, for example <c>CampOfVaelmoor</c>.</summary>
    public string CampfireId;

    /// <summary>Zone the campfire belongs to; empty when it is not tied to a zone.</summary>
    public string ZoneId;

    /// <summary>Distance in pixels in which the player may interact with the campfire.</summary>
    public float InteractRange;

    /// <summary>True when resting asks for an auto-save (<see cref="AutoSaveRequestedEvent"/>).</summary>
    public bool AutoSave;

    /// <summary>True when resting respawns the enemies of the zone.</summary>
    public bool RespawnsZoneEnemies;

    /// <summary>Creates a campfire with the default range, auto-save and zone enemy respawn.</summary>
    public CampfireComponent(string campfireId, string zoneId)
        : this(campfireId, zoneId, DefaultInteractRange, autoSave: true, respawnsZoneEnemies: true)
    {
    }

    /// <summary>Creates a campfire with explicit rules. A negative interact range is clamped to zero.</summary>
    public CampfireComponent(
        string campfireId,
        string zoneId,
        float interactRange,
        bool autoSave,
        bool respawnsZoneEnemies)
    {
        CampfireId = campfireId ?? string.Empty;
        ZoneId = zoneId ?? string.Empty;
        InteractRange = MathF.Max(interactRange, 0f);
        AutoSave = autoSave;
        RespawnsZoneEnemies = respawnsZoneEnemies;
    }
}
