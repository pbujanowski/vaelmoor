using Microsoft.Xna.Framework;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Dread hallucinations and psychological horror (T7.4). Once the player reaches the
/// <see cref="DreadThreshold.Terrified"/> band (80 Dread) inside a <see cref="ZoneKind.Dark"/> zone, the system
/// escalates the pressure with two effects:
/// <list type="bullet">
/// <item>phantom sounds published on the <see cref="EventBus"/> from a point behind the player, so audio plays
/// where no enemy exists;</item>
/// <item>shadow stalkers — inert entities with no faction or stats — that drift toward the player and dissolve as
/// soon as the lit lantern light reaches them.</item>
/// </list>
/// <para>
/// Intensity is <c>(CurrentDread - 80) / 20</c>, so both the cue interval and the stalker interval shrink as the
/// Dread meter fills. Every random value comes from <see cref="HallucinationComponent.RandomState"/> (xorshift32),
/// so a seed and frame sequence reproduce the same cues, spawns and positions exactly.
/// </para>
/// <para>
/// Runs directly after <see cref="StealthSystem"/> (which owns Dread) and before <see cref="ActionStateSystem"/>.
/// Stalker movement is written as a velocity and integrated by <see cref="CollisionSystem"/>, so walls are
/// respected. Iterates spans into a pre-allocated removal buffer and never calls LINQ, so a frame allocates nothing
/// in steady state.
/// </para>
/// </summary>
public sealed class DreadHallucinationSystem : ISystem
{
    /// <summary>First Dread value at which hallucinations can occur: the Terrified band start (T6.4).</summary>
    public const float HallucinationDreadThreshold = StealthSystem.TerrifiedDreadThreshold;

    /// <summary>Dread span above the threshold that reaches full hallucination intensity: <c>80..100</c>.</summary>
    public const float FullIntensityDreadSpan = StatsComponent.MaxDread - HallucinationDreadThreshold;

    /// <summary>Maximum number of shadow stalkers alive at the same time.</summary>
    public const int MaxActivePhantoms = 2;

    /// <summary>Sprite key of a shadow stalker; a missing texture falls back to the greybox silhouette.</summary>
    public const string PhantomTextureKey = "enemy_shadowstalker";

    /// <summary>Speed of a stalker drifting toward its player, in pixels per second.</summary>
    public const float PhantomSpeed = 48f;

    /// <summary>Distance kept between a spawning stalker and the lantern light edge, in pixels.</summary>
    public const float PhantomSpawnMargin = 64f;

    /// <summary>Extra spawn distance range beyond the light radius, in pixels.</summary>
    public const float PhantomSpawnDistanceRange = 140f;

    /// <summary>Seconds a stalker needs to fade from transparent to fully visible.</summary>
    public const float PhantomFadeInSeconds = 1.5f;

    /// <summary>Seconds a stalker needs to dissolve once the lantern light or the end of the episode reaches it.</summary>
    public const float PhantomDissolveSeconds = 1.1f;

    /// <summary>Distance in pixels at which a stalker counts as touching the player and dissolves.</summary>
    public const float PhantomTouchRadius = 20f;

    /// <summary>Side length in pixels of the non-solid stalker collider, used for Y-sorting and wall sliding.</summary>
    public const float PhantomColliderSize = 24f;

    /// <summary>Shortest gap between phantom sounds, in seconds, reached at full intensity.</summary>
    public const float PhantomSoundIntervalMin = 5f;

    /// <summary>Longest gap between phantom sounds, in seconds, at the Terrified threshold.</summary>
    public const float PhantomSoundIntervalMax = 10f;

    /// <summary>Shortest gap between stalker spawns, in seconds, reached at full intensity.</summary>
    public const float StalkerSpawnIntervalMin = 8f;

    /// <summary>Longest gap between stalker spawns, in seconds, at the Terrified threshold.</summary>
    public const float StalkerSpawnIntervalMax = 18f;

    /// <summary>Maximum number of authored variants alive at the same time per player (T26.3).</summary>
    public const int MaxActiveVariants = 1;

