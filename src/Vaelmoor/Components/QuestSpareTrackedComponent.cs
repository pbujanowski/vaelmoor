namespace Vaelmoor.Components;

/// <summary>
/// Marker set on an enemy that the player already spared (T8.2), so the <c>BanditLedger</c> item is granted once.
/// Attached to the enemy entity and cleared automatically when cleanup recycles the id.
/// </summary>
public struct QuestSpareTrackedComponent
{
}
