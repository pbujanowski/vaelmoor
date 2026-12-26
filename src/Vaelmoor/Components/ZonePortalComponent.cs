namespace Vaelmoor.Components;

/// <summary>
/// Marks a portal that moves the player to another zone (T6.1). Pure data: the target zone and the named entry
/// point come from <c>Data/Zones/zones.json</c>, and <see cref="Systems.ZoneTransitionSystem"/> only reacts to
/// the overlap of the player collider with the portal collider. The entity is anchored at its center
/// (center-origin rule).
/// </summary>
public struct ZonePortalComponent
{
    /// <summary>Entry tag used when a portal does not name one; see the zone <c>entryPoints</c>.</summary>
    public const string DefaultEntryTag = "default";

    /// <summary>Zone the player arrives in, for example <c>CursedWoods</c>.</summary>
    public string TargetZoneId;

    /// <summary>Named spawn point of the target zone, for example <c>from_camp</c>.</summary>
    public string TargetEntryTag;

    /// <summary>True for doors and gates that need the interact key; false for walk-over border transitions.</summary>
    public bool RequiresInteract;

    /// <summary>Optional prerequisite quest id; the portal stays sealed until that quest is completed (T11.5).</summary>
    public string PrerequisiteQuestId;

    /// <summary>
    /// Optional item-seal groups (T19.2): every group must be satisfied by carrying at least one of its item ids.
    /// Empty when the portal has no item seal.
    /// </summary>
    public string[][] PrerequisiteItemGroups;

    public ZonePortalComponent(
        string targetZoneId,
        string targetEntryTag,
        bool requiresInteract = false,
        string prerequisiteQuestId = "",
        string[][]? prerequisiteItemGroups = null)
    {
        TargetZoneId = targetZoneId ?? string.Empty;
        TargetEntryTag = string.IsNullOrWhiteSpace(targetEntryTag) ? DefaultEntryTag : targetEntryTag;
        RequiresInteract = requiresInteract;
        PrerequisiteQuestId = prerequisiteQuestId ?? string.Empty;
        PrerequisiteItemGroups = prerequisiteItemGroups ?? Array.Empty<string[]>();
    }
}
