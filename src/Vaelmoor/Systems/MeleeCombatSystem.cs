using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Directional melee combat. Every entity that reaches <see cref="ActionPhase.Active"/> while in
/// <see cref="ActionState.Attacking"/> sweeps its frontal cone once per swing
/// (<see cref="ActionStateComponent.HasHitThisSwing"/>) and damages hostile factions inside
/// <see cref="WeaponRange"/>. Damage scales with Strength and Dexterity, a backstab multiplies it by
/// <see cref="BackstabMultiplier"/>, and the hit applies a knockback impulse to the target's velocity.
/// Player hits also start a short hitstop and a camera micro-shake.
/// A hit that lands on an entity with a <see cref="DefenseComponent"/> is blocked, parried or evaded according to the
/// state that <see cref="DefenseSystem"/> wrote: a block scales the damage, a parry or invulnerability removes it.
/// Damage and death are announced through <see cref="DamageDealtEvent"/> and <see cref="EntityDiedEvent"/>, defended
/// hits through <see cref="HitDefendedEvent"/>; the system never calls another system or shows feedback itself
/// (AGENTS.md event-driven rule).
/// Runs after Collision and before Defense/Projectiles in the deterministic system order.
/// The target scan, hit buffer and event payloads allocate nothing per frame.
/// </summary>
public sealed class MeleeCombatSystem : ISystem
{
    /// <summary>Frontal cone rule from AGENTS.md: a target is inside the cone when the dot product is at least this value.</summary>
    public const float ConeDotThreshold = 0.5f;

    /// <summary>Targets facing the same way as the attacker have at least this dot product: the attacker is behind them.</summary>
    public const float BackstabFacingDotThreshold = 0.7f;

    /// <summary>Damage multiplier applied when the target is unaware or attacked from behind.</summary>
    public const float BackstabMultiplier = 1.5f;

    /// <summary>Placeholder melee reach in pixels until equipment supplies real weapon ranges (T4.1).</summary>
    public const float DefaultWeaponRange = 56f;

    /// <summary>Placeholder knockback impulse in pixels per second until equipment supplies real values (T4.1).</summary>
    public const float DefaultKnockbackForce = 220f;

    /// <summary>Placeholder base damage until equipment supplies real weapon damage (T4.1).</summary>
    public const float DefaultBaseDamage = 10f;

    /// <summary>Damage added per point of Strength until weapon scaling is data-driven (T4.1).</summary>
    public const float DefaultStrengthDamageScale = 0.5f;

    /// <summary>Damage added per point of Dexterity until weapon scaling is data-driven (T4.1).</summary>
    public const float DefaultDexterityDamageScale = 0.25f;

    /// <summary>Lowest damage a landed hit keeps after the flat armor and shield Defense is subtracted.</summary>
    public const float MinimumLandedDamage = 1f;

    /// <summary>Length of the hitstop that a player hit triggers, in seconds.</summary>
    public const float HitstopDuration = 0.04f;

    /// <summary>Camera micro-shake intensity used on player hits.</summary>
    public const float CameraShakeIntensity = 2f;

    /// <summary>Camera micro-shake duration used on player hits, in seconds.</summary>
    public const float CameraShakeDuration = 0.08f;

    /// <summary>
    /// Damage multiplier of a hit that lands on a raised directional guard (T7.1b). The guard absorbs most of the
    /// strike; the guard meter grows instead.
    /// </summary>
    public const float GuardDamageMultiplier = 0.2f;

    /// <summary>Recoil impulse in pixels per second that a clanging attacker gets pushed back with (T7.1b).</summary>
    public const float GuardRecoilForce = 90f;

    /// <summary>Duration in seconds of the VenomEdge backstab poison (T7.6).</summary>
    public const float VenomEdgeDuration = 4f;

    /// <summary>Poison damage per second of VenomEdge rank 1 (T7.6).</summary>
    public const float VenomEdgeDamageRank1 = 4f;

    /// <summary>Poison damage per second of VenomEdge rank 2 (T7.6).</summary>
    public const float VenomEdgeDamageRank2 = 7f;

