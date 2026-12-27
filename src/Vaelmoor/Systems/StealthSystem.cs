using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Stealth, perception and Lantern/Dread trade-off (T3.4, T15.6).
/// <para>
/// Toggles the lantern, derives the noise level and visibility multiplier, and feeds the vision cone and hearing
/// radius of every enemy's <see cref="DetectionComponent"/>. An unlit lantern halves the visibility-adjacent detection
/// footprint, so extinguishing the lantern is the single stealth switch. Awareness fills up while the player is
/// visible or audible and decays otherwise; at <see cref="DetectionComponent.MaxAwareness"/> the enemy switches its
/// <see cref="AIComponent"/> to <see cref="AIState.Chase"/> and drops its unaware flag, so a stealth opener still
/// earns backstab damage (<see cref="FactionComponent.IsUnaware"/>).
/// </para>
/// <para>
/// A lit lantern exposes nearby <see cref="Faction.HostileMonster"/> entities to <see cref="LanternDamageMultiplier"/>
/// damage, lets Dread decay and burns the finite <see cref="StatsComponent.LanternFuel"/> of the flask (T6.4). An
/// empty flask puts the light out by itself. An unlit lantern in a <see cref="ZoneKind.Dark"/> zone lets Dread rise;
/// the Dread band then scales stamina regeneration (<see cref="DreadThreshold.Rattled"/>,
/// <see cref="DreadThreshold.Terrified"/>) and, at maximum Dread, attracts nearby monsters.
/// </para>
/// <para>
/// Runs after <see cref="AISystem"/> and before <see cref="ActionStateSystem"/> in the deterministic order.
/// Writes only component pools and iterates spans, so it allocates nothing per frame.
/// </para>
/// </summary>
public sealed class StealthSystem : ISystem
{
    /// <summary>Damage multiplier applied to an exposed monster while the lantern is lit.</summary>
    public const float LanternDamageMultiplier = 1.25f;

    /// <summary>Radius in pixels in which a lit lantern exposes monster weaknesses.</summary>
    public const float LanternWeaknessRadius = 220f;

    /// <summary>Dread removed per second while the lantern is lit.</summary>
    public const float DreadDecayPerSecond = 4f;

    /// <summary>Dread gained per second in a dark zone while the lantern is unlit.</summary>
    public const float DreadRisePerSecond = 6f;

    /// <summary>Dread gain multiplier while the lantern is unlit in a subterranean zone (T18.2).</summary>
    public const float SubterraneanDreadMultiplier = 1.75f;

    /// <summary>Lantern oil burnt per second while the lantern is lit (T6.4).</summary>
    public const float LanternFuelDrainPerSecond = 1.2f;

    /// <summary>Oil drain multiplier while a <c>BrazierWick</c> is carried in the inventory (T18.3).</summary>
    public const float BrazierWickDrainMultiplier = 0.8f;

    /// <summary>Inventory item id of the Crypt Warden passive lantern upgrade (T18.3).</summary>
    public const string BrazierWickItemId = "BrazierWick";

    /// <summary>Burn damage per second dealt to nearby monsters by a lantern relic (T8.4).</summary>
    public const float LanternBurnDamagePerSecond = 4f;

    /// <summary>Dread at which the player becomes <see cref="DreadThreshold.Rattled"/>.</summary>
    public const float RattledDreadThreshold = 50f;

    /// <summary>Dread at which the player becomes <see cref="DreadThreshold.Terrified"/>.</summary>
    public const float TerrifiedDreadThreshold = 80f;

    /// <summary>Stamina regeneration multiplier while <see cref="DreadThreshold.Rattled"/>: -25%.</summary>
    public const float RattledStaminaRegenMultiplier = 0.75f;

    /// <summary>Stamina regeneration multiplier while <see cref="DreadThreshold.Terrified"/>: -50%.</summary>
    public const float TerrifiedStaminaRegenMultiplier = 0.5f;

    /// <summary>Incoming damage multiplier while <see cref="DreadThreshold.Terrified"/>: +15%.</summary>
    public const float TerrifiedIncomingDamageMultiplier = 1.15f;

