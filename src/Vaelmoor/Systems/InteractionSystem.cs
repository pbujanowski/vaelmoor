using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// NPC interaction and quest dialogue (T4.3).
/// <para>
/// When the player presses the interact key, the system looks for the nearest <see cref="NPCComponent"/> that is
/// inside its own <see cref="NPCComponent.InteractRange"/> and in front of the player's
/// <see cref="TransformComponent.FacingDirection"/> (8-directional aiming, no mouse). Interacting with a quest
/// giver advances the <see cref="QuestState"/> machine: <see cref="QuestState.Available"/> is accepted
/// (<see cref="QuestState.InProgress"/>), and a <see cref="QuestState.ReadyToTurnIn"/> quest is handed in
/// (<see cref="QuestState.Completed"/>) and pays its rewards. A quest turns ready automatically through
/// <see cref="QuestService"/> events, so no NPC visit is needed for that step.
/// </para>
/// <para>
/// Rewards are data-driven: XP goes through the public <see cref="ProgressionSystem.AwardExperience"/> entry point
/// and item ids are stacked into the player's <see cref="InventoryComponent"/>, capped by
/// <see cref="ItemDefinition.MaxStack"/> when an item catalogue is supplied (T6.4). The update only iterates the
/// sparse-set pools and rewards are granted on a key press, so resting frames allocate nothing.
/// </para>
/// </summary>
public sealed class InteractionSystem : ISystem
{
    /// <summary>Minimum dot between the player's facing and the direction to the NPC; <c>0.5</c> is the frontal 120° cone.</summary>
    public const float FacingDotThreshold = 0.5f;

    /// <summary>Maximum follow-up steps when an NPC walks its quest chain (T6.5).</summary>
    public const int MaxChainSteps = 16;

    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<NPCComponent> _npcs;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly InputService _input;
    private readonly QuestService _quests;
    private readonly EventBus _events;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;

    public InteractionSystem(
        EntityManager entities,
        EventBus events,
        InputService input,
        QuestService quests,
        ProgressionSystem progression,
        IReadOnlyDictionary<string, ItemDefinition>? items = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(progression);

        _events = events;
        _input = input;
        _quests = quests;
        _items = items;

        _transforms = entities.GetPool<TransformComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _npcs = entities.GetPool<NPCComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
    }

    /// <summary>NPC entity the player talked to on the last interact press; <see cref="EntityManager.InvalidEntity"/> when none.</summary>
    public int LastInteractedNpc { get; private set; } = EntityManager.InvalidEntity;

    /// <summary>Quest id that changed state on the last interact press; empty when the press changed nothing.</summary>
    public string LastTransitionedQuestId { get; private set; } = string.Empty;

    /// <summary>State the quest moved to on the last interact press; only meaningful when <see cref="LastTransitionedQuestId"/> is set.</summary>
    public QuestState LastTransitionState { get; private set; }

    /// <summary>
    /// Acts only on the edge-triggered interact press. The first living player that faces an NPC in range starts
    /// the conversation; the rest of the frame is left untouched.
    /// </summary>
    public void Update(float dt)
    {
        if (!_input.IsInteractPressed)
        {
            return;
        }

        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || IsDead(player))
            {
                continue;
            }

            TransformComponent transform = _transforms.Get(player);

            if (!TryFindNpc(transform.Position, transform.FacingDirection, out int npc))
            {
                continue;
            }