    /// <summary>Shortest gap between authored variant spawns, in seconds, reached at full intensity (T26.3).</summary>
    public const float VariantSpawnIntervalMin = 10f;

    /// <summary>Longest gap between authored variant spawns, in seconds, at the Terrified threshold (T26.3).</summary>
    public const float VariantSpawnIntervalMax = 22f;

    /// <summary>Extra spawn distance range beyond the light radius for FalseLoot and MimicShade, in pixels.</summary>
    public const float VariantSpawnDistanceRange = 160f;

    /// <summary>Seconds an authored variant needs to fade from transparent to fully visible.</summary>
    public const float VariantFadeInSeconds = 1.2f;

    /// <summary>Seconds an authored variant needs to dissolve after approach or lifetime expiry.</summary>
    public const float VariantDissolveSeconds = 0.7f;

    /// <summary>Distance in pixels at which FalseLoot dissolves on approach (temptation ends).</summary>
    public const float FalseLootApproachRadius = 72f;

    /// <summary>Seconds FalseLoot lingers when the player ignores it.</summary>
    public const float FalseLootLifetimeSeconds = 10f;

    /// <summary>Seconds MimicShade mirrors the player's movement before it fades.</summary>
    public const float MimicShadeLifetimeSeconds = 8f;

    /// <summary>Seconds the WhisperHint wisp drifts toward the objective before it fades.</summary>
    public const float WhisperHintLifetimeSeconds = 6f;

    /// <summary>Speed of the WhisperHint wisp toward the objective, in pixels per second.</summary>
    public const float WhisperHintSpeed = 40f;

    /// <summary>Offset from the player at which the WhisperHint wisp and whisper spawn, in pixels.</summary>
    public const float WhisperHintDistance = 80f;

    /// <summary>Size of the fixed variant removal buffer; active variants stay well below it, so it never grows.</summary>
    public const int VariantRemovalBufferCapacity = 8;

    /// <summary>Distance in pixels behind the player that a phantom sound appears to come from.</summary>
    public const float PhantomSoundDistance = 90f;

    /// <summary>Maximum lateral rotation of the phantom sound point, in radians, so it is never dead centre behind.</summary>
    public const float PhantomLateralSpread = 0.9f;

    /// <summary>Maximum absolute pitch offset of a phantom cue.</summary>
    public const float PhantomPitchRange = 0.15f;

    /// <summary>Relative jitter applied to the reloaded phantom-sound interval: <c>±20%</c>.</summary>
    public const float PhantomIntervalJitter = 0.2f;

    /// <summary>Size of the fixed removal buffer; stalkers are capped well below it, so it never grows.</summary>
    public const int RemovalBufferCapacity = 8;

    /// <summary>Phantom cue keys, picked deterministically by the xorshift32 state.</summary>
    private static readonly string[] _phantomCues =
    {
        AudioService.PhantomWhisperCue,
        AudioService.PhantomFootstepCue,
        AudioService.PhantomBreathCue,
    };

    private readonly EntityManager _entities;
    private readonly ComponentPool<HallucinationComponent> _hallucinations;
    private readonly ComponentPool<PhantomComponent> _phantoms;
    private readonly ComponentPool<HallucinationVariantComponent> _variants;
    private readonly ComponentPool<ZonePortalComponent> _portals;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<ColliderComponent> _colliders;
    private readonly ComponentPool<SpriteComponent> _sprites;
    private readonly EventBus? _events;

    // Reused every frame so destroying stalkers never allocates or mutates a dense span mid-iteration.
    private readonly int[] _removalBuffer = new int[RemovalBufferCapacity];

    // Same reuse rule for authored variants (T26.3).
    private readonly int[] _variantRemovalBuffer = new int[VariantRemovalBufferCapacity];