    /// <summary>Radius in pixels in which maximum Dread attracts monsters.</summary>
    public const float DreadAttractRadius = 320f;

    /// <summary>Awareness per second gained by a player in full view at the closest range.</summary>
    public const float VisionAwarenessPerSecond = 120f;

    /// <summary>Awareness per second gained through the hearing radius.</summary>
    public const float HearingAwarenessPerSecond = 80f;

    /// <summary>Awareness lost per second without any sight or sound stimulus.</summary>
    public const float AwarenessDecayPerSecond = 30f;

    /// <summary>Share of the vision gain kept at the very edge of the effective vision range.</summary>
    public const float VisionProximityFloor = 0.5f;

    /// <summary>Duration in seconds of the thrown LanternFlare light (T7.6).</summary>
    public const float LanternFlareDuration = 6f;

    /// <summary>Radius in pixels of the LanternFlare light and burn zone (T7.6).</summary>
    public const float LanternFlareRadius = 240f;

    /// <summary>Damage per second LanternFlare deals to hostile monsters inside its radius (T7.6).</summary>
    public const float LanternFlareDamagePerSecond = 5f;

    /// <summary>NightEyes multiplies the unlit light radius by this factor: 90px becomes 135px (T7.6).</summary>
    public const float NightEyesUnlitRadiusMultiplier = 1.5f;

    /// <summary>NightEyes multiplies the Dread gain in dark zones by this factor: 25% slower (T7.6).</summary>
    public const float NightEyesDreadGainMultiplier = 0.75f;

    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<DetectionComponent> _detections;
    private readonly ComponentPool<AIComponent> _ais;
    private readonly ComponentPool<FactionComponent> _factions;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly EntityManager _entities;
    private readonly ComponentPool<EquipmentComponent> _equipments;
    private readonly ComponentPool<SkillComponent> _skills;
    private readonly ComponentPool<ThrownLanternComponent> _thrownLanterns;
    private readonly ComponentPool<DreadTotemComponent> _totems;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;
    private readonly IReadOnlyDictionary<string, RelicDefinition> _relics;
    private readonly InputService _input;
    private readonly EventBus? _events;
    private readonly BestiaryService? _bestiary;
    private float _lanternBurnAccumulator;