            Interact(player, npc);
            return;
        }
    }

    /// <summary>Runs the quest state transition that the NPC offers, then pays the rewards on a hand-in.</summary>
    private void Interact(int player, int npcEntity)
    {
        NPCComponent npc = _npcs.Get(npcEntity);
        LastInteractedNpc = npcEntity;
        LastTransitionedQuestId = string.Empty;

        // The game listens for this event to open the shop overlay of a merchant NPC (T7.5).
        _events.Publish(new NpcInteractedEvent(player, npcEntity, npc.NpcId));

        if (string.IsNullOrWhiteSpace(npc.QuestId))
        {
            return;
        }

        string questId = ResolveOfferedQuest(npc.QuestId);

        switch (_quests.GetState(questId))
        {
            case QuestState.Available:
                if (_quests.AcceptQuest(questId))
                {
                    RecordTransition(questId, QuestState.InProgress);
                }

                break;

            case QuestState.ReadyToTurnIn:
                if (_quests.TryTurnIn(questId, out QuestDefinition definition))
                {
                    RecordTransition(definition.Id, QuestState.Completed);
                    GrantRewards(player, definition.Rewards);

                    // The auto-save (T5.3) and other side effects hear about the hand-in through the bus.
                    _events.Publish(new QuestCompletedEvent(player, definition.Id));
                }

                break;

            default:
                // InProgress, Locked and Completed quests only talk; the state machine moves on its own.
                break;
        }
    }

    /// <summary>
    /// Quest the NPC offers now: its own quest until it is completed, then each follow-up quest that names it as
    /// the prerequisite (T6.5). The loop is bounded, so a cyclic quest chain cannot spin forever.
    /// </summary>
    private string ResolveOfferedQuest(string firstQuestId)
    {
        string questId = firstQuestId;

        for (int i = 0; i < MaxChainSteps; i++)
        {
            if (_quests.GetState(questId) != QuestState.Completed)
            {
                break;
            }

            string next = _quests.GetNextQuestId(questId);

            if (string.IsNullOrEmpty(next) || string.Equals(next, questId, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            questId = next;
        }

        return questId;
    }

    private void RecordTransition(string questId, QuestState state)
    {
        LastTransitionedQuestId = questId;
        LastTransitionState = state;
    }

    /// <summary>
    /// Nearest NPC inside its interact range and in the frontal cone. A player standing exactly on the NPC may
    /// always interact, because there is no direction to check.
    /// </summary>
    private bool TryFindNpc(Vector2 playerPosition, Vector2 facingDirection, out int nearestNpc)
    {
        nearestNpc = EntityManager.InvalidEntity;
        float nearestDistanceSquared = float.MaxValue;
        Vector2 facing = NormalizeOrZero(facingDirection);
        ReadOnlySpan<int> npcs = _npcs.Entities;

        for (int i = 0; i < npcs.Length; i++)
        {
            int npc = npcs[i];

            if (!_transforms.Contains(npc))
            {
                continue;
            }

            Vector2 delta = _transforms.Get(npc).Position - playerPosition;
            float distanceSquared = delta.LengthSquared();
            float range = MathF.Max(_npcs.Get(npc).InteractRange, 0f);

            if (distanceSquared > range * range || distanceSquared >= nearestDistanceSquared)
            {
                continue;
            }

            if (distanceSquared > 0f
                && (facing.LengthSquared() <= 0f || Vector2.Dot(Vector2.Normalize(delta), facing) < FacingDotThreshold))
            {
                continue;
            }

            nearestDistanceSquared = distanceSquared;
            nearestNpc = npc;
        }

        return nearestNpc != EntityManager.InvalidEntity;
    }

    /// <summary>Applies the XP and item rewards of the handed-in quest to the player.</summary>
    private void GrantRewards(int player, QuestRewardDefinition rewards)
    {
        if (rewards.XP > 0)
        {
            // The progression system subscribes to this event, so the interaction system holds no reference to it.
            _events.Publish(new ExperienceRequestedEvent(player, rewards.XP));
        }

        IReadOnlyList<string> itemIds = rewards.ItemIds;

        for (int i = 0; i < itemIds.Count; i++)
        {
            AddItem(player, itemIds[i]);
        }
    }

    /// <summary>
    /// Stacks one reward item into an existing slot or appends a new one when the inventory has room. The data-driven
    /// <see cref="ItemDefinition.MaxStack"/> is enforced like the loot pickup (T6.4): a reward that would exceed the
    /// limit is skipped, so a stack never grows past its cap.
    /// </summary>
    private void AddItem(int player, string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId) || !_inventories.TryGet(player, out InventoryComponent inventory))
        {
            return;
        }

        List<InventorySlot> items = inventory.Items;
        int maxStack = GetMaxStack(itemId);

        for (int i = 0; i < items.Count; i++)
        {
            if (!string.Equals(items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (maxStack > 0 && items[i].Quantity + 1 > maxStack)
            {
                return;
            }

            items[i] = new InventorySlot(items[i].ItemId, items[i].Quantity + 1);
            return;
        }

        if (items.Count >= inventory.MaxSlots || (maxStack > 0 && 1 > maxStack))
        {
            return;
        }

        items.Add(new InventorySlot(itemId, 1));
    }

    /// <summary>Maximum stack of an item; <c>0</c> (unlimited) when there is no item catalogue or entry.</summary>
    private int GetMaxStack(string itemId)
    {
        return _items is not null && _items.TryGetValue(itemId, out ItemDefinition? item)
            ? Math.Max(item.MaxStack, 0)
            : 0;
    }

    private bool IsDead(int entity)
    {
        return _stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f;
    }

    private static Vector2 NormalizeOrZero(Vector2 direction)
    {
        return direction.LengthSquared() > 0f ? Vector2.Normalize(direction) : Vector2.Zero;
    }
}
