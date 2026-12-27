using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>
/// Shared lookup of the cursed relic definitions in <c>Data/Items/relics.json</c> (T8.4). Systems resolve the
/// equipped relic through the data instead of hardcoding relic ids or balance numbers.
/// </summary>
public static class RelicCatalog
{
    private static readonly Lazy<IReadOnlyDictionary<string, RelicDefinition>> _default =
        new(() => RelicLoader.LoadRelics(), isThreadSafe: true);

    /// <summary>Shipped relic definitions, loaded once.</summary>
    public static IReadOnlyDictionary<string, RelicDefinition> Default => _default.Value;

    /// <summary>Resolves the relic definition of <paramref name="relicId"/> in <paramref name="source"/>.</summary>
    public static bool TryGet(
        IReadOnlyDictionary<string, RelicDefinition>? source,
        string? relicId,
        out RelicDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(relicId))
        {
            return false;
        }

        IReadOnlyDictionary<string, RelicDefinition> catalog = source ?? Default;
        return catalog.TryGetValue(relicId.Trim(), out definition!);
    }

    /// <summary>
    /// Lantern/dread damage multiplier of an equipped relic (T22.2): the lit or unlit multiplier, plus a linear
    /// Dread bonus from <see cref="RelicDefinition.DreadDamageMultiplierBonus"/> at full Dread. Pure math, no allocation.
    /// </summary>
    public static float GetLanternDreadDamageMultiplier(in RelicDefinition relic, bool lanternLit, float dread)
    {
        float multiplier = lanternLit ? relic.LanternLitDamageMultiplier : relic.LanternUnlitDamageMultiplier;

        if (multiplier <= 0f)
        {
            multiplier = 1f;
        }

        if (relic.DreadDamageMultiplierBonus > 0f)
        {
            float clamped = MathF.Min(MathF.Max(dread, 0f), StatsComponent.MaxDread);
            multiplier *= 1f + (relic.DreadDamageMultiplierBonus * (clamped / StatsComponent.MaxDread));
        }

        return MathF.Max(multiplier, 0f);
    }

    /// <summary>Resolves the relic equipped on <paramref name="entityId"/>, or <see langword="false"/> when none.</summary>
    public static bool TryGetEquipped(
        IReadOnlyDictionary<string, RelicDefinition>? source,
        ComponentPool<InventoryComponent> inventories,
        int entityId,
        out RelicDefinition definition)
    {
        definition = null!;

        return inventories.TryGet(entityId, out InventoryComponent inventory)
            && TryGet(source, inventory.EquippedRelicId, out definition);
    }
}
