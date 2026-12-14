namespace Vaelmoor.Components;

/// <summary>
/// Marker added by <see cref="Services.QuestService"/> when an entity death was already counted toward a
/// <c>KillArchetype</c> quest objective (T4.3). Pure data with no fields.
/// <para>
/// One death can be announced by more than one combat system, so the marker makes counting idempotent. Cleanup
/// removes it together with the entity, which means a recycled entity id starts without the marker and its death
/// counts normally.
/// </para>
/// </summary>
public struct QuestKillTrackedComponent
{
}
