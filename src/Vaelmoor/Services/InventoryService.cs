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
    private readonly UpgradeCatalog _upgrades;

    public InventoryService(
        EntityManager entities,
        IReadOnlyDictionary<string, ItemDefinition> items,
        UpgradeCatalog? upgrades = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(items);

        _entities = entities;
        _items = items;
        _inventories = entities.GetPool<InventoryComponent>();
        _equipment = entities.GetPool<EquipmentComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _weapons = entities.GetPool<RangedWeaponComponent>();
        _upgrades = upgrades ?? UpgradeCatalog.Empty;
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
