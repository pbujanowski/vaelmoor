using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

/// <summary>
/// Covers T4.5: equipped weapons add melee damage, equipped shield and armor subtract flat Defense, equipping a
/// crossbow updates the ranged weapon, and the lantern only burns while it is the equipped off-hand item.
/// </summary>
public sealed class EquipmentIntegrationTests
{
    private const float FrameTime = 1f / 60f;

    private const string RustyBlade = "RustyBlade";
    private const string IronShield = "IronShield";
    private const string RaggedCloak = "RaggedCloak";
    private const string TowerShield = "TowerShield";
    private const string Lantern = "Lantern";
    private const string HunterLongbow = "HunterLongbow";
    private const string WitchHunterCrossbow = "WitchHunterCrossbow";

    private static readonly Vector2 _right = new(1f, 0f);
    private static readonly Vector2 _left = new(-1f, 0f);

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly List<DamageDealtEvent> _damageEvents = new();
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items = CreateItems();
    private readonly MeleeCombatSystem _combat;

    public EquipmentIntegrationTests()
    {
        _events.Subscribe<DamageDealtEvent>(_damageEvents.Add);
        _combat = new MeleeCombatSystem(_entities, _events, null, _items);
    }

    [Fact]
    public void EquippedWeaponAddsItsDamageToTheSwing()
    {
        EquipmentComponent weapon = new() { MainHandItemId = RustyBlade };
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right, weapon);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetAttacking(attacker);

