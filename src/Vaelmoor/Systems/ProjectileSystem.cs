using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Ranged combat (T2.5). Every entity with a <see cref="RangedWeaponComponent"/> whose weapon type is a
/// <c>Bow</c> or a <c>Crossbow</c> fires exactly one projectile when its attack enters
/// <see cref="ActionPhase.Active"/>. Before the shot it runs the soft-aim assist: the closest hostile entity
/// inside <see cref="AimAssistDotThreshold"/> of the facing direction and inside the weapon range is hit by
/// snapping the trajectory to its center, otherwise the shot follows the exact facing direction.
/// <para>
/// The system also turns <see cref="SnapShotFiredEvent"/> (published by <see cref="DefenseSystem"/>) into a real
/// bolt, and owns the slow that a projectile applies: it writes <see cref="SlowComponent"/> on the target and
/// restores the original base speed when the slow runs out.
/// </para>
/// A projectile is destroyed when it hits a solid collider, hits the first hostile entity, or covers its
/// <see cref="ProjectileComponent.MaxRange"/>. A hit deals damage, publishes <see cref="DamageDealtEvent"/>
/// (and <see cref="EntityDiedEvent"/> on a kill) and applies the optional slow. Events keep side effects
/// decoupled from other systems (AGENTS.md rule).
/// <para>
/// Projectile entities carry a <see cref="ColliderComponent"/> but no <see cref="VelocityComponent"/>, so only
/// this system moves them. Target scans, hit buffers and event payloads allocate nothing per frame.
/// </para>
/// </summary>
public sealed class ProjectileSystem : ISystem
{
    /// <summary>Soft-aim cone rule from AGENTS.md: a target is a candidate when the dot product is at least this value (about 16 degrees).</summary>
    public const float AimAssistDotThreshold = 0.96f;

    /// <summary>Distance in front of the shooter where a projectile starts, in pixels.</summary>
    public const float MuzzleOffset = 16f;

    /// <summary>Size of the square projectile collider in pixels.</summary>
    public const int ProjectileColliderSize = 6;

    /// <summary>Radius used for a target without a collider, in pixels.</summary>
    public const float DefaultBodyRadius = 16f;

    /// <summary>Weapon type of a bow, as written in the data files.</summary>
    public const string BowWeaponType = "Bow";

    /// <summary>Weapon type of a crossbow, as written in the data files.</summary>
    public const string CrossbowWeaponType = "Crossbow";

    /// <summary>Travel range of the automatic snap shot bolt, in pixels.</summary>
    public const float SnapShotRange = DefenseSystem.SnapShotRange;

    /// <summary>Armor defense fraction ignored by SilveredTips rank 1 (T7.6).</summary>
    public const float SilveredTipsIgnoreRank1 = 0.5f;

    /// <summary>Armor defense fraction ignored by SilveredTips rank 2 (T7.6).</summary>
    public const float SilveredTipsIgnoreRank2 = 1f;

    /// <summary>Root duration in seconds applied by PinnedDown rank 1 (T7.6).</summary>
    public const float PinnedDownDurationRank1 = 1.0f;

    /// <summary>Root duration in seconds applied by PinnedDown rank 2 (T7.6).</summary>
    public const float PinnedDownDurationRank2 = 1.75f;

    private const int InitialDestroyCapacity = 8;

    private static readonly Color _boltTint = new(240, 208, 120);
    private static readonly Point _boltFrameSize = new(
        AssetResolution.ProjectileWorldFrame,
        AssetResolution.ProjectileWorldFrame);

    private readonly EntityManager _entities;
    private readonly ComponentPool<ProjectileComponent> _projectiles;
    private readonly ComponentPool<RangedWeaponComponent> _weapons;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<ColliderComponent> _colliders;
    private readonly ComponentPool<FactionComponent> _factions;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<SlowComponent> _slows;
    private readonly ComponentPool<BurnComponent> _burns;
    private readonly ComponentPool<SkillComponent> _skills;
    private readonly ComponentPool<BossComponent> _bosses;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly ComponentPool<EliteAffixComponent> _affixes;
    private readonly BestiaryService? _bestiary;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;
    private readonly IReadOnlyDictionary<string, RelicDefinition> _relics;
    private readonly EventBus _events;
    private readonly Camera2D? _camera;
    private readonly CombatTuningConfig _tuning;