    /// <summary>
    /// Creates the system. With the optional <paramref name="items"/> catalogue the lantern can only be lit while a
    /// <see cref="WeaponType.Lantern"/> sits in the off-hand slot, and it goes out as soon as the lantern is put away.
    /// </summary>
    public StealthSystem(
        EntityManager entities,
        InputService input,
        IReadOnlyDictionary<string, ItemDefinition>? items = null,
        EventBus? events = null,
        IReadOnlyDictionary<string, RelicDefinition>? relics = null,
        BestiaryService? bestiary = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(input);

        _entities = entities;
        _players = entities.GetPool<PlayerTagComponent>();
        _stealths = entities.GetPool<StealthComponent>();
        _detections = entities.GetPool<DetectionComponent>();
        _ais = entities.GetPool<AIComponent>();
        _factions = entities.GetPool<FactionComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _equipments = entities.GetPool<EquipmentComponent>();
        _skills = entities.GetPool<SkillComponent>();
        _thrownLanterns = entities.GetPool<ThrownLanternComponent>();
        _totems = entities.GetPool<DreadTotemComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _items = items;
        _relics = relics ?? RelicCatalog.Default;
        _input = input;
        _events = events;
        _bestiary = bestiary;
    }

    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);

        ClearLanternExposure();

        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            UpdatePlayer(players[i], step);
        }

        UpdateThrownLanterns(step);

        if (TryGetLivingPlayer(out int player, out Vector2 playerPosition, out StealthComponent stealth))
        {
            UpdateDetection(player, playerPosition, in stealth, step);
        }
    }

    /// <summary>Toggles the lantern, then refreshes visibility, noise, Dread and lantern exposure.</summary>
    private void UpdatePlayer(int player, float dt)
    {
        if (!_stealths.Contains(player) || IsDead(player))
        {
            return;
        }

        ref StealthComponent stealth = ref _stealths.Get(player);

        bool canLightLantern = CanLightLantern(player) && !HasThrownLantern(player);

        if (HasThrownLantern(player))
        {
            stealth.IsLanternLit = false;
        }
        else if (!canLightLantern)
        {
            // A shield, an empty hand or a two-handed bow pushes the lantern into the pack, so the light goes out.
            if (_input.IsLanternPressed)
            {
                PublishLanternUnavailable(player, LanternUnavailableReason.NotEquipped);
            }

            stealth.IsLanternLit = false;
        }
        else if (_input.IsLanternPressed)
        {
            // An already burning lantern can always be put out; an empty flask cannot be lit again.
            if (stealth.IsLanternLit)
            {
                stealth.IsLanternLit = false;
            }
            else if (HasLanternFuel(player))
            {
                stealth.IsLanternLit = true;
            }
            else
            {
                PublishLanternUnavailable(player, LanternUnavailableReason.NoOil);
            }
        }

        if (_input.IsAbilityPressed)
        {
            if (HasThrownLantern(player))
            {
                RecallThrownLantern(player);
            }
            else
            {
                TryThrowLantern(player);
            }
        }

        BurnLanternFuel(player, ref stealth, dt);

        stealth.InvisibilityRemaining = MathF.Max(stealth.InvisibilityRemaining - dt, 0f);

        float visibility = stealth.InvisibilityRemaining > 0f
            ? 0f
            : stealth.IsLanternLit
                ? StealthComponent.LanternLitVisibilityMultiplier
                : StealthComponent.LanternUnlitVisibilityMultiplier;

        stealth.VisibilityMultiplier = visibility;

        stealth.NoiseLevel = _input.MoveDirection.LengthSquared() > 0f
            ? StealthComponent.MovingNoiseLevel
            : StealthComponent.IdleNoiseLevel;

        UpdateDread(player, ref stealth, dt);
        ExposeNearbyMonsters(player, in stealth, dt);
    }

    /// <summary>
    /// True when the player may carry light: without item data or without an <see cref="EquipmentComponent"/> the
    /// legacy behaviour is kept, otherwise the off-hand slot must hold a lantern.
    /// </summary>
    private bool CanLightLantern(int player)
    {
        if (_items is null || !_equipments.TryGet(player, out EquipmentComponent equipment))
        {
            return true;
        }

        return _items.TryGetValue(equipment.OffHandItemId ?? string.Empty, out ItemDefinition? offHand)
            && offHand.WeaponType == WeaponType.Lantern;
    }

    /// <summary>True when the flask still holds oil, or when there is no stats component to track it.</summary>
    private bool HasLanternFuel(int player)
    {
        return !_stats.Contains(player) || _stats.Get(player).LanternFuel > 0f;
    }

    /// <summary>
    /// Burns the lantern oil of a lit lantern and puts the light out as soon as the flask is empty (T6.4).
    /// An entity without stats keeps the legacy unlimited light.
    /// </summary>
    private void BurnLanternFuel(int player, ref StealthComponent stealth, float dt)
    {
        if (!stealth.IsLanternLit || !_stats.Contains(player))
        {
            return;
        }

        ref StatsComponent stats = ref _stats.Get(player);
        float drain = LanternFuelDrainPerSecond * dt;
        float efficiency = stats.LanternFuelEfficiencyMultiplier;

        if (_bestiary is not null && _zones.TryGet(player, out ZoneComponent fuelZone))
        {
            efficiency *= _bestiary.GetZoneLanternFuelEfficiencyMultiplier(fuelZone.ZoneId);
        }

        if (efficiency > 0f)
        {
            drain /= efficiency;
        }

        if (RelicCatalog.TryGetEquipped(_relics, _inventories, player, out RelicDefinition relic)
            && relic.LanternFuelConsumptionMultiplier > 0f)
        {
            drain *= relic.LanternFuelConsumptionMultiplier;
        }

        if (CarriesBrazierWick(player))
        {
            drain *= BrazierWickDrainMultiplier;
        }

        stats.LanternFuel = MathF.Max(stats.LanternFuel - drain, 0f);

        if (stats.LanternFuel <= 0f)
        {
            stats.LanternFuel = 0f;
            stealth.IsLanternLit = false;
            PublishLanternUnavailable(player, LanternUnavailableReason.NoOil);
        }
    }

    /// <summary>
    /// True when the player's inventory carries a Brazier Wick (T18.3). Scans the slot list in place with no
    /// allocation so the lantern burn path stays zero-GC.
    /// </summary>
    private bool CarriesBrazierWick(int player)
    {
        if (!_inventories.TryGet(player, out InventoryComponent inventory))
        {
            return false;
        }

        System.Collections.Generic.List<InventorySlot> slots = inventory.Items;

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Quantity > 0
                && string.Equals(slots[i].ItemId, BrazierWickItemId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void PublishLanternUnavailable(int player, LanternUnavailableReason reason)
    {
        _events?.Publish(new LanternUnavailableEvent(player, GetPositionOrZero(player), reason));
    }

    /// <summary>
    /// Dread band of a meter value (T6.4). <c>0..49</c> is Composed, <c>50..79</c> Rattled and <c>80..100</c> Terrified.
    /// </summary>
    public static DreadThreshold GetDreadThreshold(float dread)
    {
        if (dread >= TerrifiedDreadThreshold)
        {
            return DreadThreshold.Terrified;
        }

        return dread >= RattledDreadThreshold ? DreadThreshold.Rattled : DreadThreshold.Composed;
    }

    /// <summary>Stamina regeneration multiplier of a Dread band: 1.0, 0.75 or 0.5.</summary>
    public static float GetStaminaRegenMultiplier(DreadThreshold threshold)
    {
        return threshold switch
        {
            DreadThreshold.Rattled => RattledStaminaRegenMultiplier,
            DreadThreshold.Terrified => TerrifiedStaminaRegenMultiplier,
            _ => 1f,
        };
    }

    /// <summary>Incoming damage multiplier of a Dread value: 1.15 at Terrified, 1.0 otherwise (T6.4).</summary>
    public static float GetIncomingDamageMultiplier(float dread)
    {
        return GetDreadThreshold(dread) == DreadThreshold.Terrified ? TerrifiedIncomingDamageMultiplier : 1f;
    }

    /// <summary>Resets the exposure flag of every entity, so a lantern that went out stops granting bonus damage.</summary>
    private void ClearLanternExposure()
    {
        ReadOnlySpan<int> entities = _stats.Entities;

        for (int i = 0; i < entities.Length; i++)
        {
            _stats.Get(entities[i]).IsLanternExposed = false;
        }
    }

    /// <summary>
    /// Lit lantern: Dread decays. Unlit lantern in a dark zone: Dread rises. The resulting Dread band scales the
    /// stamina regeneration and is announced on the <see cref="DreadThresholdChangedEvent"/>; at maximum Dread the
    /// player attracts nearby monsters (T6.4).
    /// </summary>
    public bool TryThrowLantern(int player)
    {
        if (!_entities.IsAlive(player)
            || !_stealths.Contains(player)
            || !_skills.Contains(player)
            || !_transforms.Contains(player))
        {
            return false;
        }

        ref SkillComponent skills = ref _skills.Get(player);

        if (skills.GetRank("LanternFlare") <= 0)
        {
            return false;
        }

        ref StealthComponent stealth = ref _stealths.Get(player);

        if (!stealth.IsLanternLit)
        {
            return false;
        }

        if (HasThrownLantern(player))
        {
            return false;
        }

        int lantern = _entities.CreateEntity();
        _entities.AddComponent(lantern, new TransformComponent(_transforms.Get(player).Position));
        _entities.AddComponent(lantern, new ThrownLanternComponent(player, LanternFlareDuration, LanternFlareRadius, LanternFlareDamagePerSecond));

        stealth.IsLanternLit = false;
        return true;
    }

    /// <summary>Picks the thrown LanternFlare back up and relights it when the flask still has oil (T7.6).</summary>
    private void RecallThrownLantern(int player)
    {
        ReadOnlySpan<int> lanterns = _thrownLanterns.Entities;

        for (int i = lanterns.Length - 1; i >= 0; i--)
        {
            int lantern = lanterns[i];

            if (_thrownLanterns.Get(lantern).OwnerId == player)
            {
                _entities.DestroyEntity(lantern);
            }
        }

        if (_stealths.Contains(player)
            && CanLightLantern(player)
            && HasLanternFuel(player))
        {
            _stealths.Get(player).IsLanternLit = true;
        }
    }

    private bool HasThrownLantern(int player)
    {
        ReadOnlySpan<int> lanterns = _thrownLanterns.Entities;

        for (int i = 0; i < lanterns.Length; i++)
        {
            if (_thrownLanterns.Get(lanterns[i]).OwnerId == player
                && _thrownLanterns.Get(lanterns[i]).Remaining > 0f)
            {
                return true;
            }
        }

        return false;
    }

    private void UpdateThrownLanterns(float dt)
    {
        ReadOnlySpan<int> lanterns = _thrownLanterns.Entities;

        for (int i = lanterns.Length - 1; i >= 0; i--)
        {
            int lantern = lanterns[i];

            if (!_transforms.Contains(lantern))
            {
                _entities.DestroyEntity(lantern);
                continue;
            }

            ref ThrownLanternComponent data = ref _thrownLanterns.Get(lantern);
            data.Remaining = MathF.Max(data.Remaining - dt, 0f);
            Vector2 position = _transforms.Get(lantern).Position;
            float radiusSquared = data.Radius * data.Radius;

            ReadOnlySpan<int> factions = _factions.Entities;
            ReadOnlySpan<FactionComponent> factionComponents = _factions.Components;

            for (int j = 0; j < factions.Length; j++)
            {
                int monster = factions[j];

                if (factionComponents[j].Faction != Faction.HostileMonster
                    || !_transforms.Contains(monster)
                    || !_stats.Contains(monster))
                {
                    continue;
                }

                if (Vector2.DistanceSquared(position, _transforms.Get(monster).Position) > radiusSquared)
                {
                    continue;
                }

                ref StatsComponent monsterStats = ref _stats.Get(monster);

                if (monsterStats.CurrentHealth <= 0f)
                {
                    continue;
                }

                float damage = MathF.Min(data.DamagePerSecond * dt, monsterStats.CurrentHealth);
                monsterStats.CurrentHealth = MathF.Max(monsterStats.CurrentHealth - damage, 0f);
                monsterStats.IsLanternExposed = true;

                if (damage > 0f)
                {
                    _events?.Publish(new DamageDealtEvent(data.OwnerId, monster, damage, false, Vector2.Zero));
                }

                if (monsterStats.CurrentHealth <= 0f)
                {
                    _events?.Publish(new EntityDiedEvent(monster, data.OwnerId));
                }
            }

            if (data.Remaining <= 0f)
            {
                _entities.DestroyEntity(lantern);
            }
        }
    }

    private void UpdateDread(int player, ref StealthComponent stealth, float dt)
    {
        if (!_stats.Contains(player))
        {
            return;
        }

        ref StatsComponent stats = ref _stats.Get(player);
        bool wasAtMaxDread = stats.CurrentDread >= StatsComponent.MaxDread;
        DreadThreshold previousThreshold = GetDreadThreshold(stats.CurrentDread);
        float dread = stats.CurrentDread;

        if (stealth.IsLanternLit)
        {
            float decay = DreadDecayPerSecond;

            if (_bestiary is not null && _zones.TryGet(player, out ZoneComponent litZone))
            {
                decay *= _bestiary.GetZoneLanternDreadDecayMultiplier(litZone.ZoneId);
            }

            dread -= decay * dt;
        }
        else if (IsDarkZone(player))
        {
            float rise = DreadRisePerSecond * dt;

            if (IsSubterraneanZone(player))
            {
                rise *= SubterraneanDreadMultiplier;
            }

            if (_skills.TryGet(player, out SkillComponent playerSkills) && playerSkills.GetRank("NightEyes") > 0)
            {
                rise *= NightEyesDreadGainMultiplier;
            }

            if (_stats.Contains(player))
            {
                rise *= MathF.Max(_stats.Get(player).DreadAccumulationMultiplier, 0f);
            }

            if (_bestiary is not null && _zones.TryGet(player, out ZoneComponent darkZone))
            {
                rise *= _bestiary.GetZoneDreadRiseMultiplier(darkZone.ZoneId);

                if (stats.LanternFuel <= 0f)
                {
                    rise *= _bestiary.GetZoneDryLanternDreadMultiplier(darkZone.ZoneId);
                }
            }

            if (RelicCatalog.TryGetEquipped(_relics, _inventories, player, out RelicDefinition dreadRelic)
                && dreadRelic.DreadGainMultiplierWhenExtinguished > 0f)
            {
                rise *= dreadRelic.DreadGainMultiplierWhenExtinguished;
            }

            dread += rise;
        }

        dread += DreadTotemAuraGain(player, dt);

        float minDread = _stats.Contains(player) ? _stats.Get(player).MinDreadFloor : 0f;
        stats.CurrentDread = Math.Clamp(dread, minDread, StatsComponent.MaxDread);

        DreadThreshold threshold = GetDreadThreshold(stats.CurrentDread);
        stats.StaminaRegenMultiplier = GetStaminaRegenMultiplier(threshold);

        if (threshold != previousThreshold)
        {
            _events?.Publish(new DreadThresholdChangedEvent(player, GetPositionOrZero(player), previousThreshold, threshold));
        }

        bool atMaxDread = stats.CurrentDread >= StatsComponent.MaxDread;

        if (atMaxDread)
        {
            if (!wasAtMaxDread)
            {
                _events?.Publish(new DreadMaxReachedEvent(player, GetPositionOrZero(player)));
            }

            AttractMonsters(player);
        }
    }

    /// <summary>
    /// Dread added by every living Dread Totem whose aura contains the player (T17.1). A totem at 0 health or a
    /// destroyed totem entity stops radiating at once.
    /// </summary>
    private float DreadTotemAuraGain(int player, float dt)
    {
        if (!_transforms.Contains(player))
        {
            return 0f;
        }

        Vector2 playerPosition = _transforms.Get(player).Position;
        float gain = 0f;
        ReadOnlySpan<int> totems = _totems.Entities;

        for (int i = 0; i < totems.Length; i++)
        {
            int totem = totems[i];

            if (!_transforms.Contains(totem) || !_stats.Contains(totem) || _stats.Get(totem).CurrentHealth <= 0f)
            {
                continue;
            }

            DreadTotemComponent aura = _totems.Get(totem);
            float radius = MathF.Max(aura.AuraRadius, 0f);

            if (Vector2.DistanceSquared(playerPosition, _transforms.Get(totem).Position) <= radius * radius)
            {
                gain += MathF.Max(aura.DreadPerSecond, 0f) * dt;
            }
        }

        return gain;
    }

    private Vector2 GetPositionOrZero(int entity)
    {
        return _transforms.TryGet(entity, out TransformComponent transform) ? transform.Position : Vector2.Zero;
    }

    private bool IsDarkZone(int player)
    {
        return _zones.TryGet(player, out ZoneComponent zone) && zone.Kind == ZoneKind.Dark;
    }

    private bool IsSubterraneanZone(int player)
    {
        return _zones.TryGet(player, out ZoneComponent zone) && zone.IsSubterranean;
    }

    /// <summary>
    /// Marks every <see cref="Faction.HostileMonster"/> inside the lantern radius as exposed to bonus damage. A relic
    /// with <see cref="RelicDefinition.LanternBurnsNearby"/> also burns those monsters for whole points of damage.
    /// </summary>
    private void ExposeNearbyMonsters(int player, in StealthComponent stealth, float dt)
    {
        if (!stealth.IsLanternLit || !_transforms.Contains(player))
        {
            return;
        }

        bool burnsNearby = RelicCatalog.TryGetEquipped(_relics, _inventories, player, out RelicDefinition relic)
            && relic.LanternBurnsNearby;
        int burnDamage = 0;

        if (burnsNearby && dt > 0f)
        {
            _lanternBurnAccumulator += LanternBurnDamagePerSecond * dt;
            burnDamage = (int)_lanternBurnAccumulator;

            if (burnDamage > 0)
            {
                _lanternBurnAccumulator -= burnDamage;
            }
        }

        Vector2 playerPosition = _transforms.Get(player).Position;
        float radiusSquared = LanternWeaknessRadius * LanternWeaknessRadius;

        ReadOnlySpan<int> factionEntities = _factions.Entities;
        ReadOnlySpan<FactionComponent> factions = _factions.Components;

        for (int i = 0; i < factionEntities.Length; i++)
        {
            if (factions[i].Faction != Faction.HostileMonster)
            {
                continue;
            }

            int monster = factionEntities[i];

            if (!_transforms.Contains(monster) || !_stats.Contains(monster))
            {
                continue;
            }

            if (Vector2.DistanceSquared(playerPosition, _transforms.Get(monster).Position) > radiusSquared)
            {
                continue;
            }

            ref StatsComponent monsterStats = ref _stats.Get(monster);
            monsterStats.IsLanternExposed = true;

            if (burnDamage > 0 && monsterStats.CurrentHealth > 0f)
            {
                bool wasAlive = monsterStats.CurrentHealth > 0f;
                float actual = MathF.Min(burnDamage, monsterStats.CurrentHealth);
                monsterStats.CurrentHealth = MathF.Max(monsterStats.CurrentHealth - burnDamage, 0f);
                _events?.Publish(new DamageDealtEvent(player, monster, actual, isCrit: false, Vector2.Zero));

                if (wasAlive && monsterStats.CurrentHealth <= 0f)
                {
                    _events?.Publish(new EntityDiedEvent(monster, player));
                }
            }
        }
    }

    /// <summary>At maximum Dread every nearby monster switches to a chase on the player.</summary>
    private void AttractMonsters(int player)
    {
        if (!_transforms.Contains(player))
        {
            return;
        }

        Vector2 playerPosition = _transforms.Get(player).Position;
        float radiusSquared = DreadAttractRadius * DreadAttractRadius;

        ReadOnlySpan<int> factionEntities = _factions.Entities;
        ReadOnlySpan<FactionComponent> factions = _factions.Components;

        for (int i = 0; i < factionEntities.Length; i++)
        {
            if (factions[i].Faction != Faction.HostileMonster)
            {
                continue;
            }

            int monster = factionEntities[i];

            if (!_transforms.Contains(monster) || !_ais.Contains(monster))
            {
                continue;
            }

            if (Vector2.DistanceSquared(playerPosition, _transforms.Get(monster).Position) > radiusSquared)
            {
                continue;
            }

            ref AIComponent ai = ref _ais.Get(monster);
            ai.State = AIState.Chase;
            ai.TargetEntityId = player;
            ai.DecisionTimer = 0f;
        }
    }

    /// <summary>
    /// Fills or decays the awareness of every sensor. Vision uses the effective range scaled by visibility and the
    /// frontal cone; hearing uses the range scaled by the player's noise. Full awareness starts the chase.
    /// </summary>
    private void UpdateDetection(int player, Vector2 playerPosition, in StealthComponent stealth, float dt)
    {
        ReadOnlySpan<int> sensors = _detections.Entities;

        for (int i = 0; i < sensors.Length; i++)
        {
            int enemy = sensors[i];

            if (!_transforms.Contains(enemy) || !_ais.Contains(enemy) || !_factions.Contains(enemy))
            {
                continue;
            }

            ref DetectionComponent detection = ref _detections.Get(enemy);
            TransformComponent enemyTransform = _transforms.Get(enemy);
            float distanceSquared = Vector2.DistanceSquared(enemyTransform.Position, playerPosition);

            float gain = 0f;

            if (IsHeard(in detection, distanceSquared, stealth.NoiseLevel))
            {
                gain = HearingAwarenessPerSecond;
            }

            if (TryGetVisionFactor(in detection, in enemyTransform, playerPosition, stealth.VisibilityMultiplier, out float visionFactor))
            {
                gain = MathF.Max(gain, VisionAwarenessPerSecond * visionFactor);
            }

            detection.AwarenessMeter = gain > 0f
                ? MathF.Min(detection.AwarenessMeter + (gain * dt), DetectionComponent.MaxAwareness)
                : MathF.Max(detection.AwarenessMeter - (AwarenessDecayPerSecond * dt), 0f);

            ApplyAwarenessState(enemy, player, ref detection);
        }
    }

    private static bool IsHeard(in DetectionComponent detection, float distanceSquared, float noiseLevel)
    {
        float range = detection.HearingRange * MathF.Max(noiseLevel, 0f);
        return range > 0f && distanceSquared <= range * range;
    }

    /// <summary>
    /// True when the player is inside the visibility-scaled frontal cone. The factor combines the visibility
    /// multiplier with a proximity falloff, so a closer player raises awareness faster.
    /// </summary>
    private static bool TryGetVisionFactor(
        in DetectionComponent detection,
        in TransformComponent enemyTransform,
        Vector2 playerPosition,
        float visibilityMultiplier,
        out float factor)
    {
        factor = 0f;

        if (visibilityMultiplier <= 0f)
        {
            return false;
        }

        float range = detection.VisionRange * visibilityMultiplier;

        if (range <= 0f)
        {
            return false;
        }

        Vector2 toPlayer = playerPosition - enemyTransform.Position;
        float distanceSquared = toPlayer.LengthSquared();

        if (distanceSquared > range * range)
        {
            return false;
        }

        float distance = MathF.Sqrt(distanceSquared);

        if (distance > 0f)
        {
            Vector2 facing = NormalizeOrDown(enemyTransform.FacingDirection);

            if (Vector2.Dot(facing, toPlayer / distance) < detection.VisionAngleDot)
            {
                return false;
            }
        }

        float proximity = 1f - (VisionProximityFloor * (distance / range));
        factor = visibilityMultiplier * MathF.Max(proximity, 0f);
        return true;
    }

    /// <summary>
    /// Full awareness starts a chase on the player. Any partial awareness clears the unaware flag and records the
    /// suspicion; zero awareness makes the entity backstab-able again unless it is still chasing the player.
    /// </summary>
    private void ApplyAwarenessState(int enemy, int player, ref DetectionComponent detection)
    {
        ref AIComponent ai = ref _ais.Get(enemy);
        ref FactionComponent faction = ref _factions.Get(enemy);
        bool chasingPlayer = ai.TargetEntityId == player;

        if (detection.AwarenessMeter >= DetectionComponent.MaxAwareness)
        {
            detection.SuspectedTargetId = player;
            faction.IsUnaware = false;
            ai.TargetEntityId = player;
            ai.State = AIState.Chase;
            ai.DecisionTimer = 0f;
            return;
        }

        if (detection.AwarenessMeter > 0f)
        {
            detection.SuspectedTargetId = player;
            faction.IsUnaware = false;
            return;
        }

        detection.SuspectedTargetId = null;
        faction.IsUnaware = !chasingPlayer;
    }

    private bool TryGetLivingPlayer(out int player, out Vector2 position, out StealthComponent stealth)
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int candidate = players[i];

            if (!_transforms.Contains(candidate)
                || !_stealths.TryGet(candidate, out stealth)
                || IsDead(candidate))
            {
                continue;
            }

            player = candidate;
            position = _transforms.Get(candidate).Position;
            return true;
        }

        player = EntityManager.InvalidEntity;
        position = default;
        stealth = default;
        return false;
    }

    private bool IsDead(int entity)
    {
        return _stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f;
    }

    private static Vector2 NormalizeOrDown(Vector2 facing)
    {
        return facing.LengthSquared() > 0f ? Vector2.Normalize(facing) : new Vector2(0f, 1f);
    }
}
