using Microsoft.Xna.Framework;

using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>
/// Equips items and consumes consumables for entities that own an <see cref="InventoryComponent"/> and an
/// <see cref="EquipmentComponent"/> (T4.1). The service is driven by UI/input code and is not an
/// <see cref="ISystem"/>: it only runs when the player presses an equip or use command.
/// <para>
/// Equipping validates the item id, the item type, class restriction (<see cref="ItemDefinition.RequiredClass"/>),
/// ownership in the inventory and the two-handed rule of bows and crossbows. Consuming applies the data-driven
/// health, stamina and Dread effects and removes one item from its stack. All lookups use the sparse-set pools,
/// so the calls never allocate.
/// </para>
/// </summary>
public sealed class InventoryService
{
    private readonly EntityManager _entities;
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly ComponentPool<EquipmentComponent> _equipment;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<RangedWeaponComponent> _weapons;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly ComponentPool<CampfireComponent> _campfires;
    private readonly UpgradeCatalog _upgrades;
    private readonly IReadOnlyDictionary<string, RelicDefinition> _relics;
    private readonly EventBus? _events;

    public InventoryService(
        EntityManager entities,
        IReadOnlyDictionary<string, ItemDefinition> items,
        UpgradeCatalog? upgrades = null,
        IReadOnlyDictionary<string, RelicDefinition>? relics = null,
        EventBus? events = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(items);

        _entities = entities;
        _items = items;
        _inventories = entities.GetPool<InventoryComponent>();
        _equipment = entities.GetPool<EquipmentComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _weapons = entities.GetPool<RangedWeaponComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _campfires = entities.GetPool<CampfireComponent>();
        _upgrades = upgrades ?? UpgradeCatalog.Empty;
        _relics = relics ?? new Dictionary<string, RelicDefinition>(StringComparer.OrdinalIgnoreCase);
        _events = events;
    }

    /// <summary>
    /// Equips an owned item into the slot its type belongs to. Returns <see langword="false"/> when the entity was
    /// destroyed or is missing a component, the item is unknown, not owned, restricted to another class, or an
    /// off-hand item conflicts with an equipped two-handed weapon. Equipping a bow or crossbow frees the off-hand slot.
    /// </summary>
    public bool EquipItem(int entityId, string itemId)
    {
        if (!_entities.IsAlive(entityId)
            || string.IsNullOrWhiteSpace(itemId)
            || !_items.TryGetValue(itemId, out ItemDefinition? item)
            || !_inventories.TryGet(entityId, out InventoryComponent inventory)
            || !_equipment.Contains(entityId)
            || !ContainsItem(inventory, item.Id)
            || !IsAllowedForClass(entityId, item))
        {
            return false;
        }

        ref EquipmentComponent equipment = ref _equipment.Get(entityId);
        int upgradeLevel = GetUpgradeLevel(inventory, item.Id);

        bool equipped = item.Type switch
        {
            ItemType.Weapon => EquipMainHand(ref equipment, item, upgradeLevel),
            ItemType.OffHand => EquipOffHand(ref equipment, item),
            ItemType.Armor => EquipArmor(ref equipment, item),
            _ => false,
        };

        if (equipped && item.Type == ItemType.Weapon)
        {
            SyncRangedWeapon(entityId, item, equipment.MainHandDamageBonus);
        }

        return equipped;
    }

    /// <summary>Clears the equipped main-hand weapon slot.</summary>
    public bool UnequipMainHand(int entityId)
    {
        if (!_entities.IsAlive(entityId) || !_equipment.Contains(entityId))
        {
            return false;
        }

        ref EquipmentComponent equipment = ref _equipment.Get(entityId);
        equipment.MainHandItemId = string.Empty;
        equipment.RecoveryMultiplier = 1f;
        equipment.MainHandUpgradeLevel = 0;
        equipment.MainHandDamageBonus = 0f;
        equipment.MainHandWindupReduction = 0f;
        return true;
    }

    /// <summary>Clears the equipped off-hand slot.</summary>
    public bool UnequipOffHand(int entityId)
    {
        if (!_entities.IsAlive(entityId) || !_equipment.Contains(entityId))
        {
            return false;
        }

        ref EquipmentComponent equipment = ref _equipment.Get(entityId);
        equipment.OffHandItemId = string.Empty;
        return true;
    }

    /// <summary>Clears the equipped armor slot.</summary>
    public bool UnequipArmor(int entityId)
    {
        if (!_entities.IsAlive(entityId) || !_equipment.Contains(entityId))
        {
            return false;
        }

        ref EquipmentComponent equipment = ref _equipment.Get(entityId);
        equipment.ArmorItemId = string.Empty;
        return true;
    }

