using Microsoft.Xna.Framework;
using Vaelmoor.Components;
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

    /// <summary>
    /// Hallucination intensity of a Dread value: <c>0</c> below the Terrified threshold, rising linearly to
    /// <c>1</c> at <see cref="StatsComponent.MaxDread"/>.
    /// </summary>
    public static float GetIntensity(float dread)
    {
        return Math.Clamp((dread - HallucinationDreadThreshold) / FullIntensityDreadSpan, 0f, 1f);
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
            return;
        }

        UpdatePhantomSound(player, ref hallucination, dt, intensity);
        UpdateStalkerSpawn(player, ref hallucination, dt, intensity, in zone);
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
