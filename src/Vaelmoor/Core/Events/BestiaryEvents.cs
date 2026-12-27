namespace Vaelmoor;

/// <summary>
/// Published through the <see cref="EventBus"/> once when a zone's bestiary reaches full mastery and grants its
/// completion boon (T22.4). <see cref="AllZonesComplete"/> is true when this boon also unlocks the global epilogue.
/// </summary>
public readonly struct BestiaryBoonUnlockedEvent
{
    public BestiaryBoonUnlockedEvent(string zoneId, string boonId, bool allZonesComplete)
    {
        ZoneId = zoneId ?? string.Empty;
        BoonId = boonId ?? string.Empty;
        AllZonesComplete = allZonesComplete;
    }

    public string ZoneId { get; }

    public string BoonId { get; }

    public bool AllZonesComplete { get; }
}