    /// <summary>Unequips an item from whatever slot currently holds it (T14.6).</summary>
    public bool UnequipItem(int entityId, string itemId)
    {
        if (!_entities.IsAlive(entityId) || string.IsNullOrWhiteSpace(itemId) || !_equipment.Contains(entityId))
        {
            return false;
        }

        EquipmentComponent equipment = _equipment.Get(entityId);
        if (string.Equals(equipment.MainHandItemId, itemId, StringComparison.OrdinalIgnoreCase))
        {
            return UnequipMainHand(entityId);
        }

        if (string.Equals(equipment.OffHandItemId, itemId, StringComparison.OrdinalIgnoreCase))
        {
            return UnequipOffHand(entityId);
        }

        if (string.Equals(equipment.ArmorItemId, itemId, StringComparison.OrdinalIgnoreCase))
        {
            return UnequipArmor(entityId);
        }

        InventoryComponent inventory;
        if (_inventories.TryGet(entityId, out inventory)
            && string.Equals(inventory.EquippedRelicId, itemId, StringComparison.OrdinalIgnoreCase))
        {
            return UnequipRelic(entityId);
        }

        return false;
    }

    /// <summary>Equips a cursed relic into the dedicated slot. Restricted to safe zones or campfire proximity.</summary>
    public bool EquipRelic(int entityId, string relicId)
    {
        return TryEquipRelic(entityId, relicId);
    }

    /// <summary>Equips a cursed relic into the dedicated slot. Restricted to safe zones or campfire proximity.</summary>
    public bool TryEquipRelic(int entityId, string relicId)
    {
        if (!_entities.IsAlive(entityId)
            || string.IsNullOrWhiteSpace(relicId)
            || !_inventories.Contains(entityId))
        {
            return false;
        }

        if (!CanEquipRelic(entityId))
        {
            return false;
        }

        ref InventoryComponent inventory = ref _inventories.Get(entityId);
        inventory.EquippedRelicId = relicId.Trim();
        return true;
    }

    /// <summary>Clears the equipped cursed relic slot. Restricted to safe zones or campfire proximity.</summary>
    public bool UnequipRelic(int entityId)
    {
        if (!_entities.IsAlive(entityId) || !_inventories.Contains(entityId))
        {
            return false;
        }

        if (!CanEquipRelic(entityId))
        {
            return false;
        }

        ref InventoryComponent inventory = ref _inventories.Get(entityId);
        inventory.EquippedRelicId = string.Empty;
        return true;
    }

