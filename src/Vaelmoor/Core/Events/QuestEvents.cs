namespace Vaelmoor;

/// <summary>
/// Published by <see cref="Systems.InteractionSystem"/> after the player accepted a quest (T11.7).
/// <see cref="Services.RunTelemetry"/> subscribes to it instead of being called directly.
/// </summary>
public readonly struct QuestAcceptedEvent
{
    public QuestAcceptedEvent(int playerId, string questId)
    {
        PlayerId = playerId;
        QuestId = questId ?? string.Empty;
    }

    /// <summary>Player entity that accepted the quest.</summary>
    public int PlayerId { get; }

    /// <summary>Identifier of the accepted quest.</summary>
    public string QuestId { get; }
}

/// <summary>
/// Published by <see cref="Systems.InteractionSystem"/> after the player handed a quest in and received its rewards
/// (T5.3). The save system subscribes to it instead of being called by the interaction system, so the quest flow stays
/// decoupled from persistence (AGENTS.md event-driven rule).
/// </summary>
public readonly struct QuestCompletedEvent
{
    public QuestCompletedEvent(int playerId, string questId, bool branchConfirmed = false)
    {
        PlayerId = playerId;
        QuestId = questId ?? string.Empty;
        BranchConfirmed = branchConfirmed;
    }

    /// <summary>Player entity that handed the quest in.</summary>
    public int PlayerId { get; }

    /// <summary>Identifier of the completed quest.</summary>
    public string QuestId { get; }

    /// <summary>True when the hand-in resolved an explicit branch choice (T11.6).</summary>
    public bool BranchConfirmed { get; }
}