    /// <summary>
    /// Creates the system. <paramref name="events"/> is optional so a pure simulation (or a test) can run without an
    /// audio bus; without it no phantom cue is published, but the stalkers still spawn and dissolve.
    /// </summary>
    public DreadHallucinationSystem(EntityManager entities, EventBus? events = null)
    {
        ArgumentNullException.ThrowIfNull(entities);

        _entities = entities;
        _hallucinations = entities.GetPool<HallucinationComponent>();
        _phantoms = entities.GetPool<PhantomComponent>();
        _variants = entities.GetPool<HallucinationVariantComponent>();
        _portals = entities.GetPool<ZonePortalComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _stealths = entities.GetPool<StealthComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _colliders = entities.GetPool<ColliderComponent>();
        _sprites = entities.GetPool<SpriteComponent>();
        _events = events;
    }

    /// <summary>Number of live shadow stalkers, used by tests and the debug overlay.</summary>
    public int ActivePhantomCount => _phantoms.Count;

    /// <summary>Number of live authored variants (T26.3), used by tests and the debug overlay.</summary>
    public int ActiveVariantCount => _variants.Count;

    /// <summary>
    /// Hallucination intensity of a Dread value: <c>0</c> below the Terrified threshold, rising linearly to
    /// <c>1</c> at <see cref="StatsComponent.MaxDread"/>.
    /// </summary>
    public static float GetIntensity(float dread)
    {
        return Math.Clamp((dread - HallucinationDreadThreshold) / FullIntensityDreadSpan, 0f, 1f);
    }

    /// <summary>Gap between authored variant spawns, linearly shortened from the maximum to the minimum by intensity.</summary>
    public static float GetVariantSpawnInterval(float intensity)
    {
        return VariantSpawnIntervalMax
            - ((VariantSpawnIntervalMax - VariantSpawnIntervalMin) * Math.Clamp(intensity, 0f, 1f));
    }

    /// <summary>Gap between phantom sounds, linearly shortened from the maximum to the minimum by intensity.</summary>
    public static float GetPhantomSoundInterval(float intensity)
    {
        return PhantomSoundIntervalMax
            - ((PhantomSoundIntervalMax - PhantomSoundIntervalMin) * Math.Clamp(intensity, 0f, 1f));
    }