    /// <summary>Optional accessibility assist runtime; scales enemy projectile damage and Dread live (T24.3).</summary>
    public AssistRuntime? Assist { get; set; }

    // Reused every frame; the buffers only grow when a frame destroys more entities than ever before.
    private readonly List<int> _toDestroy = new(InitialDestroyCapacity);
    private readonly List<int> _expiredSlows = new(InitialDestroyCapacity);

    /// <summary>Seconds left of the hitstop started by the last player projectile hit.</summary>
    public float HitstopRemaining { get; private set; }

    /// <summary>True while a player projectile hit is still freezing the action.</summary>
    public bool IsHitstopActive => HitstopRemaining > 0f;

    public ProjectileSystem(
        EntityManager entities,
        EventBus events,
        IReadOnlyDictionary<string, ItemDefinition>? items = null,
        Camera2D? camera = null,
        CombatTuningConfig? combatConfig = null,
        IReadOnlyDictionary<string, RelicDefinition>? relics = null,
        BestiaryService? bestiary = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);

        _entities = entities;
        _projectiles = entities.GetPool<ProjectileComponent>();
        _weapons = entities.GetPool<RangedWeaponComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _colliders = entities.GetPool<ColliderComponent>();
        _factions = entities.GetPool<FactionComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _actions = entities.GetPool<ActionStateComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _slows = entities.GetPool<SlowComponent>();
        _burns = entities.GetPool<BurnComponent>();
        _skills = entities.GetPool<SkillComponent>();
        _bosses = entities.GetPool<BossComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _stealths = entities.GetPool<StealthComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _affixes = entities.GetPool<EliteAffixComponent>();
        _bestiary = bestiary;
        _items = items;
        _relics = relics ?? RelicCatalog.Default;
        _events = events;
        _camera = camera;
        _tuning = combatConfig ?? DataLoader.CombatDefaults;