    /// <summary>True when the entity may swap relics now (safe zone or campfire proximity).</summary>
    public bool CanEquipRelic(int entityId)
    {
        if (!_entities.IsAlive(entityId))
        {
            return false;
        }

        if (_zones.TryGet(entityId, out ZoneComponent zone) && zone.Kind == ZoneKind.Safe)
        {
            return true;
        }

        if (_transforms.TryGet(entityId, out TransformComponent transform))
        {
            ReadOnlySpan<int> campfires = _campfires.Entities;

            for (int i = 0; i < campfires.Length; i++)
            {
                int campfire = campfires[i];

                if (!_transforms.Contains(campfire))
                {
                    continue;
                }

                Vector2 campfirePosition = _transforms.Get(campfire).Position;
                float range = _campfires.Contains(campfire) ? _campfires.Get(campfire).InteractRange : 72f;
                range = range > 0f ? range : 72f;

                if (Vector2.DistanceSquared(transform.Position, campfirePosition) <= range * range)
                {
                    return true;
                }
            }
        }

        if (!_zones.Contains(entityId))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Copies an equipped bow or crossbow into the entity's <see cref="RangedWeaponComponent"/>, so the next shot uses
    /// the new weapon type and damage. A melee weapon or an entity without the component is left alone.
    /// </summary>
    private void SyncRangedWeapon(int entityId, ItemDefinition item, float damageBonus)
    {
        if (item.WeaponType is not (WeaponType.Bow or WeaponType.Crossbow) || !_weapons.Contains(entityId))
        {
            return;
        }

        ref RangedWeaponComponent weapon = ref _weapons.Get(entityId);
        weapon.WeaponType = item.WeaponType.ToString();
        weapon.Damage = MathF.Max(item.Damage, 0f) + MathF.Max(damageBonus, 0f);
    }

    /// <summary>
    /// Consumes one owned consumable and applies its health, stamina and Dread effects, clamped to the current
    /// pools. Returns <see langword="false"/> when the entity, the item or the inventory stack is missing, or when
    /// the item is not a consumable. The last item of a stack removes the slot.
    /// </summary>
    public bool UseConsumable(int entityId, string itemId)
    {
        if (!_entities.IsAlive(entityId)
            || string.IsNullOrWhiteSpace(itemId)
            || !_items.TryGetValue(itemId, out ItemDefinition? item)
            || item.Type != ItemType.Consumable
            || !_inventories.TryGet(entityId, out InventoryComponent inventory)
            || !_stats.Contains(entityId))
        {
            return false;
        }

        int slotIndex = FindSlot(inventory, item.Id);

        if (slotIndex < 0)
        {
            return false;
        }

        ref StatsComponent stats = ref _stats.Get(entityId);
        float healthBefore = stats.CurrentHealth;

        if (item.RestoreHealth > 0f)
        {
            stats.CurrentHealth = MathF.Min(stats.MaxHealth, stats.CurrentHealth + item.RestoreHealth);
        }

        if (item.RestoreStamina > 0f)
        {
            stats.CurrentStamina = MathF.Min(stats.MaxStamina, stats.CurrentStamina + item.RestoreStamina);
        }

        if (item.ReduceDread > 0f)
        {
            stats.CurrentDread = MathF.Max(0f, stats.CurrentDread - item.ReduceDread);
        }

        if (item.RestoreLanternFuel > 0f)
        {
            stats.LanternFuel = MathF.Min(StatsComponent.MaxLanternFuel, stats.LanternFuel + item.RestoreLanternFuel);
        }

        if (item.MeleeDamageBonus > 0f && item.BuffDuration > 0f)
        {
            stats.MeleeDamageMultiplier = 1f + item.MeleeDamageBonus;
            stats.MeleeDamageBuffRemaining = MathF.Max(stats.MeleeDamageBuffRemaining, item.BuffDuration);
        }

        if (item.MonsterDamageBonus > 0f && item.BuffDuration > 0f)
        {
            stats.MonsterDamageMultiplier = 1f + item.MonsterDamageBonus;
            stats.MonsterDamageBuffRemaining = MathF.Max(stats.MonsterDamageBuffRemaining, item.BuffDuration);
        }

        if (item.IgniteDuration > 0f && item.IgniteDamagePerSecond > 0f)
        {
            stats.WeaponIgniteRemaining = MathF.Max(stats.WeaponIgniteRemaining, item.IgniteDuration);
            stats.WeaponIgniteDamagePerSecond = MathF.Max(stats.WeaponIgniteDamagePerSecond, item.IgniteDamagePerSecond);
            stats.WeaponIgniteBurnDuration = MathF.Max(stats.WeaponIgniteBurnDuration, item.IgniteBurnDuration);
        }

        RemoveOne(inventory, slotIndex);
        _events?.Publish(new ConsumableUsedEvent(entityId, item.Id, MathF.Max(stats.CurrentHealth - healthBefore, 0f)));
        return true;
    }

    private bool EquipMainHand(ref EquipmentComponent equipment, ItemDefinition item, int upgradeLevel)
    {
        equipment.MainHandItemId = item.Id;
        equipment.RecoveryMultiplier = item.RecoveryMultiplier > 0f ? item.RecoveryMultiplier : 1f;
        equipment.MainHandUpgradeLevel = Math.Clamp(upgradeLevel, 0, InventorySlot.MaxUpgradeLevel);
        equipment.MainHandDamageBonus = _upgrades.GetDamageBonus(item.Id, equipment.MainHandUpgradeLevel);
        equipment.MainHandWindupReduction = _upgrades.GetWindupReduction(item.Id, equipment.MainHandUpgradeLevel);

        if (item.IsTwoHanded)
        {
            // Bows and crossbows need both hands, so an equipped shield or lantern has to be put away.
            // StealthSystem sees the empty off-hand slot and puts the light out on the next frame.
            equipment.OffHandItemId = string.Empty;
        }

        return true;
    }

    /// <summary>Forge level of the first owned stack of <paramref name="itemId"/>; zero when no such slot exists.</summary>
    private static int GetUpgradeLevel(InventoryComponent inventory, string itemId)
    {
        int slotIndex = FindSlot(inventory, itemId);
        return slotIndex >= 0 ? inventory.Items[slotIndex].UpgradeLevel : 0;
    }

    private bool EquipOffHand(ref EquipmentComponent equipment, ItemDefinition item)
    {
        if (MainHandIsTwoHanded(in equipment))
        {
            return false;
        }

        equipment.OffHandItemId = item.Id;
        return true;
    }

    private static bool EquipArmor(ref EquipmentComponent equipment, ItemDefinition item)
    {
        equipment.ArmorItemId = item.Id;
        return true;
    }

    private bool MainHandIsTwoHanded(in EquipmentComponent equipment)
    {
        return !string.IsNullOrEmpty(equipment.MainHandItemId)
            && _items.TryGetValue(equipment.MainHandItemId, out ItemDefinition? mainHand)
            && mainHand.IsTwoHanded;
    }

    private bool IsAllowedForClass(int entityId, ItemDefinition item)
    {
        if (string.IsNullOrEmpty(item.RequiredClass))
        {
            return true;
        }

        return _stats.TryGet(entityId, out StatsComponent stats)
            && string.Equals(stats.ClassId, item.RequiredClass, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsItem(InventoryComponent inventory, string itemId)
    {
        return FindSlot(inventory, itemId) >= 0;
    }

    /// <summary>Index of the first non-empty stack of <paramref name="itemId"/>, or <c>-1</c> when absent.</summary>
    private static int FindSlot(InventoryComponent inventory, string itemId)
    {
        List<InventorySlot> slots = inventory.Items;

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Quantity > 0
                && string.Equals(slots[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static void RemoveOne(InventoryComponent inventory, int slotIndex)
    {
        List<InventorySlot> slots = inventory.Items;
        InventorySlot slot = slots[slotIndex];

        if (slot.Quantity > 1)
        {
            slots[slotIndex] = new InventorySlot(slot.ItemId, slot.Quantity - 1);
            return;
        }

        slots.RemoveAt(slotIndex);
    }
}