    /// <summary>Gap between stalker spawns, linearly shortened from the maximum to the minimum by intensity.</summary>
    public static float GetStalkerSpawnInterval(float intensity)
    {
        return StalkerSpawnIntervalMax
            - ((StalkerSpawnIntervalMax - StalkerSpawnIntervalMin) * Math.Clamp(intensity, 0f, 1f));
    }

    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);

        ReadOnlySpan<int> players = _hallucinations.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            UpdatePlayer(players[i], step);
        }

        UpdatePhantoms(step);
        UpdateVariants(step);
    }

    /// <summary>Refreshes the episode state, the phantom-sound timer and the stalker-spawn timer of one player.</summary>
    private void UpdatePlayer(int player, float dt)
    {
        if (!_stats.Contains(player)
            || !_stealths.Contains(player)
            || !_transforms.Contains(player)
            || !_zones.TryGet(player, out ZoneComponent zone))
        {
            return;
        }

        ref HallucinationComponent hallucination = ref _hallucinations.Get(player);
        StatsComponent stats = _stats.Get(player);
        bool active = zone.Kind == ZoneKind.Dark
            && stats.CurrentHealth > 0f
            && stats.CurrentDread >= HallucinationDreadThreshold;

        if (!active)
        {
            hallucination.IsHallucinating = false;
            hallucination.Intensity = 0f;
            hallucination.PhantomSoundTimer = 0f;
            hallucination.StalkerSpawnTimer = 0f;
            hallucination.VariantSpawnTimer = 0f;
            return;
        }

        float intensity = GetIntensity(stats.CurrentDread);
        hallucination.Intensity = intensity;

        if (!hallucination.IsHallucinating)
        {
            // A fresh episode opens with a warning cue after half an interval, then escalates from there.
            hallucination.IsHallucinating = true;
            hallucination.PhantomSoundTimer = GetPhantomSoundInterval(intensity) * 0.5f;
            hallucination.StalkerSpawnTimer = GetStalkerSpawnInterval(intensity);
            hallucination.VariantSpawnTimer = GetVariantSpawnInterval(intensity);
            return;
        }

        UpdatePhantomSound(player, ref hallucination, dt, intensity);
        UpdateStalkerSpawn(player, ref hallucination, dt, intensity, in zone);
        UpdateVariantSpawn(player, ref hallucination, dt, intensity, in zone);
    }

    /// <summary>Counts down the cue timer and publishes a positional phantom sound when it fires.</summary>
    private void UpdatePhantomSound(int player, ref HallucinationComponent hallucination, float dt, float intensity)
    {
        hallucination.PhantomSoundTimer -= dt;

        if (hallucination.PhantomSoundTimer > 0f)
        {
            return;
        }

        int cueIndex = (int)(NextFloat(ref hallucination.RandomState) * _phantomCues.Length);

        if (cueIndex >= _phantomCues.Length)
        {
            cueIndex = _phantomCues.Length - 1;
        }

        Vector2 position = GetPhantomSoundPosition(player, ref hallucination);
        float pitch = ((NextFloat(ref hallucination.RandomState) * 2f) - 1f) * PhantomPitchRange;

        _events?.Publish(new PhantomSoundEvent(player, position, _phantomCues[cueIndex], pitch));

        float jitter = 1f - PhantomIntervalJitter + (NextFloat(ref hallucination.RandomState) * PhantomIntervalJitter * 2f);
        hallucination.PhantomSoundTimer = GetPhantomSoundInterval(intensity) * jitter;
    }

    /// <summary>Counts down the spawn timer and adds one stalker while the cap allows it.</summary>
    private void UpdateStalkerSpawn(
        int player,
        ref HallucinationComponent hallucination,
        float dt,
        float intensity,
        in ZoneComponent zone)
    {
        hallucination.StalkerSpawnTimer -= dt;

        if (hallucination.StalkerSpawnTimer > 0f)
        {
            return;
        }

        if (CountPhantoms(player) < MaxActivePhantoms)
        {
            SpawnPhantom(player, ref hallucination, in zone);
        }

        hallucination.StalkerSpawnTimer = GetStalkerSpawnInterval(intensity);
    }

    /// <summary>Counts down the variant timer and adds one authored false signal while the cap allows it (T26.3).</summary>
    private void UpdateVariantSpawn(
        int player,
        ref HallucinationComponent hallucination,
        float dt,
        float intensity,
        in ZoneComponent zone)
    {
        hallucination.VariantSpawnTimer -= dt;

        if (hallucination.VariantSpawnTimer > 0f)
        {
            return;
        }

        if (CountVariants(player) < MaxActiveVariants)
        {
            SpawnVariant(player, ref hallucination, in zone);
        }

        hallucination.VariantSpawnTimer = GetVariantSpawnInterval(intensity);
    }

    /// <summary>Creates one inert authored variant with deterministic seeding and an existing sprite and cue.</summary>
    private void SpawnVariant(int player, ref HallucinationComponent hallucination, in ZoneComponent zone)
    {
        int kindIndex = (int)(NextFloat(ref hallucination.RandomState) * HallucinationVariantCatalog.VariantCount);

        if (kindIndex >= HallucinationVariantCatalog.VariantCount)
        {
            kindIndex = HallucinationVariantCatalog.VariantCount - 1;
        }

        HallucinationVariantKind kind = (HallucinationVariantKind)kindIndex;
        Vector2 playerPosition = _transforms.Get(player).Position;
        Vector2 spawnPosition;
        Vector2 velocity = Vector2.Zero;
        Vector2 facing = new(0f, 1f);
        string cueKey;
        float lifetime;

        if (kind == HallucinationVariantKind.WhisperHint)
        {
            Vector2 direction = GetWhisperHintDirection(playerPosition, ref hallucination.RandomState);
            spawnPosition = playerPosition + (direction * WhisperHintDistance);
            velocity = direction * WhisperHintSpeed;
            facing = direction;
            lifetime = WhisperHintLifetimeSeconds;
            cueKey = AudioService.PhantomWhisperCue;
        }
        else
        {
            float clearRadius = MathF.Max(zone.LanternLightRadius, zone.UnlitLightRadius) + PhantomSpawnMargin;
            float distance = clearRadius + (NextFloat(ref hallucination.RandomState) * VariantSpawnDistanceRange);
            float angle = NextFloat(ref hallucination.RandomState) * MathF.Tau;
            spawnPosition = playerPosition + new Vector2(MathF.Cos(angle) * distance, MathF.Sin(angle) * distance);

            if (kind == HallucinationVariantKind.FalseLoot)
            {
                lifetime = FalseLootLifetimeSeconds;
                cueKey = AudioService.PickupCue;
            }
            else
            {
                lifetime = MimicShadeLifetimeSeconds;
                cueKey = AudioService.PhantomFootstepCue;
            }
        }

        float pitch = ((NextFloat(ref hallucination.RandomState) * 2f) - 1f) * PhantomPitchRange;
        _events?.Publish(new PhantomSoundEvent(player, spawnPosition, cueKey, pitch));

        int variant = _entities.CreateEntity();
        TransformComponent variantTransform = new(spawnPosition);
        variantTransform.FacingDirection = facing;
        HallucinationVariantDefinition definition = HallucinationVariantCatalog.Get(kind);

        _entities.AddComponent(variant, variantTransform);
        _entities.AddComponent(variant, new VelocityComponent(velocity, WhisperHintSpeed));
        _entities.AddComponent(variant, new ColliderComponent(
            new Rectangle(0, 0, (int)PhantomColliderSize, (int)PhantomColliderSize),
            Vector2.Zero,
            isSolid: false));
        _entities.AddComponent(variant, new SpriteComponent(definition.SpriteKey)
        {
            Tint = new Color(255, 255, 255, 0),
        });
        _entities.AddComponent(variant, new HallucinationVariantComponent(player, kind, lifetime));
    }

    /// <summary>Creates one inert shadow stalker outside the light radius, at a deterministic angle.</summary>
    private void SpawnPhantom(int player, ref HallucinationComponent hallucination, in ZoneComponent zone)
    {
        float clearRadius = MathF.Max(zone.LanternLightRadius, zone.UnlitLightRadius) + PhantomSpawnMargin;
        float distance = clearRadius + (NextFloat(ref hallucination.RandomState) * PhantomSpawnDistanceRange);
        float angle = NextFloat(ref hallucination.RandomState) * MathF.Tau;
        Vector2 offset = new(MathF.Cos(angle) * distance, MathF.Sin(angle) * distance);
        Vector2 spawnPosition = _transforms.Get(player).Position + offset;

        int phantom = _entities.CreateEntity();

        _entities.AddComponent(phantom, new TransformComponent(spawnPosition));
        _entities.AddComponent(phantom, new VelocityComponent(PhantomSpeed));
        _entities.AddComponent(phantom, new ColliderComponent(
            new Rectangle(0, 0, (int)PhantomColliderSize, (int)PhantomColliderSize),
            Vector2.Zero,
            isSolid: false));
        _entities.AddComponent(phantom, new SpriteComponent(PhantomTextureKey)
        {
            Tint = new Color(255, 255, 255, 0),
        });
        _entities.AddComponent(phantom, new PhantomComponent(player));
    }

    /// <summary>
    /// Moves every stalker toward its player, resolves the lantern-light and touch dissolution, writes the render
    /// alpha and destroys finished stalkers through a pre-allocated buffer.
    /// </summary>
    private void UpdatePhantoms(float dt)
    {
        ReadOnlySpan<int> phantoms = _phantoms.Entities;
        int removalCount = 0;

        for (int i = 0; i < phantoms.Length && removalCount < _removalBuffer.Length; i++)
        {
            int entity = phantoms[i];

            if (!_transforms.Contains(entity))
            {
                _removalBuffer[removalCount++] = entity;
                continue;
            }

            ref PhantomComponent phantom = ref _phantoms.Get(entity);
            phantom.Age += dt;

            ref TransformComponent transform = ref _transforms.Get(entity);
            bool hasOwner = TryGetOwnerState(
                phantom.OwnerPlayerId,
                out Vector2 ownerPosition,
                out bool isLanternLit,
                out float lightRadius);

            if (hasOwner)
            {
                Vector2 toOwner = ownerPosition - transform.Position;
                float distanceSquared = toOwner.LengthSquared();

                if (!phantom.IsDissolving)
                {
                    bool inLanternLight = isLanternLit
                        && lightRadius > 0f
                        && distanceSquared <= lightRadius * lightRadius;
                    bool touchingPlayer = distanceSquared <= PhantomTouchRadius * PhantomTouchRadius;

                    phantom.IsDissolving = inLanternLight || touchingPlayer;
                }

                if (!phantom.IsDissolving && distanceSquared > 0f)
                {
                    Vector2 direction = toOwner / MathF.Sqrt(distanceSquared);
                    transform.FacingDirection = direction;
                    SetVelocity(entity, direction * PhantomSpeed);
                }
            }
            else
            {
                // The episode ended (Dread left the band) or the owner died: the stalker fades away harmlessly.
                phantom.IsDissolving = true;
            }

            AdvancePhantomFade(entity, ref phantom, dt);

            if (phantom.IsDissolving && phantom.DissolveProgress >= 1f)
            {
                _removalBuffer[removalCount++] = entity;
            }
        }

        for (int i = 0; i < removalCount; i++)
        {
            _entities.DestroyEntity(_removalBuffer[i]);
        }
    }

    /// <summary>
    /// Moves each authored variant per its rule (T26.3). Lantern light and an ended episode — for example a
    /// campfire rest clearing Dread — destroy the variant in the same frame; approach and lifetime expiry fade it.
    /// Finished variants are destroyed through the pre-allocated buffer.
    /// </summary>
    private void UpdateVariants(float dt)
    {
        ReadOnlySpan<int> variants = _variants.Entities;
        int removalCount = 0;

        for (int i = 0; i < variants.Length && removalCount < _variantRemovalBuffer.Length; i++)
        {
            int entity = variants[i];

            if (!_transforms.Contains(entity))
            {
                _variantRemovalBuffer[removalCount++] = entity;
                continue;
            }

            ref HallucinationVariantComponent variant = ref _variants.Get(entity);
            variant.Age += dt;

            ref TransformComponent transform = ref _transforms.Get(entity);
            bool hasOwner = TryGetOwnerState(
                variant.OwnerPlayerId,
                out Vector2 ownerPosition,
                out bool isLanternLit,
                out float lightRadius);

            if (!hasOwner)
            {
                _variantRemovalBuffer[removalCount++] = entity;
                continue;
            }

            Vector2 toOwner = ownerPosition - transform.Position;
            float distanceSquared = toOwner.LengthSquared();
            bool inLanternLight = isLanternLit
                && lightRadius > 0f
                && distanceSquared <= lightRadius * lightRadius;

            if (inLanternLight)
            {
                _variantRemovalBuffer[removalCount++] = entity;
                continue;
            }

            if (!variant.IsDissolving)
            {
                if (variant.Kind == HallucinationVariantKind.FalseLoot
                    && distanceSquared <= FalseLootApproachRadius * FalseLootApproachRadius)
                {
                    variant.IsDissolving = true;
                }
                else if (variant.Kind == HallucinationVariantKind.MimicShade)
                {
                    MirrorOwnerMovement(variant.OwnerPlayerId, entity, ref transform);
                }
                else if (variant.Kind == HallucinationVariantKind.WhisperHint)
                {
                    ApplyWhisperHintDirection(entity, ref transform);
                }

                if (!variant.IsDissolving && variant.Age >= variant.Lifetime)
                {
                    variant.IsDissolving = true;
                }
            }

            AdvanceVariantFade(entity, ref variant, dt);

            if (variant.IsDissolving && variant.DissolveProgress >= 1f)
            {
                _variantRemovalBuffer[removalCount++] = entity;
            }
        }

        for (int i = 0; i < removalCount; i++)
        {
            _entities.DestroyEntity(_variantRemovalBuffer[i]);
        }
    }

    /// <summary>Advances the fade-in or the dissolve of one variant and mirrors its opacity into the sprite tint.</summary>
    private void AdvanceVariantFade(int entity, ref HallucinationVariantComponent variant, float dt)
    {
        if (variant.IsDissolving)
        {
            SetVelocity(entity, Vector2.Zero);
            variant.DissolveProgress = MathF.Min(
                variant.DissolveProgress + (dt / VariantDissolveSeconds),
                1f);
            variant.Opacity = 1f - variant.DissolveProgress;
        }
        else
        {
            variant.Opacity = MathF.Min(variant.Age / VariantFadeInSeconds, 1f);
        }

        if (_sprites.TryGet(entity, out SpriteComponent sprite))
        {
            Color tint = sprite.Tint;
            sprite.Tint = new Color(
                tint.R,
                tint.G,
                tint.B,
                (byte)MathF.Round(Math.Clamp(variant.Opacity, 0f, 1f) * 255f));
            _sprites.Get(entity) = sprite;
        }
    }

    /// <summary>Copies the owner's facing and velocity onto a MimicShade, so the shadow mirrors every step.</summary>
    private void MirrorOwnerMovement(int owner, int entity, ref TransformComponent transform)
    {
        if (_transforms.TryGet(owner, out TransformComponent ownerTransform))
        {
            transform.FacingDirection = ownerTransform.FacingDirection;
        }

        if (_velocities.TryGet(owner, out VelocityComponent ownerVelocity))
        {
            SetVelocity(entity, ownerVelocity.Velocity);
        }
    }

    /// <summary>Points a WhisperHint wisp toward the nearest zone portal when it has no direction yet.</summary>
    private void ApplyWhisperHintDirection(int entity, ref TransformComponent transform)
    {
        if (!_velocities.TryGet(entity, out VelocityComponent velocity) || velocity.Velocity.LengthSquared() > 0f)
        {
            return;
        }

        if (TryGetNearestPortalDirection(transform.Position, out Vector2 direction))
        {
            SetVelocity(entity, direction * WhisperHintSpeed);
            transform.FacingDirection = direction;
        }
    }

    /// <summary>Direction toward the nearest zone portal, or a seeded angle when the zone has no portal.</summary>
    private Vector2 GetWhisperHintDirection(Vector2 origin, ref uint state)
    {
        if (TryGetNearestPortalDirection(origin, out Vector2 direction))
        {
            return direction;
        }

        float angle = NextFloat(ref state) * MathF.Tau;
        return new Vector2(MathF.Cos(angle), MathF.Sin(angle));
    }

    /// <summary>Finds the nearest portal to <paramref name="origin"/> and returns its normalized direction.</summary>
    private bool TryGetNearestPortalDirection(Vector2 origin, out Vector2 direction)
    {
        direction = Vector2.Zero;
        ReadOnlySpan<int> portals = _portals.Entities;
        float bestDistanceSquared = float.MaxValue;

        for (int i = 0; i < portals.Length; i++)
        {
            int portal = portals[i];

            if (!_transforms.TryGet(portal, out TransformComponent transform))
            {
                continue;
            }

            Vector2 delta = transform.Position - origin;
            float distanceSquared = delta.LengthSquared();

            if (distanceSquared > 0f && distanceSquared < bestDistanceSquared)
            {
                bestDistanceSquared = distanceSquared;
                direction = delta;
            }
        }

        if (bestDistanceSquared == float.MaxValue)
        {
            return false;
        }

        direction /= MathF.Sqrt(bestDistanceSquared);
        return true;
    }

    /// <summary>Number of live variants owned by one player.</summary>
    private int CountVariants(int player)
    {
        int count = 0;
        ReadOnlySpan<HallucinationVariantComponent> variants = _variants.Components;

        for (int i = 0; i < variants.Length; i++)
        {
            if (variants[i].OwnerPlayerId == player)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Advances the fade-in or the dissolve, stops a dissolving stalker and mirrors the opacity into the sprite
    /// tint so the normal render pass fades it out without any renderer change.
    /// </summary>
    private void AdvancePhantomFade(int entity, ref PhantomComponent phantom, float dt)
    {
        if (phantom.IsDissolving)
        {
            SetVelocity(entity, Vector2.Zero);
            phantom.DissolveProgress = MathF.Min(
                phantom.DissolveProgress + (dt / PhantomDissolveSeconds),
                1f);
            phantom.Opacity = 1f - phantom.DissolveProgress;
        }
        else
        {
            phantom.Opacity = MathF.Min(phantom.Age / PhantomFadeInSeconds, 1f);
        }

        if (_sprites.TryGet(entity, out SpriteComponent sprite))
        {
            Color tint = sprite.Tint;
            sprite.Tint = new Color(
                tint.R,
                tint.G,
                tint.B,
                (byte)MathF.Round(Math.Clamp(phantom.Opacity, 0f, 1f) * 255f));
            _sprites.Get(entity) = sprite;
        }
    }

    /// <summary>Writes a velocity when the stalker has one; a hand-built test entity may omit it.</summary>
    private void SetVelocity(int entity, Vector2 velocity)
    {
        if (_velocities.TryGet(entity, out VelocityComponent current))
        {
            current.Velocity = velocity;
            _velocities.Get(entity) = current;
        }
    }

    /// <summary>
    /// Reads the light context of a stalker owner: the player must be alive, still hallucinating and still in a dark
    /// zone. A failure dissolves the stalker instead of leaving an orphan behind.
    /// </summary>
    private bool TryGetOwnerState(
        int owner,
        out Vector2 position,
        out bool isLanternLit,
        out float lightRadius)
    {
        position = default;
        isLanternLit = false;
        lightRadius = 0f;

        if (!_transforms.TryGet(owner, out TransformComponent transform)
            || !_stats.TryGet(owner, out StatsComponent stats)
            || stats.CurrentHealth <= 0f
            || !_stealths.TryGet(owner, out StealthComponent stealth)
            || !_hallucinations.TryGet(owner, out HallucinationComponent hallucination)
            || !hallucination.IsHallucinating
            || !_zones.TryGet(owner, out ZoneComponent zone)
            || zone.Kind != ZoneKind.Dark)
        {
            return false;
        }

        position = transform.Position;
        isLanternLit = stealth.IsLanternLit;
        lightRadius = MathF.Max(zone.LanternLightRadius, 0f);
        return true;
    }

    /// <summary>Number of live stalkers owned by one player.</summary>
    private int CountPhantoms(int player)
    {
        int count = 0;
        ReadOnlySpan<PhantomComponent> phantoms = _phantoms.Components;

        for (int i = 0; i < phantoms.Length; i++)
        {
            if (phantoms[i].OwnerPlayerId == player)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Point behind the player that a phantom cue appears to come from, rotated by a small random angle.</summary>
    private Vector2 GetPhantomSoundPosition(int player, ref HallucinationComponent hallucination)
    {
        Vector2 facing = _transforms.Get(player).FacingDirection;

        if (facing.LengthSquared() <= 0f)
        {
            facing = new Vector2(0f, 1f);
        }
        else
        {
            facing = Vector2.Normalize(facing);
        }

        float lateral = ((NextFloat(ref hallucination.RandomState) * 2f) - 1f) * PhantomLateralSpread;
        float cos = MathF.Cos(lateral);
        float sin = MathF.Sin(lateral);
        Vector2 behind = -facing;
        Vector2 direction = new(
            (behind.X * cos) - (behind.Y * sin),
            (behind.X * sin) + (behind.Y * cos));

        return _transforms.Get(player).Position + (direction * PhantomSoundDistance);
    }

    /// <summary>Deterministic xorshift32 sample in the <c>[0,1)</c> range; a zero state is repaired first.</summary>
    private static float NextFloat(ref uint state)
    {
        if (state == 0u)
        {
            state = HallucinationComponent.DefaultSeed;
        }

        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;

        return (state & 0x00FFFFFFu) / 16777216f;
    }
}
