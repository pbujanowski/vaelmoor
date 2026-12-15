namespace Vaelmoor;

/// <summary>
/// Published once per real language change by <see cref="Services.LocalizationService.SetLanguage"/> (T7.3).
/// The HUD and the floating text listen to it and re-resolve their cached strings, so no screen shows the old
/// language after a switch and no system has to poll the localization service (AGENTS.md event-driven rule).
/// </summary>
public readonly struct LocalizationChangedEvent
{
    public LocalizationChangedEvent(string language, string previousLanguage)
    {
        Language = language;
        PreviousLanguage = previousLanguage;
    }

    /// <summary>Language that is now active, for example <c>pl</c>.</summary>
    public string Language { get; }

    /// <summary>Language that was active before the switch.</summary>
    public string PreviousLanguage { get; }
}
