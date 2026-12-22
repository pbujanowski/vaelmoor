using Microsoft.Xna.Framework;

namespace Vaelmoor;

/// <summary>Feedback kind of one world prop interaction message (T8.1).</summary>
public enum WorldPropMessageKind
{
    /// <summary>One-way gate refused to open from its blocked side.</summary>
    GateLocked,

    /// <summary>One-way gate unlocked permanently from its reverse side.</summary>
    GateUnlocked,

    /// <summary>Lore discovered from a corpse clue or altar.</summary>
    LoreDiscovered,

    /// <summary>A portal stayed sealed because its prerequisite quest is not complete (T11.5).</summary>
    PortalLocked,

    /// <summary>The player entered a boss arena while its boss is alive (T11.6).</summary>
    BossArenaWarning,
}

/// <summary>
/// Published by <see cref="Systems.WorldPropSystem"/> when a one-way gate is inspected (T8.1). The floating text
/// system subscribes to it, so the prop system never calls the UI directly (AGENTS.md event-driven rule).
/// </summary>
public readonly struct WorldPropMessageEvent
{
    public WorldPropMessageEvent(int playerId, Vector2 position, WorldPropMessageKind kind)
    {
        PlayerId = playerId;
        Position = position;
        Kind = kind;
    }

    /// <summary>Player that interacted with the prop.</summary>
    public int PlayerId { get; }

    /// <summary>World position of the prop.</summary>
    public Vector2 Position { get; }

    /// <summary>Feedback kind that decides the localized popup.</summary>
    public WorldPropMessageKind Kind { get; }
}
