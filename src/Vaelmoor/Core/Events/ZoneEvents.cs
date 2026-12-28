using Microsoft.Xna.Framework;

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

/// <summary>
/// Published once per run when a handcrafted zone set-piece fires (T23.3). Listeners can surface the localized
/// title and lore without coupling the set-piece runtime to UI or audio.
/// </summary>
public readonly struct ZoneSetPieceTriggeredEvent
{
    public ZoneSetPieceTriggeredEvent(
        int playerId,
        string zoneId,
        string setPieceId,
        string titleKey,
        string loreKey,
        Vector2 position)
    {
        PlayerId = playerId;
        ZoneId = zoneId ?? string.Empty;
        SetPieceId = setPieceId ?? string.Empty;
        TitleKey = titleKey ?? string.Empty;
        LoreKey = loreKey ?? string.Empty;
        Position = position;
    }

    /// <summary>Player that triggered the encounter.</summary>
    public int PlayerId { get; }

    /// <summary>Zone id the encounter belongs to.</summary>
    public string ZoneId { get; }

    /// <summary>Stable set-piece id from the zone data.</summary>
    public string SetPieceId { get; }

    /// <summary>Localization key of the encounter title.</summary>
    public string TitleKey { get; }

    /// <summary>Localization key of the encounter lore text.</summary>
    public string LoreKey { get; }

    /// <summary>World position of the trigger tile or the player.</summary>
    public Vector2 Position { get; }
}
