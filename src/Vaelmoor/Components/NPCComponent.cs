namespace Vaelmoor.Components;

/// <summary>
/// Marks a non-combat quest giver (T4.3, T14.3). Pure data: <see cref="Systems.InteractionSystem"/> reads the quest id,
/// the idle chatter key, the optional shop id and the interact range when the player presses the interact key, while
/// <c>quests.json</c> owns the quest itself. The entity is drawn through its <see cref="SpriteComponent"/> and is
/// anchored at its center (center-origin rule).
/// </summary>
public struct NPCComponent
{
    /// <summary>Default distance in pixels in which the player may start a conversation.</summary>
    public const float DefaultInteractRange = 72f;

    /// <summary>Identifier of the NPC, for example <c>Warden</c>.</summary>
    public string NpcId;

    /// <summary>Localization key of the NPC name, for example <c>npc.warden.name</c>.</summary>
    public string NameKey;

    /// <summary>Quest the NPC offers and accepts; empty means the NPC only talks and has no quest.</summary>
    public string QuestId;

    /// <summary>Localization key of the rumor shown when the NPC has no quest to offer (T14.3).</summary>
    public string IdleChatterKey;

    /// <summary>Shop hosted by this NPC, for example <c>quartermaster_shop</c>; empty means the NPC is not a merchant (T14.3).</summary>
    public string ShopId;

    /// <summary>Distance in pixels in which the player may interact with the NPC.</summary>
    public float InteractRange;

    /// <summary>Creates an NPC with the default interact range.</summary>
    public NPCComponent(string npcId, string nameKey, string questId)
        : this(npcId, nameKey, questId, DefaultInteractRange)
    {
    }

    /// <summary>Creates an NPC with an explicit interact range. Negative values are clamped to zero.</summary>
    public NPCComponent(string npcId, string nameKey, string questId, float interactRange)
        : this(npcId, nameKey, questId, interactRange, string.Empty, string.Empty)
    {
    }

    /// <summary>Creates an NPC with its idle chatter key and optional shop id (T14.3).</summary>
    public NPCComponent(
        string npcId,
        string nameKey,
        string questId,
        float interactRange,
        string? idleChatterKey,
        string? shopId)
    {
        NpcId = npcId ?? string.Empty;
        NameKey = nameKey ?? string.Empty;
        QuestId = questId ?? string.Empty;
        IdleChatterKey = idleChatterKey ?? string.Empty;
        ShopId = shopId ?? string.Empty;
        InteractRange = MathF.Max(interactRange, 0f);
    }
}
