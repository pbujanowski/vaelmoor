namespace Vaelmoor;

/// <summary>
/// Requests that <see cref="Systems.ProgressionSystem"/> awards experience to an entity. Interaction rewards
/// publish this event instead of calling the progression system directly (AGENTS.md decoupling rule).
/// </summary>
public readonly struct ExperienceRequestedEvent
{
    public ExperienceRequestedEvent(int entityId, int amount)
    {
        EntityId = entityId;
        Amount = amount;
    }

    /// <summary>Entity that receives the experience.</summary>
    public int EntityId { get; }

    /// <summary>Experience amount to award; non-positive values are ignored.</summary>
    public int Amount { get; }
}
