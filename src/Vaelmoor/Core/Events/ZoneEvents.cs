namespace Vaelmoor;

/// <summary>
/// Published when the player enters another zone. The audio service (T5.1) crossfades the ambient loop,
/// the HUD and later systems read the new id, so no system has to call them directly
/// (AGENTS.md event-driven rule).
/// </summary>
public readonly struct ZoneChangedEvent
{
    public ZoneChangedEvent(string zoneId, string ambientAudioKey)
    {
        ZoneId = zoneId ?? string.Empty;
        AmbientAudioKey = ambientAudioKey ?? string.Empty;
    }

    /// <summary>Zone id from the zone data, for example <c>CursedWoods</c>.</summary>
    public string ZoneId { get; }

    /// <summary>Audio key of the ambient loop of the zone; empty when the zone has no ambience.</summary>
    public string AmbientAudioKey { get; }
}