        _combat.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage + 8f, hit.Amount, 3);
        Assert.Equal(100f - (MeleeCombatSystem.DefaultBaseDamage + 8f), HealthOf(target), 3);
    }

    [Fact]
    public void UnequippedAttackerKeepsThePlaceholderDamage()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetAttacking(attacker);

        _combat.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, hit.Amount, 3);
        Assert.Equal(100f - MeleeCombatSystem.DefaultBaseDamage, HealthOf(target), 3);
    }

    [Fact]
    public void EquippedShieldAndArmorReduceIncomingDamage()
    {
        EquipmentComponent weapon = new() { MainHandItemId = RustyBlade };
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right, weapon);
        EquipmentComponent defense = new() { OffHandItemId = IronShield, ArmorItemId = RaggedCloak };
        CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left, defense);
        SetAttacking(attacker);

        _combat.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage + 8f - 8f - 2f, hit.Amount, 3);
    }

    [Fact]
    public void FlatDefenseNeverDropsALandedHitBelowOne()
    {
        EquipmentComponent weapon = new() { MainHandItemId = RustyBlade };
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right, weapon);
        EquipmentComponent defense = new() { OffHandItemId = TowerShield };
        CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left, defense);
        SetAttacking(attacker);

        _combat.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(MeleeCombatSystem.MinimumLandedDamage, hit.Amount, 3);
    }

    [Fact]
    public void ParriedHitIsNotReducedToTheFloorItIsCancelled()
    {
        EquipmentComponent weapon = new() { MainHandItemId = RustyBlade };
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right, weapon);
        EquipmentComponent defense = new() { OffHandItemId = IronShield };
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left, defense);
        ref DefenseComponent targetDefense = ref _entities.GetPool<DefenseComponent>().Get(target);
        targetDefense.IsBlocking = true;
        targetDefense.ParryWindowRemaining = 0.2f;
        SetAttacking(attacker);

        _combat.Update(FrameTime);

        Assert.Empty(_damageEvents);
        Assert.Equal(100f, HealthOf(target), 3);
    }

    [Fact]
    public void EquippingACrossbowUpdatesTheRangedWeapon()
    {
        InventoryService service = new(_entities, _items);
        int hunter = CreateRangedHunter(ownedItems: WitchHunterCrossbow);

        Assert.True(service.EquipItem(hunter, WitchHunterCrossbow));

        RangedWeaponComponent weapon = _entities.GetPool<RangedWeaponComponent>().Get(hunter);
        Assert.Equal("Crossbow", weapon.WeaponType);
        Assert.Equal(13f, weapon.Damage, 3);
        Assert.Equal(WitchHunterCrossbow, _entities.GetPool<EquipmentComponent>().Get(hunter).MainHandItemId);
    }

    [Fact]
    public void EquippingABowKeepsTheRangedWeaponInSync()
    {
        InventoryService service = new(_entities, _items);
        int hunter = CreateRangedHunter(ownedItems: HunterLongbow);

        Assert.True(service.EquipItem(hunter, HunterLongbow));

        RangedWeaponComponent weapon = _entities.GetPool<RangedWeaponComponent>().Get(hunter);
        Assert.Equal("Bow", weapon.WeaponType);
        Assert.Equal(11f, weapon.Damage, 3);
    }

    [Fact]
    public void EquippingAMeleeWeaponLeavesTheRangedWeaponAlone()
    {
        InventoryService service = new(_entities, _items);
        int hunter = CreateRangedHunter(ownedItems: RustyBlade);
        _entities.GetPool<RangedWeaponComponent>().Get(hunter).Damage = 21f;

        Assert.True(service.EquipItem(hunter, RustyBlade));

        Assert.Equal(21f, _entities.GetPool<RangedWeaponComponent>().Get(hunter).Damage, 3);
    }

    [Fact]
    public void LanternCannotBeLitWithoutALanternInTheOffHand()
    {
        FakeInputSource source = new();
        List<LanternUnavailableEvent> notifications = new();
        _events.Subscribe<LanternUnavailableEvent>(notifications.Add);
        StealthSystem system = new(_entities, source.Input, _items, _events);
        int player = CreateStealthPlayer(new EquipmentComponent());

        Step(source, system, FrameTime, Keys.F);

        Assert.False(StealthOf(player).IsLanternLit);
        LanternUnavailableEvent notification = Assert.Single(notifications);
        Assert.Equal(LanternUnavailableReason.NotEquipped, notification.Reason);
    }

    [Fact]
    public void PressingLanternWithAShieldEquippedPublishesANotEquippedNotification()
    {
        FakeInputSource source = new();
        List<LanternUnavailableEvent> notifications = new();
        _events.Subscribe<LanternUnavailableEvent>(notifications.Add);
        StealthSystem system = new(_entities, source.Input, _items, _events);
        int player = CreateStealthPlayer(new EquipmentComponent { OffHandItemId = IronShield });

        Step(source, system, FrameTime, Keys.F);

        Assert.False(StealthOf(player).IsLanternLit);
        LanternUnavailableEvent notification = Assert.Single(notifications);
        Assert.Equal(LanternUnavailableReason.NotEquipped, notification.Reason);
    }

    [Fact]
    public void LanternCanBeLitWhenItIsTheEquippedOffHand()
    {
        FakeInputSource source = new();
        StealthSystem system = new(_entities, source.Input, _items);
        int player = CreateStealthPlayer(new EquipmentComponent { OffHandItemId = Lantern });

        Step(source, system, FrameTime, Keys.F);

        Assert.True(StealthOf(player).IsLanternLit);
        Assert.Equal(StealthComponent.LanternLitVisibilityMultiplier, StealthOf(player).VisibilityMultiplier, 3);
    }

    [Theory]
    [InlineData(IronShield)]
    [InlineData("")]
    public void SwappingTheLanternOutPutsTheLightOut(string replacementOffHand)
    {
        FakeInputSource source = new();
        StealthSystem system = new(_entities, source.Input, _items);
        int player = CreateStealthPlayer(new EquipmentComponent { OffHandItemId = Lantern }, isLanternLit: true);

        _entities.GetPool<EquipmentComponent>().Get(player).OffHandItemId = replacementOffHand;
        Step(source, system, FrameTime);

        Assert.False(StealthOf(player).IsLanternLit);
        Assert.Equal(StealthComponent.LanternUnlitVisibilityMultiplier, StealthOf(player).VisibilityMultiplier, 3);
    }

    [Fact]
    public void AStillEquippedLanternKeepsBurning()
    {
        FakeInputSource source = new();
        StealthSystem system = new(_entities, source.Input, _items);
        int player = CreateStealthPlayer(new EquipmentComponent { OffHandItemId = Lantern }, isLanternLit: true);

        Step(source, system, FrameTime);

        Assert.True(StealthOf(player).IsLanternLit);
    }

    [Fact]
    public void EquippingATwoHandedBowPutsTheLanternOut()
    {
        FakeInputSource source = new();
        StealthSystem system = new(_entities, source.Input, _items);
        int player = CreateStealthPlayer(new EquipmentComponent { OffHandItemId = Lantern }, isLanternLit: true);
        _entities.GetPool<InventoryComponent>().Get(player).Items.Add(new InventorySlot(HunterLongbow, 1));
        InventoryService service = new(_entities, _items);

        Assert.True(service.EquipItem(player, HunterLongbow));
        Assert.Equal(string.Empty, _entities.GetPool<EquipmentComponent>().Get(player).OffHandItemId);

        Step(source, system, FrameTime);

        Assert.False(StealthOf(player).IsLanternLit);
        Assert.Equal(StealthComponent.LanternUnlitVisibilityMultiplier, StealthOf(player).VisibilityMultiplier, 3);
    }

    private int CreateCombatant(
        Vector2 position,
        Faction faction,
        Vector2 facing,
        EquipmentComponent? equipment = null)
    {
        int entity = _entities.CreateEntity();

        _entities.AddComponent(entity, new TransformComponent(position, facing));
        _entities.AddComponent(entity, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(entity, new VelocityComponent(100f));
        _entities.AddComponent(entity, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        _entities.AddComponent(entity, new FactionComponent(faction));
        _entities.AddComponent(entity, new DefenseComponent(DefensiveStyle.ParryBlock));

        if (equipment.HasValue)
        {
            _entities.AddComponent(entity, equipment.Value);
        }

        return entity;
    }

    private int CreateRangedHunter(string ownedItems)
    {
        int hunter = _entities.CreateEntity();

        _entities.AddComponent(hunter, new TransformComponent(Vector2.Zero, _right));
        _entities.AddComponent(hunter, new StatsComponent("WitchHunter", DefensiveStyle.SnapShotDodge));
        _entities.AddComponent(hunter, new InventoryComponent());
        _entities.AddComponent(hunter, new EquipmentComponent());
        _entities.AddComponent(hunter, new RangedWeaponComponent(ProjectileSystem.BowWeaponType));

        _entities.GetPool<InventoryComponent>().Get(hunter).Items.Add(new InventorySlot(ownedItems, 1));
        return hunter;
    }

    private int CreateStealthPlayer(EquipmentComponent equipment, bool isLanternLit = false)
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        _entities.AddComponent(player, new VelocityComponent(180f));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new FactionComponent(Faction.Player));
        _entities.AddComponent(player, new StatsComponent("Stalker", DefensiveStyle.Shadowstep)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        _entities.AddComponent(player, new StealthComponent(isLanternLit));
        _entities.AddComponent(player, new InventoryComponent());
        _entities.AddComponent(player, equipment);

        return player;
    }

    private void SetAttacking(int entity)
    {
        ref ActionStateComponent action = ref _entities.GetPool<ActionStateComponent>().Get(entity);
        action.CurrentState = ActionState.Attacking;
        action.CurrentPhase = ActionPhase.Active;
        action.HasHitThisSwing = false;
    }

    private float HealthOf(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity).CurrentHealth;
    }

    private StealthComponent StealthOf(int entity)
    {
        return _entities.GetPool<StealthComponent>().Get(entity);
    }

    private static void Step(FakeInputSource source, StealthSystem system, float dt, params Keys[] keys)
    {
        source.Keyboard = new KeyboardState(keys);
        source.Input.Update();
        system.Update(dt);
    }

    private static Dictionary<string, ItemDefinition> CreateItems()
    {
        return new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            [RustyBlade] = Item(RustyBlade, ItemType.Weapon, WeaponType.Sword, damage: 8f),
            [HunterLongbow] = Item(HunterLongbow, ItemType.Weapon, WeaponType.Bow, damage: 11f),
            [WitchHunterCrossbow] = Item(WitchHunterCrossbow, ItemType.Weapon, WeaponType.Crossbow, damage: 13f),
            [IronShield] = Item(IronShield, ItemType.OffHand, WeaponType.Shield, defense: 8f),
            [TowerShield] = Item(TowerShield, ItemType.OffHand, WeaponType.Shield, defense: 100f),
            [Lantern] = Item(Lantern, ItemType.OffHand, WeaponType.Lantern),
            [RaggedCloak] = Item(RaggedCloak, ItemType.Armor, WeaponType.None, defense: 2f),
        };
    }

    private static ItemDefinition Item(
        string id,
        ItemType type,
        WeaponType weaponType,
        float damage = 0f,
        float defense = 0f)
    {
        return new ItemDefinition
        {
            Id = id,
            NameKey = "item." + id + ".name",
            DescriptionKey = "item." + id + ".description",
            Type = type,
            WeaponType = weaponType,
            Damage = damage,
            Defense = defense,
        };
    }

    private sealed class FakeInputSource : IInputSource
    {
        public InputService Input { get; }

        public KeyboardState Keyboard { get; set; }

        public MouseState Mouse { get; set; }

        public GamePadState GamePad { get; set; }

        public FakeInputSource()
        {
            Input = new InputService(this);
        }

        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = Keyboard,
                Mouse = Mouse,
                GamePad = GamePad,
            };
        }
    }
}