    private const int InitialHitCapacity = 8;

    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<FactionComponent> _factions;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<DefenseComponent> _defenses;
    private readonly ComponentPool<EquipmentComponent> _equipments;
    private readonly ComponentPool<BurnComponent> _burns;
    private readonly ComponentPool<PoisonComponent> _poisons;
    private readonly ComponentPool<SkillComponent> _skills;
    private readonly ComponentPool<BossComponent> _bosses;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly ComponentPool<EliteAffixComponent> _affixes;
    private readonly BestiaryService? _bestiary;
    private readonly EntityManager _entities;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;
    private readonly IReadOnlyDictionary<string, RelicDefinition> _relics;
    private readonly EventBus _events;
    private readonly Camera2D? _camera;
    private readonly CombatTuningConfig _tuning;

    /// <summary>Optional accessibility assist runtime; scales enemy damage to the player live (T24.3).</summary>
    public AssistRuntime? Assist { get; set; }

    // Reused every swing; the list never reallocates once it has grown to the largest multi-hit swing.
    private readonly List<PendingHit> _pendingHits = new(InitialHitCapacity);

    /// <summary>
    /// Creates the system. The optional <paramref name="items"/> catalogue wires the equipped weapon damage and
    /// the equipped armor/shield Defense into the hit; without it the system keeps the fixed placeholder damage.
    /// </summary>
    public MeleeCombatSystem(
        EntityManager entities,
        EventBus events,
        Camera2D? camera = null,
        IReadOnlyDictionary<string, ItemDefinition>? items = null,
        IReadOnlyDictionary<string, RelicDefinition>? relics = null,
        CombatTuningConfig? combatConfig = null,
        BestiaryService? bestiary = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);

        _actions = entities.GetPool<ActionStateComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _factions = entities.GetPool<FactionComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _defenses = entities.GetPool<DefenseComponent>();
        _equipments = entities.GetPool<EquipmentComponent>();
        _burns = entities.GetPool<BurnComponent>();
        _poisons = entities.GetPool<PoisonComponent>();
        _skills = entities.GetPool<SkillComponent>();
        _bosses = entities.GetPool<BossComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _stealths = entities.GetPool<StealthComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _affixes = entities.GetPool<EliteAffixComponent>();
        _bestiary = bestiary;
        _entities = entities;
        _items = items;
        _relics = relics ?? RelicCatalog.Default;
        _events = events;
        _camera = camera;
        _tuning = combatConfig ?? DataLoader.CombatDefaults;