        _events.Subscribe<SnapShotFiredEvent>(OnSnapShotFired);
    }

    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);

        AdvanceHitstop(step);
        TickSlows(step);
        AdvanceProjectiles(step);
        SpawnFromActiveShooters();
    }

    /// <summary>Removes the snap shot subscription. The entity manager keeps no reference to the system.</summary>
    public void Dispose()
    {
        _events.Unsubscribe<SnapShotFiredEvent>(OnSnapShotFired);
    }

    /// <summary>True for the weapon types that fire a projectile.</summary>
    public static bool IsRangedWeaponType(string? weaponType)
    {
        return string.Equals(weaponType, BowWeaponType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(weaponType, CrossbowWeaponType, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Squared distance from <paramref name="point"/> to the closest point of the segment, used for a swept hit test.</summary>
    public static float DistanceSquaredToSegment(Vector2 point, Vector2 start, Vector2 end)
    {
        Vector2 segment = end - start;
        float lengthSquared = segment.LengthSquared();

        if (lengthSquared <= 0f)
        {
            return Vector2.DistanceSquared(point, start);
        }

        float t = Math.Clamp(Vector2.Dot(point - start, segment) / lengthSquared, 0f, 1f);
        return Vector2.DistanceSquared(point, start + (segment * t));
    }

    /// <summary>Spawns one projectile for every bow or crossbow that just entered the active phase of an attack.</summary>
    private void SpawnFromActiveShooters()
    {
        ReadOnlySpan<int> shooters = _weapons.Entities;

        for (int i = 0; i < shooters.Length; i++)
        {
            int shooter = shooters[i];
            ref RangedWeaponComponent weapon = ref _weapons.Get(shooter);

            if (!IsSwingActive(shooter))
            {
                weapon.HasFiredThisSwing = false;
                continue;
            }

            if (weapon.HasFiredThisSwing || !IsRangedWeaponType(weapon.WeaponType))
            {
                continue;
            }

            if (!_transforms.Contains(shooter) || !_factions.Contains(shooter) || IsDead(shooter))
            {
                continue;
            }

            TransformComponent shooterTransform = _transforms.Get(shooter);
            FactionComponent shooterFaction = _factions.Get(shooter);
            float range = weapon.MaxRange > 0f ? weapon.MaxRange : RangedWeaponComponent.DefaultMaxRange;
            Vector2 direction = ResolveAimDirection(shooter, in shooterTransform, shooterFaction, range);

            weapon.HasFiredThisSwing = true;

            SpawnProjectile(
                shooter,
                shooterFaction.Faction,
                shooterTransform.Position + (direction * _tuning.Projectile.MuzzleOffset),
                direction,
                weapon.ProjectileSpeed > 0f ? weapon.ProjectileSpeed : RangedWeaponComponent.DefaultProjectileSpeed,
                MathF.Max(weapon.Damage, 0f),
                weapon.SlowEffect,
                MathF.Max(weapon.SlowDuration, 0f),
                range,
                MathF.Max(weapon.DreadOnHit, 0f));
        }
    }

    private bool IsSwingActive(int entity)
    {
        if (!_actions.Contains(entity))
        {
            return false;
        }

        ActionStateComponent state = _actions.Get(entity);
        return state.CurrentState == ActionState.Attacking && state.CurrentPhase == ActionPhase.Active;
    }

    /// <summary>
    /// Soft-aim assist: the closest hostile entity inside <see cref="AimAssistDotThreshold"/> of the facing
    /// direction and inside the weapon range snaps the shot to its center. Otherwise the exact facing is used.
    /// </summary>
    private Vector2 ResolveAimDirection(int shooter, in TransformComponent shooterTransform, FactionComponent shooterFaction, float range)
    {
        Vector2 forward = NormalizeOrDown(shooterTransform.FacingDirection);

        if (range <= 0f || !_factions.Contains(shooter))
        {
            return forward;
        }

        Vector2 origin = shooterTransform.Position;
        float bestSquared = range * range;
        Vector2 aim = forward;
        bool found = false;

        ReadOnlySpan<int> candidates = _factions.Entities;
        ReadOnlySpan<FactionComponent> factions = _factions.Components;

        for (int i = 0; i < candidates.Length; i++)
        {
            int candidate = candidates[i];

            if (candidate == shooter
                || !shooterFaction.IsHostileTo(factions[i].Faction)
                || !_transforms.Contains(candidate)
                || IsDead(candidate))
            {
                continue;
            }

            Vector2 toCandidate = _transforms.Get(candidate).Position - origin;
            float distanceSquared = toCandidate.LengthSquared();

            if (distanceSquared <= 0f || distanceSquared > bestSquared || (found && distanceSquared >= bestSquared))
            {
                continue;
            }

            Vector2 toCandidateDirection = toCandidate / MathF.Sqrt(distanceSquared);

            if (Vector2.Dot(forward, toCandidateDirection) < _tuning.Projectile.AimAssistDotThreshold)
            {
                continue;
            }

            bestSquared = distanceSquared;
            aim = toCandidateDirection;
            found = true;
        }

        return aim;
    }

    /// <summary>Moves every projectile, resolves wall, entity and range collisions, then destroys the finished ones.</summary>
    private void AdvanceProjectiles(float dt)
    {
        _toDestroy.Clear();

        ReadOnlySpan<int> projectiles = _projectiles.Entities;

        for (int i = 0; i < projectiles.Length; i++)
        {
            int projectile = projectiles[i];

            if (!_transforms.Contains(projectile))
            {
                _toDestroy.Add(projectile);
                continue;
            }

            ref ProjectileComponent data = ref _projectiles.Get(projectile);
            ref TransformComponent transform = ref _transforms.Get(projectile);
            Vector2 direction = NormalizeOrDown(data.Direction);
            Vector2 start = transform.Position;
            Vector2 end = start + (direction * MathF.Max(data.Speed, 0f) * dt);

            transform.Position = end;
            data.Direction = direction;
            data.DistanceTraveled += Vector2.Distance(start, end);

            if (HitsSolidWall(projectile, end))
            {
                _toDestroy.Add(projectile);
                continue;
            }

            int target = FindHitEntity(data, start, end);

            if (target >= 0)
            {
                ResolveHit(data, target);
                _toDestroy.Add(projectile);
                continue;
            }

            if (data.DistanceTraveled >= data.MaxRange)
            {
                _toDestroy.Add(projectile);
            }
        }

        for (int i = 0; i < _toDestroy.Count; i++)
        {
            _entities.DestroyEntity(_toDestroy[i]);
        }

        _toDestroy.Clear();
    }

    /// <summary>True when the projectile collider overlaps a solid collider at <paramref name="position"/>.</summary>
    private bool HitsSolidWall(int projectile, Vector2 position)
    {
        int colliderSize = _tuning.Projectile.ProjectileColliderSize;
        ColliderComponent projectileCollider = _colliders.TryGet(projectile, out ColliderComponent own)
            ? own
            : new ColliderComponent(colliderSize, colliderSize, isSolid: false);

        ReadOnlySpan<int> candidates = _colliders.Entities;
        ReadOnlySpan<ColliderComponent> colliders = _colliders.Components;

        for (int i = 0; i < candidates.Length; i++)
        {
            int candidate = candidates[i];

            if (candidate == projectile || !colliders[i].IsSolid || !_transforms.Contains(candidate))
            {
                continue;
            }

            if (CollisionSystem.Overlaps(position, projectileCollider, _transforms.Get(candidate).Position, colliders[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>First hostile, living entity whose body the swept projectile segment crosses, or <see cref="EntityManager.InvalidEntity"/>.</summary>
    private int FindHitEntity(in ProjectileComponent data, Vector2 start, Vector2 end)
    {
        float projectileRadius = _tuning.Projectile.ProjectileColliderSize * 0.5f;
        ReadOnlySpan<int> candidates = _factions.Entities;
        ReadOnlySpan<FactionComponent> factions = _factions.Components;

        for (int i = 0; i < candidates.Length; i++)
        {
            int candidate = candidates[i];

            if (candidate == data.OwnerId
                || !FactionComponent.IsHostile(data.OwnerFaction, factions[i].Faction)
                || !_transforms.Contains(candidate)
                || !_stats.Contains(candidate))
            {
                continue;
            }

            if (_stats.Get(candidate).CurrentHealth <= 0f)
            {
                continue;
            }

            float reach = projectileRadius + GetBodyRadius(candidate);

            if (DistanceSquaredToSegment(_transforms.Get(candidate).Position, start, end) > reach * reach)
            {
                continue;
            }

            return candidate;
        }

        return EntityManager.InvalidEntity;
    }

    private float GetBodyRadius(int entity)
    {
        if (_colliders.TryGet(entity, out ColliderComponent collider))
        {
            return MathF.Max(collider.Bounds.Width, collider.Bounds.Height) * 0.5f;
        }

        return _tuning.Projectile.DefaultBodyRadius;
    }

    /// <summary>Applies the damage, the optional slow and the damage/death events of one projectile hit.</summary>
    private void ResolveHit(in ProjectileComponent data, int target)
    {
        Vector2 hitDirection = NormalizeOrDown(data.Direction);

        if (_stats.Contains(target))
        {
            ref StatsComponent stats = ref _stats.Get(target);
            float damage = MathF.Max(data.Damage, 0f);

            if (stats.IsLanternExposed || stats.IsIgnited)
            {
                damage *= StealthSystem.LanternDamageMultiplier;
            }

            if (_bosses.TryGet(target, out BossComponent bossData)
                && bossData.CurrentPhase >= 2
                && !bossData.IsWeakPointExposed)
            {
                damage *= BossSystem.AbyssalCarapaceDamageMultiplier;
            }

            // SilveredTips: ranged attacks ignore 50%/100% of enemy armor defense.
            float defense = CalculateEquipmentDefense(target);

            if (defense > 0f && _skills.TryGet(data.OwnerId, out SkillComponent ownerSkills))
            {
                int rank = ownerSkills.GetRank("SilveredTips");
                float ignore = rank switch
                {
                    1 => _tuning.Projectile.SilveredTipsIgnoreRank1,
                    >= 2 => _tuning.Projectile.SilveredTipsIgnoreRank2,
                    _ => 0f,
                };

                defense *= MathF.Max(1f - ignore, 0f);
            }

            damage = MathF.Max(damage - defense, 0f);

            if (_factions.TryGet(target, out FactionComponent targetFaction)
                && targetFaction.Faction == Faction.HostileMonster
                && _stats.TryGet(data.OwnerId, out StatsComponent ownerStats))
            {
                damage *= MathF.Max(ownerStats.MonsterDamageMultiplier, 0f);

                if (_bestiary is not null
                    && _players.Contains(data.OwnerId)
                    && _zones.TryGet(data.OwnerId, out ZoneComponent ownerZone))
                {
                    damage *= _bestiary.GetZoneMonsterDamageMultiplier(ownerZone.ZoneId);
                }
            }

            if (_stats.TryGet(data.OwnerId, out StatsComponent ownerDamageStats))
            {
                damage *= MathF.Max(ownerDamageStats.AllDamageMultiplier, 0f);

                if (RelicCatalog.TryGetEquipped(_relics, _inventories, data.OwnerId, out RelicDefinition ownerRelic))
                {
                    bool ownerLit = _stealths.Contains(data.OwnerId) && _stealths.Get(data.OwnerId).IsLanternLit;
                    damage *= RelicCatalog.GetLanternDreadDamageMultiplier(in ownerRelic, ownerLit, ownerDamageStats.CurrentDread);
                }
            }

            // A Terrified defender (Dread >= 80) takes 15% more damage (T6.4).
            damage *= StealthSystem.GetIncomingDamageMultiplier(stats.CurrentDread);

            if (_players.Contains(target) && !_players.Contains(data.OwnerId) && Assist is not null)
            {
                damage *= Assist.EnemyDamageMultiplier;
            }

            stats.CurrentHealth = MathF.Max(stats.CurrentHealth - damage, 0f);
            ApplyProjectileKnockback(target, hitDirection);
            ApplyWeaponIgnite(data.OwnerId, target, ref stats);

            if (data.DreadOnHit > 0f)
            {
                float dreadOnHit = data.DreadOnHit;
                if (_players.Contains(target) && Assist is not null)
                {
                    dreadOnHit *= Assist.DreadGainMultiplier;
                }

                stats.CurrentDread = Math.Clamp(stats.CurrentDread + dreadOnHit, 0f, StatsComponent.MaxDread);
            }

            if (_players.Contains(data.OwnerId))
            {
                TriggerPlayerHitFeedback();
            }

            _events.Publish(new DamageDealtEvent(data.OwnerId, target, damage, isCrit: false, hitDirection));

            if (_players.Contains(target))
            {
                ApplyAffixLeech(data.OwnerId, damage);
                _events.Publish(new PlayerDamagedEvent(target, damage, hitDirection));
            }

            if (stats.CurrentHealth <= 0f)
            {
                _events.Publish(new EntityDiedEvent(target, data.OwnerId));
            }
        }

        ApplySlow(target, data.SlowEffect, data.SlowDuration);

        if (data.IsSnapShot && _skills.TryGet(data.OwnerId, out SkillComponent snapSkills))
        {
            int pinnedRank = snapSkills.GetRank("PinnedDown");

            if (pinnedRank > 0)
            {
                float duration = pinnedRank >= 2 ? _tuning.Projectile.PinnedDownDurationRank2 : _tuning.Projectile.PinnedDownDurationRank1;
                ApplyRoot(target, duration);
            }
        }
    }

    private void ApplyRoot(int target, float duration)
    {
        if (duration <= 0f || !_velocities.Contains(target))
        {
            return;
        }

        ref VelocityComponent velocity = ref _velocities.Get(target);

        if (_slows.TryGet(target, out SlowComponent existing))
        {
            existing.RemainingSeconds = MathF.Max(existing.RemainingSeconds, duration);
            existing.SpeedMultiplier = 0f;
            _slows.Add(target, existing);
            velocity.BaseSpeed = 0f;
            return;
        }

        _slows.Add(target, new SlowComponent(velocity.BaseSpeed, 0f, duration));
        velocity.BaseSpeed = 0f;
    }

    /// <summary>
    /// Applies or refreshes the Fire Oil burn on a target hit by an ignited projectile owner (T7.5). The longer
    /// remaining duration and the stronger burn win; <see cref="MeleeCombatSystem"/> ticks the burn each frame.
    /// </summary>
    private void ApplyWeaponIgnite(int ownerId, int target, ref StatsComponent targetStats)
    {
        if (!_stats.TryGet(ownerId, out StatsComponent ownerStats)
            || ownerStats.WeaponIgniteRemaining <= 0f
            || ownerStats.WeaponIgniteBurnDuration <= 0f
            || ownerStats.WeaponIgniteDamagePerSecond <= 0f)
        {
            return;
        }

        float remaining = ownerStats.WeaponIgniteBurnDuration;
        float damagePerSecond = ownerStats.WeaponIgniteDamagePerSecond;
        float pending = 0f;

        if (_burns.TryGet(target, out BurnComponent existing))
        {
            remaining = MathF.Max(existing.Remaining, remaining);
            damagePerSecond = MathF.Max(existing.DamagePerSecond, damagePerSecond);
            pending = existing.PendingDamage;
        }

        _burns.Add(target, new BurnComponent(ownerId, remaining, damagePerSecond) { PendingDamage = pending });
        targetStats.IsIgnited = true;
    }

    /// <summary>Slows the target's base speed and remembers the original value so the slow can be undone.</summary>
    /// <summary>Heals a Leeching elite shooter for a capped fraction of the projectile damage it landed (T26.1).</summary>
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

    private void ApplySlow(int target, float slowEffect, float slowDuration)
    {
        if (!IsSlow(slowEffect) || slowDuration <= 0f || !_velocities.Contains(target))
        {
            return;
        }

        ref VelocityComponent velocity = ref _velocities.Get(target);

        if (_slows.TryGet(target, out SlowComponent existing))
        {
            existing.RemainingSeconds = MathF.Max(existing.RemainingSeconds, slowDuration);
            existing.SpeedMultiplier = slowEffect;
            _slows.Add(target, existing);
            velocity.BaseSpeed = existing.OriginalBaseSpeed * slowEffect;
            return;
        }

        _slows.Add(target, new SlowComponent(velocity.BaseSpeed, slowEffect, slowDuration));
        velocity.BaseSpeed *= slowEffect;
    }

    private static bool IsSlow(float slowEffect)
    {
        return slowEffect > 0f && slowEffect < 1f;
    }

    /// <summary>Counts down every slow and restores the original base speed when it runs out.</summary>
    private void TickSlows(float dt)
    {
        _expiredSlows.Clear();

        ReadOnlySpan<int> slowed = _slows.Entities;

        for (int i = 0; i < slowed.Length; i++)
        {
            int entity = slowed[i];
            ref SlowComponent slow = ref _slows.Get(entity);
            slow.RemainingSeconds -= dt;

            if (slow.RemainingSeconds > 0f)
            {
                continue;
            }

            if (_velocities.Contains(entity))
            {
                _velocities.Get(entity).BaseSpeed = slow.OriginalBaseSpeed;
            }

            _expiredSlows.Add(entity);
        }

        for (int i = 0; i < _expiredSlows.Count; i++)
        {
            _slows.Remove(_expiredSlows[i]);
        }
    }

    /// <summary>WitchHunter snap shot: the defense system publishes the shot, this system turns it into a real bolt.</summary>
    private void OnSnapShotFired(SnapShotFiredEvent evt)
    {
        if (!_entities.IsAlive(evt.ShooterId)
            || !_transforms.Contains(evt.ShooterId)
            || !_factions.Contains(evt.ShooterId))
        {
            return;
        }

        Vector2 direction = NormalizeOrDown(evt.Direction);

        SpawnProjectile(
            evt.ShooterId,
            _factions.Get(evt.ShooterId).Faction,
            _transforms.Get(evt.ShooterId).Position + (direction * _tuning.Projectile.MuzzleOffset),
            direction,
            RangedWeaponComponent.DefaultProjectileSpeed,
            MathF.Max(evt.Damage, 0f),
            evt.SlowFactor,
            MathF.Max(evt.SlowDuration, 0f),
            _tuning.Projectile.SnapShotRange,
            0f,
            true);
    }

    private int SpawnProjectile(
        int owner,
        Faction ownerFaction,
        Vector2 position,
        Vector2 direction,
        float speed,
        float damage,
        float slowEffect,
        float slowDuration,
        float maxRange,
        float dreadOnHit = 0f,
        bool isSnapShot = false)
    {
        int projectile = _entities.CreateEntity();

        _entities.AddComponent(projectile, new TransformComponent(position, direction));
        int colliderSize = _tuning.Projectile.ProjectileColliderSize;
        _entities.AddComponent(projectile, new ColliderComponent(colliderSize, colliderSize, isSolid: false));
        _entities.AddComponent(projectile, new SpriteComponent("projectile/bolt", _boltFrameSize, _boltTint));
        _entities.AddComponent(projectile, new ProjectileComponent(
            owner,
            ownerFaction,
            direction,
            speed,
            damage,
            slowEffect,
            maxRange,
            slowDuration,
            dreadOnHit,
            isSnapShot));

        return projectile;
    }

    private void ApplyProjectileKnockback(int target, Vector2 direction)
    {
        if (!_velocities.Contains(target) || _tuning.Projectile.ProjectileKnockbackForce <= 0f)
        {
            return;
        }

        _velocities.Get(target).Velocity += direction * _tuning.Projectile.ProjectileKnockbackForce;
    }

    private void AdvanceHitstop(float dt)
    {
        if (HitstopRemaining <= 0f)
        {
            HitstopRemaining = 0f;
            return;
        }

        HitstopRemaining = MathF.Max(HitstopRemaining - dt, 0f);
    }

    private void TriggerPlayerHitFeedback()
    {
        HitstopRemaining = _tuning.Melee.HitstopDuration;
        _camera?.Shake(_tuning.Melee.CameraShakeIntensity, _tuning.Melee.CameraShakeDuration);
    }

    private float CalculateEquipmentDefense(int target)
    {
        if (_items is null || !_entities.GetPool<EquipmentComponent>().TryGet(target, out EquipmentComponent equipment))
        {
            return 0f;
        }

        float defense = 0f;

        if (_items.TryGetValue(equipment.OffHandItemId ?? string.Empty, out ItemDefinition? offHand))
        {
            defense += MathF.Max(offHand.Defense, 0f);
        }

        if (_items.TryGetValue(equipment.ArmorItemId ?? string.Empty, out ItemDefinition? armor))
        {
            defense += MathF.Max(armor.Defense, 0f);
        }

        return defense;
    }

    private bool IsDead(int entity)
    {
        return _stats.Contains(entity) && _stats.Get(entity).CurrentHealth <= 0f;
    }

    private static Vector2 NormalizeOrDown(Vector2 direction)
    {
        return direction.LengthSquared() > 0f ? Vector2.Normalize(direction) : new Vector2(0f, 1f);
    }
}
