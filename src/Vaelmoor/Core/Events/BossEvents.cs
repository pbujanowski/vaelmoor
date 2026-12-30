namespace Vaelmoor;

/// <summary>
/// Published once by <see cref="Systems.BossSystem"/> when a boss encounter is first observed (T26.7).
/// The HUD subscribes to show the boss intro card; the boss system never waits for or reads the card.
/// </summary>
public readonly struct BossEncounterStartedEvent
{
    public BossEncounterStartedEvent(int bossEntityId, string bossNameKey)
    {
        BossEntityId = bossEntityId;
        BossNameKey = bossNameKey ?? string.Empty;
    }

    /// <summary>Boss entity that started the encounter.</summary>
    public int BossEntityId { get; }

    /// <summary>Localization key of the boss name, for example <c>boss.mire_sovereign.name</c>.</summary>
    public string BossNameKey { get; }
}