        WeaponRange = _tuning.Melee.DefaultWeaponRange;
        KnockbackForce = _tuning.Melee.DefaultKnockbackForce;
        BaseDamage = _tuning.Melee.DefaultBaseDamage;
        StrengthDamageScale = _tuning.Melee.DefaultStrengthDamageScale;
        DexterityDamageScale = _tuning.Melee.DefaultDexterityDamageScale;
    }

    /// <summary>Melee reach in pixels. Defaults to <see cref="DefaultWeaponRange"/>.</summary>
    public float WeaponRange { get; set; } = DefaultWeaponRange;

    /// <summary>Knockback impulse in pixels per second. Defaults to <see cref="DefaultKnockbackForce"/>.</summary>
    public float KnockbackForce { get; set; } = DefaultKnockbackForce;

    /// <summary>Damage before attribute scaling. Defaults to <see cref="DefaultBaseDamage"/>.</summary>
    public float BaseDamage { get; set; } = DefaultBaseDamage;

    /// <summary>Damage per point of Strength. Defaults to <see cref="DefaultStrengthDamageScale"/>.</summary>
    public float StrengthDamageScale { get; set; } = DefaultStrengthDamageScale;

    /// <summary>Damage per point of Dexterity. Defaults to <see cref="DefaultDexterityDamageScale"/>.</summary>
    public float DexterityDamageScale { get; set; } = DefaultDexterityDamageScale;

    /// <summary>Seconds left of the hitstop started by the last player hit. The game loop may freeze time while it is positive.</summary>
    public float HitstopRemaining { get; private set; }

    /// <summary>True while a player hit is still freezing the action.</summary>
    public bool IsHitstopActive => HitstopRemaining > 0f;

    public void Update(float dt)
    {
        AdvanceHitstop(dt);
        TickMeleeBuffs(dt);
        TickBurns(dt);
        TickPoisons(dt);

        ReadOnlySpan<int> attackers = _actions.Entities;

        for (int i = 0; i < attackers.Length; i++)
        {
            int attacker = attackers[i];
            ActionStateComponent state = _actions.Get(attacker);

            if (state.CurrentState != ActionState.Attacking
                || state.CurrentPhase != ActionPhase.Active
                || state.HasHitThisSwing)
            {
                continue;
            }

            if (!_transforms.Contains(attacker) || !_factions.Contains(attacker) || IsDead(attacker))
            {
                continue;
            }

            ResolveSwing(attacker);
        }
    }

    /// <summary>
    /// Evaluates one swing against every hostile entity, applies damage and knockback, then publishes the
    /// batched damage/death events. Returns <see langword="false"/> when the cone found no target, so the
    /// still-active swing can hit a target that walks in on a later frame. The swing is flagged as spent
    /// before any event handler runs, so a listener cannot make the same swing hit twice.
    /// </summary>
    private bool ResolveSwing(int attacker)
    {
        _pendingHits.Clear();

        TransformComponent attackerTransform = _transforms.Get(attacker);
        FactionComponent attackerFaction = _factions.Get(attacker);
        Vector2 facing = NormalizeOrDown(attackerTransform.FacingDirection);
        WeaponTiming weaponTiming = GetWeaponTiming(attacker);
        float reach = MathF.Max(weaponTiming.Reach, 0f);
        float reachSquared = reach * reach;
        float arcDot = weaponTiming.ArcDot;

        ReadOnlySpan<int> candidates = _factions.Entities;
        ReadOnlySpan<FactionComponent> factions = _factions.Components;

        for (int i = 0; i < candidates.Length; i++)
        {
            int target = candidates[i];

            if (target == attacker || !_transforms.Contains(target) || !_stats.Contains(target))
            {
                continue;
            }

            if (!attackerFaction.IsHostileTo(factions[i].Faction))
            {
                continue;
            }

            ref StatsComponent targetStats = ref _stats.Get(target);

            if (targetStats.CurrentHealth <= 0f)
            {
                continue;
            }

            TransformComponent targetTransform = _transforms.Get(target);
            Vector2 toTarget = targetTransform.Position - attackerTransform.Position;
            float distanceSquared = toTarget.LengthSquared();

            if (distanceSquared > reachSquared)
            {
                continue;
            }

            Vector2 hitDirection = distanceSquared > 0f
                ? Vector2.Normalize(toTarget)
                : facing;

            if (Vector2.Dot(facing, hitDirection) < arcDot)
            {
                continue;
            }

            bool isBackstab = factions[i].IsUnaware
                || Vector2.Dot(facing, NormalizeOrDown(targetTransform.FacingDirection)) > _tuning.Melee.BackstabFacingDotThreshold;

            float damage = CalculateDamage(attacker);

            if (isBackstab)
            {
                damage *= _tuning.Melee.BackstabMultiplier * (1f + GetWeaponBackstabBonus(attacker));
            }

            if (targetStats.IsLanternExposed || targetStats.IsIgnited)
            {
                damage *= StealthSystem.LanternDamageMultiplier;
            }

            if (_bosses.TryGet(target, out BossComponent bossData)
                && bossData.CurrentPhase >= 2
                && !bossData.IsWeakPointExposed)
            {
                damage *= BossSystem.AbyssalCarapaceDamageMultiplier;
            }

            if (factions[i].Faction == Faction.HostileMonster
                && _stats.TryGet(attacker, out StatsComponent monsterBonusStats))
            {
                damage *= MathF.Max(monsterBonusStats.MonsterDamageMultiplier, 0f);

                if (_bestiary is not null
                    && _players.Contains(attacker)
                    && _zones.TryGet(attacker, out ZoneComponent attackerZone))
                {
                    damage *= _bestiary.GetZoneMonsterDamageMultiplier(attackerZone.ZoneId);
                }
            }

            damage = MathF.Max(damage, 0f);

            DefenseOutcome outcome = EvaluateDefense(target, in targetTransform, hitDirection, ref damage, out float guardDamage);
            bool dealsDamage = outcome is DefenseOutcome.None or DefenseOutcome.Blocked or DefenseOutcome.Guarded;
            bool died = false;

            if (outcome == DefenseOutcome.Guarded && _velocities.Contains(attacker))
            {
                // A clanged strike bounces the attacker back, so a frontal guard visibly repels the swing.
                _velocities.Get(attacker).Velocity -= hitDirection * _tuning.Melee.GuardRecoilForce;
            }

            if (dealsDamage)
            {
                // Equipped shield and armor subtract flat Defense from a landed hit, but never below the floor.
                damage = MathF.Max(damage - CalculateEquipmentDefense(target), _tuning.Melee.MinimumLandedDamage);

                // A Terrified defender (Dread >= 80) takes 15% more damage (T6.4).
                damage *= StealthSystem.GetIncomingDamageMultiplier(targetStats.CurrentDread);

                if (_players.Contains(target) && !_players.Contains(attacker) && Assist is not null)
                {
                    damage *= Assist.EnemyDamageMultiplier;
                }

                targetStats.CurrentHealth = MathF.Max(targetStats.CurrentHealth - damage, 0f);
                died = targetStats.CurrentHealth <= 0f;
                ApplyWeaponIgnite(attacker, target, ref targetStats);

                if (isBackstab && _skills.TryGet(attacker, out SkillComponent attackerSkills))
                {
                    int venomRank = attackerSkills.GetRank("VenomEdge");

                    if (venomRank > 0)
                    {
                        float dps = venomRank >= 2 ? _tuning.Melee.VenomEdgeDamageRank2 : _tuning.Melee.VenomEdgeDamageRank1;
                        float remaining = _tuning.Melee.VenomEdgeDuration;
                        float pending = 0f;

                        if (_poisons.TryGet(target, out PoisonComponent existing))
                        {
                            remaining = MathF.Max(existing.Remaining, remaining);
                            dps = MathF.Max(existing.DamagePerSecond, dps);
                            pending = existing.PendingDamage;
                        }

                        _poisons.Add(target, new PoisonComponent(attacker, remaining, dps) { PendingDamage = pending });
                    }
                }

                if (_velocities.Contains(target))
                {
                    ref VelocityComponent targetVelocity = ref _velocities.Get(target);
                    targetVelocity.Velocity += hitDirection * KnockbackForce;
                }
            }

            _pendingHits.Add(new PendingHit(
                attacker,
                target,
                damage,
                isBackstab,
                hitDirection,
                died,
                outcome,
                guardDamage));
        }

        if (_pendingHits.Count == 0)
        {
            return false;
        }

        _actions.Get(attacker).HasHitThisSwing = true;

        if (_players.Contains(attacker) && AnyPendingHitDealsDamage())
        {
            TriggerPlayerHitFeedback();
        }

        PublishPendingHits();
        return true;
    }

    private bool AnyPendingHitDealsDamage()
    {
        for (int i = 0; i < _pendingHits.Count; i++)
        {
            DefenseOutcome outcome = _pendingHits[i].Outcome;

            if (outcome is DefenseOutcome.None or DefenseOutcome.Blocked or DefenseOutcome.Guarded)
            {
                return true;
            }
        }

        return false;
    }

    private void PublishPendingHits()
    {
        for (int i = 0; i < _pendingHits.Count; i++)
        {
            PendingHit hit = _pendingHits[i];

            if (hit.Outcome == DefenseOutcome.Guarded)
            {
                _events.Publish(new GuardClankEvent(hit.TargetId, hit.SourceId, hit.HitDirection, hit.GuardDamage));
            }
            else if (hit.Outcome != DefenseOutcome.None)
            {
                _events.Publish(new HitDefendedEvent(hit.TargetId, hit.SourceId, hit.Outcome));
            }

            if (hit.Outcome is DefenseOutcome.Parried or DefenseOutcome.Evaded)
            {
                continue;
            }

            // The directional melee rule reports its backstab flag as IsCrit; the floating text shows both labels.
            if (hit.IsCrit)
            {
                _events.Publish(new BackstabEvent(hit.SourceId, hit.TargetId));
            }

            _events.Publish(new DamageDealtEvent(hit.SourceId, hit.TargetId, hit.Amount, hit.IsCrit, hit.HitDirection));

            if (_players.Contains(hit.TargetId))
            {
                ApplyAffixLeech(hit.SourceId, hit.Amount);
                _events.Publish(new PlayerDamagedEvent(hit.TargetId, hit.Amount, hit.HitDirection));
            }

            if (hit.Died)
            {
                _events.Publish(new EntityDiedEvent(hit.TargetId, hit.SourceId));
            }
        }

        _pendingHits.Clear();
    }

    /// <summary>Heals a Leeching elite attacker for a capped fraction of the damage it just landed (T26.1).</summary>
    private void ApplyAffixLeech(int attacker, float damage)
    {
        if (!_affixes.TryGet(attacker, out EliteAffixComponent affix) || !_stats.TryGet(attacker, out StatsComponent attackerStats))
        {
            return;
        }

        float heal = AffixLoader.ComputeLeechHeal(damage, attackerStats.MaxHealth, in affix);

        if (heal > 0f && attackerStats.CurrentHealth > 0f)
        {
            attackerStats.CurrentHealth = MathF.Min(attackerStats.CurrentHealth + heal, attackerStats.MaxHealth);
        }
    }

    private float CalculateDamage(int attacker)
    {
        float damage = MathF.Max(BaseDamage, 0f);

        if (_equipments.TryGet(attacker, out EquipmentComponent equipment))
        {
            damage += GetEquippedItemDamage(equipment.MainHandItemId);
        }

        if (!_stats.Contains(attacker))
        {
            return damage;
        }

        ref readonly StatsComponent stats = ref _stats.Get(attacker);
        damage += MathF.Max(stats.Strength, 0) * StrengthDamageScale;
        damage += MathF.Max(stats.Dexterity, 0) * DexterityDamageScale;
        damage *= MathF.Max(stats.MeleeDamageMultiplier, 0f);
        damage *= MathF.Max(stats.AllDamageMultiplier, 0f);

        if (RelicCatalog.TryGetEquipped(_relics, _inventories, attacker, out RelicDefinition relic))
        {
            damage *= MathF.Max(relic.MeleeDamageMultiplier, 0f);
            bool lanternLit = _stealths.Contains(attacker) && _stealths.Get(attacker).IsLanternLit;
            damage *= RelicCatalog.GetLanternDreadDamageMultiplier(in relic, lanternLit, stats.CurrentDread);
        }

        return MathF.Max(damage, 0f);
    }

    /// <summary>
    /// Attack identity of the attacker (T26.2): the equipped weapon overrides windup, reach and arc, and every value
    /// the weapon leaves at zero keeps the combat tuning. Without a weapon the system-wide <see cref="WeaponRange"/>,
    /// the tuning timings and the tuning cone apply (T6.4).
    /// </summary>
    private WeaponTiming GetWeaponTiming(int attacker)
    {
        if (_equipments.TryGet(attacker, out EquipmentComponent equipment)
            && TryGetEquippedItem(equipment.MainHandItemId, out ItemDefinition item))
        {
            WeaponTiming weaponTiming = WeaponArchetype.Resolve(item, _tuning);
            float reach = item.Reach > 0f ? weaponTiming.Reach : WeaponRange;

            return new WeaponTiming(weaponTiming.Windup, weaponTiming.Active, weaponTiming.Recovery, reach, weaponTiming.ArcDot);
        }

        WeaponTiming fallback = WeaponArchetype.Resolve(null, _tuning);
        return new WeaponTiming(fallback.Windup, fallback.Active, fallback.Recovery, WeaponRange, fallback.ArcDot);
    }

    /// <summary>Extra backstab factor of the equipped weapon; <c>0</c> for the baseline multiplier (T6.4).</summary>
    private float GetWeaponBackstabBonus(int attacker)
    {
        if (_equipments.TryGet(attacker, out EquipmentComponent equipment)
            && TryGetEquippedItem(equipment.MainHandItemId, out ItemDefinition item))
        {
            return MathF.Max(item.BackstabBonus, 0f);
        }

        return 0f;
    }

    /// <summary>Counts down the temporary melee buffs and restores the baseline multiplier when they run out.</summary>
    private void TickMeleeBuffs(float dt)
    {
        float step = MathF.Max(dt, 0f);
        ReadOnlySpan<int> entities = _stats.Entities;

        for (int i = 0; i < entities.Length; i++)
        {
            ref StatsComponent stats = ref _stats.Get(entities[i]);

            if (stats.MeleeDamageBuffRemaining > 0f)
            {
                stats.MeleeDamageBuffRemaining -= step;

                if (stats.MeleeDamageBuffRemaining <= 0f)
                {
                    stats.MeleeDamageBuffRemaining = 0f;
                    stats.MeleeDamageMultiplier = 1f;
                }
            }

            if (stats.MonsterDamageBuffRemaining > 0f)
            {
                stats.MonsterDamageBuffRemaining -= step;

                if (stats.MonsterDamageBuffRemaining <= 0f)
                {
                    stats.MonsterDamageBuffRemaining = 0f;
                    stats.MonsterDamageMultiplier = 1f;
                }
            }

            if (stats.WeaponIgniteRemaining > 0f)
            {
                stats.WeaponIgniteRemaining -= step;

                if (stats.WeaponIgniteRemaining <= 0f)
                {
                    stats.WeaponIgniteRemaining = 0f;
                    stats.WeaponIgniteDamagePerSecond = 0f;
                    stats.WeaponIgniteBurnDuration = 0f;
                }
            }
        }
    }

    /// <summary>
    /// Applies or refreshes the Fire Oil burn on a target hit by an ignited attacker (T7.5). The longer remaining
    /// duration and the stronger burn win, so repeated hits keep the target burning without stacking forever.
    /// </summary>
    private void ApplyWeaponIgnite(int attacker, int target, ref StatsComponent targetStats)
    {
        if (!_stats.TryGet(attacker, out StatsComponent attackerStats)
            || attackerStats.WeaponIgniteRemaining <= 0f
            || attackerStats.WeaponIgniteBurnDuration <= 0f
            || attackerStats.WeaponIgniteDamagePerSecond <= 0f)
        {
            return;
        }

        float remaining = attackerStats.WeaponIgniteBurnDuration;
        float damagePerSecond = attackerStats.WeaponIgniteDamagePerSecond;
        float pending = 0f;

        if (_burns.TryGet(target, out BurnComponent existing))
        {
            remaining = MathF.Max(existing.Remaining, remaining);
            damagePerSecond = MathF.Max(existing.DamagePerSecond, damagePerSecond);
            pending = existing.PendingDamage;
        }

        _burns.Add(target, new BurnComponent(attacker, remaining, damagePerSecond) { PendingDamage = pending });
        targetStats.IsIgnited = true;
    }

    /// <summary>Bonus damage of the equipped main-hand item, or <c>0</c> without item data.</summary>
    private float GetEquippedItemDamage(string? itemId)
    {
        return TryGetEquippedItem(itemId, out ItemDefinition item) ? MathF.Max(item.Damage, 0f) : 0f;
    }

    /// <summary>Flat Defense of the equipped off-hand item plus the worn armor, or <c>0</c> without item data.</summary>
    private float CalculateEquipmentDefense(int target)
    {
        if (!_equipments.TryGet(target, out EquipmentComponent equipment))
        {
            return 0f;
        }

        return GetEquippedItemDefense(equipment.OffHandItemId) + GetEquippedItemDefense(equipment.ArmorItemId);
    }

    private float GetEquippedItemDefense(string? itemId)
    {
        return TryGetEquippedItem(itemId, out ItemDefinition item) ? MathF.Max(item.Defense, 0f) : 0f;
    }

    private bool TryGetEquippedItem(string? itemId, out ItemDefinition item)
    {
        if (_items is not null && !string.IsNullOrEmpty(itemId) && _items.TryGetValue(itemId, out ItemDefinition? found))
        {
            item = found;
            return true;
        }

        item = null!;
        return false;
    }

    /// <summary>
    /// Applies the defensive state that <see cref="DefenseSystem"/> wrote to the target: invulnerability removes the
    /// hit, a frontal block scales the damage, and a frontal parry removes it. Any other hit lands unchanged.
    /// </summary>
    private DefenseOutcome EvaluateDefense(
        int target,
        in TransformComponent targetTransform,
        Vector2 hitDirection,
        ref float damage,
        out float guardDamage)
    {
        guardDamage = 0f;

        if (!_defenses.TryGet(target, out DefenseComponent defense))
        {
            ApplyIncomingRelicMultiplier(target, ref damage);
            return DefenseOutcome.None;
        }

        if (defense.InvulnerabilityRemaining > 0f)
        {
            damage = 0f;
            return DefenseOutcome.Evaded;
        }

        if (defense.IsBlocking && IsFrontal(targetTransform.FacingDirection, hitDirection))
        {
            if (defense.ParryWindowRemaining > 0f)
            {
                damage = 0f;
                return DefenseOutcome.Parried;
            }

            damage *= MathF.Max(defense.BlockedDamageMultiplier, 0f);
            return DefenseOutcome.Blocked;
        }

        // A guard only covers the 110 degree arc around the facing direction; a flanking strike goes through.
        if (!defense.IsGuarding || !IsInsideGuardArc(targetTransform.FacingDirection, hitDirection))
        {
            ApplyIncomingRelicMultiplier(target, ref damage);
            return DefenseOutcome.None;
        }

        guardDamage = MathF.Max(damage, 0f);
        damage *= MathF.Max(_tuning.Melee.GuardDamageMultiplier, 0f);
        return DefenseOutcome.Guarded;
    }

    /// <summary>Scales an unblocked hit against a target that wears a relic with a damage curse (T8.4).</summary>
    private void ApplyIncomingRelicMultiplier(int target, ref float damage)
    {
        if (RelicCatalog.TryGetEquipped(_relics, _inventories, target, out RelicDefinition relic))
        {
            damage *= MathF.Max(relic.IncomingDamageMultiplier, 0f);
        }
    }

    private bool IsFrontal(Vector2 defenderFacing, Vector2 hitDirection)
    {
        return Vector2.Dot(NormalizeOrDown(defenderFacing), -hitDirection) > _tuning.Defense.FrontalBlockDotThreshold;
    }

    /// <summary>True when the hit comes from inside the guard arc of the defender (T7.1b).</summary>
    private bool IsInsideGuardArc(Vector2 defenderFacing, Vector2 hitDirection)
    {
        return Vector2.Dot(NormalizeOrDown(defenderFacing), -hitDirection) >= _tuning.Defense.GuardArcDotThreshold;
    }

    private bool IsDead(int entity)
    {
        return _stats.Contains(entity) && _stats.Get(entity).CurrentHealth <= 0f;
    }


    /// <summary>
    /// Ticks Fire Oil burn damage (T7.5). For every entity carrying a <see cref="BurnComponent"/> it deals
    /// damage over time, drains the remaining duration, and removes the component when it expires.
    /// A <see cref="DamageDealtEvent"/> is published per whole point of burn damage so floating text updates
    /// incrementally. <see cref="EntityDiedEvent"/> is published when burn kills the target.
    /// </summary>
    private void TickBurns(float dt)
    {
        float step = MathF.Max(dt, 0f);
        if (step <= 0f)
        {
            return;
        }

        ReadOnlySpan<int> targets = _burns.Entities;

        for (int i = targets.Length - 1; i >= 0; i--)
        {
            int targetId = targets[i];
            ref BurnComponent burn = ref _burns.Get(targetId);

            burn.Remaining = MathF.Max(burn.Remaining - step, 0f);
            burn.PendingDamage += burn.DamagePerSecond * step;

            int wholeDamage = (int)burn.PendingDamage;

            if (wholeDamage > 0)
            {
                burn.PendingDamage -= wholeDamage;

                if (_stats.Contains(targetId))
                {
                    ref StatsComponent targetStats = ref _stats.Get(targetId);
                    bool wasAlive = targetStats.CurrentHealth > 0f;
                    float actual = MathF.Min((float)wholeDamage, targetStats.CurrentHealth);
                    targetStats.CurrentHealth = MathF.Max(targetStats.CurrentHealth - (float)wholeDamage, 0f);

                    if (actual > 0f)
                    {
                        _events.Publish(new DamageDealtEvent(burn.SourceId, targetId, actual, false, Vector2.Zero));

                        if (wasAlive && targetStats.CurrentHealth <= 0f)
                        {
                            _events.Publish(new EntityDiedEvent(targetId, burn.SourceId));
                        }
                    }
                }
            }

            if (burn.Remaining <= 0f)
            {
                if (_stats.TryGet(targetId, out StatsComponent expiredStats))
                {
                    expiredStats.IsIgnited = false;
                }

                _burns.Remove(targetId);
            }
        }
    }

    /// <summary>Ticks VenomEdge poison damage (T7.6).</summary>
    private void TickPoisons(float dt)
    {
        float step = MathF.Max(dt, 0f);
        if (step <= 0f)
        {
            return;
        }

        ReadOnlySpan<int> targets = _poisons.Entities;

        for (int i = targets.Length - 1; i >= 0; i--)
        {
            int targetId = targets[i];
            ref PoisonComponent poison = ref _poisons.Get(targetId);

            poison.Remaining = MathF.Max(poison.Remaining - step, 0f);
            poison.PendingDamage += poison.DamagePerSecond * step;

            int wholeDamage = (int)poison.PendingDamage;

            if (wholeDamage > 0)
            {
                poison.PendingDamage -= wholeDamage;

                if (_stats.Contains(targetId))
                {
                    ref StatsComponent targetStats = ref _stats.Get(targetId);
                    bool wasAlive = targetStats.CurrentHealth > 0f;
                    float actual = MathF.Min((float)wholeDamage, targetStats.CurrentHealth);
                    targetStats.CurrentHealth = MathF.Max(targetStats.CurrentHealth - (float)wholeDamage, 0f);

                    if (actual > 0f)
                    {
                        _events.Publish(new DamageDealtEvent(poison.SourceId, targetId, actual, false, Vector2.Zero));

                        if (wasAlive && targetStats.CurrentHealth <= 0f)
                        {
                            _events.Publish(new EntityDiedEvent(targetId, poison.SourceId));
                        }
                    }
                }
            }

            if (poison.Remaining <= 0f)
            {
                _poisons.Remove(targetId);
            }
        }
    }

    private void AdvanceHitstop(float dt)
    {
        if (HitstopRemaining <= 0f)
        {
            HitstopRemaining = 0f;
            return;
        }

        HitstopRemaining = MathF.Max(HitstopRemaining - MathF.Max(dt, 0f), 0f);
    }

    private void TriggerPlayerHitFeedback()
    {
        HitstopRemaining = _tuning.Melee.HitstopDuration;
        _camera?.Shake(_tuning.Melee.CameraShakeIntensity, _tuning.Melee.CameraShakeDuration);
    }

    private static Vector2 NormalizeOrDown(Vector2 facing)
    {
        return facing.LengthSquared() > 0f ? Vector2.Normalize(facing) : new Vector2(0f, 1f);
    }

    private readonly struct PendingHit
    {
        public PendingHit(
            int sourceId,
            int targetId,
            float amount,
            bool isCrit,
            Vector2 hitDirection,
            bool died,
            DefenseOutcome outcome,
            float guardDamage)
        {
            SourceId = sourceId;
            TargetId = targetId;
            Amount = amount;
            IsCrit = isCrit;
            HitDirection = hitDirection;
            Died = died;
            Outcome = outcome;
            GuardDamage = guardDamage;
        }

        public int SourceId { get; }

        public int TargetId { get; }

        public float Amount { get; }

        public bool IsCrit { get; }

        public Vector2 HitDirection { get; }

        public bool Died { get; }

        public DefenseOutcome Outcome { get; }

        /// <summary>Damage the target's guard absorbed before the reduction; zero for every other outcome.</summary>
        public float GuardDamage { get; }
    }
}
