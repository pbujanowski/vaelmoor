using System.Diagnostics;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;

using Vaelmoor.Components;
using Vaelmoor.Systems;

namespace Vaelmoor.Services;

/// <summary>
/// Playback target of <see cref="AudioService"/>. The MonoGame implementation is <see cref="SoundEffectOutput"/>;
/// tests use a fake that records calls, so the cue, pitch and crossfade rules run without audio hardware.
/// </summary>
public interface IAudioOutput : IDisposable
{
    /// <summary>Plays a one-shot sound. Missing assets are a no-op.</summary>
    void Play(string key, float volume, float pitch);

    /// <summary>Starts or restarts a looping sound at the given volume. Missing assets are a no-op.</summary>
    void StartLoop(string key, float volume);

    /// <summary>Changes the volume of a running loop. Unknown loops are a no-op.</summary>
    void SetLoopVolume(string key, float volume);

    /// <summary>Stops a running loop. Unknown loops are a no-op.</summary>
    void StopLoop(string key);

    /// <summary>Stops every running loop.</summary>
    void StopAll();
}

/// <summary>Adaptive music layer selected from the game state (T24.2).</summary>
public enum MusicLayer
{
    /// <summary>Default calm layer for exploration and camp.</summary>
    Explore,

    /// <summary>Layer for an aggroed or nearby hostile enemy.</summary>
    Combat,

    /// <summary>Layer that rises with Dread at or above the T21.2 threshold.</summary>
    Dread,

    /// <summary>Layer that overrides every other layer during a live boss encounter.</summary>
    Boss,
}

/// <summary>
/// Event-driven audio of the game (T5.1). It subscribes to <see cref="DamageDealtEvent"/>, <see cref="EntityDiedEvent"/>,
/// <see cref="ItemCollectedEvent"/>, <see cref="HitDefendedEvent"/>, <see cref="ZoneChangedEvent"/> and
/// <see cref="DreadThresholdChangedEvent"/>, so combat, loot and
/// zone systems never call audio directly (AGENTS.md event-driven rule). One-shot cues are positional: the volume and the
/// pitch depend on the distance from the player, who is the listener. Ambient loops crossfade on a zone change.
/// The handler runs inside <c>Update()</c>, so it reads pools and plays fixed-string keys without allocating.
/// </summary>
public sealed class AudioService : IDisposable
{
    /// <summary>Legacy cue of a melee or ranged swing; kept for compatibility with existing callers.</summary>
    public const string SwingCue = "sfx_sword_swing";

    /// <summary>Cue of a light hit impact (T11.2).</summary>
    public const string HitLightCue = "sfx_hit_light";

    /// <summary>Cue of a heavy hit impact (T11.2).</summary>
    public const string HitHeavyCue = "sfx_hit_heavy";

    /// <summary>Cue of a strike absorbed by a raised block (T11.2).</summary>
    public const string BlockThudCue = "sfx_block_thud";

    /// <summary>Cue of a backstab or critical hit (T11.2).</summary>
    public const string BackstabCriticalCue = "sfx_backstab_critical";

    /// <summary>Cue of a class dodge (T11.2); the universal backstep keeps <see cref="BackstepCue"/>.</summary>
    public const string DodgeCue = "sfx_dodge";

    /// <summary>Cue of a non-player attacker starting an attack windup (T11.2).</summary>
    public const string EnemyAttackWindupCue = "sfx_enemy_attack_windup";

    /// <summary>Damage at or above which a hit plays the heavy impact cue (T11.2).</summary>
    public const float HeavyHitThreshold = 20f;

    /// <summary>Cue of a blocked or parried hit.</summary>
    public const string ParryCue = "sfx_parry";

    /// <summary>Cue of a hit that clanged off a raised directional guard (T7.1b).</summary>
    public const string GuardClankCue = "sfx_guard_clank";

    /// <summary>Cue of a guard that reached the break threshold and staggered its holder (T7.2).</summary>
    public const string GuardBreakCue = "sfx_guard_break";

    /// <summary>Cue of the grounded quick backstep (T7.2).</summary>
    public const string BackstepCue = "sfx_backstep";

    /// <summary>Cue of the one-frame windup glint (T7.2).</summary>
    public const string TelegraphGlintCue = "sfx_telegraph_glint";

    /// <summary>Cue of a dying entity.</summary>
    public const string DeathCue = "sfx_entity_die";

    /// <summary>Cue of a collected world drop.</summary>
    public const string PickupCue = "sfx_item_pickup";

    /// <summary>Cue played when Dread enters the Rattled band; a heartbeat-like warning (T6.4).</summary>
    public const string DreadRattledCue = "sfx_dread_rattled";

    /// <summary>Cue played when Dread enters the Terrified band; a whisper-like warning (T6.4).</summary>
    public const string DreadTerrifiedCue = "sfx_dread_terrified";

    /// <summary>Seamless heartbeat and whisper loop layered under high Dread (T21.2).</summary>
    public const string DreadPulseCue = "sfx_dread_pulse";

    /// <summary>Dread at which the dread pulse starts; same threshold as the Rattled band (T21.2).</summary>
    public const float DreadPulseMinDread = StealthSystem.RattledDreadThreshold;

    /// <summary>Pulse volume at maximum Dread before the master and SFX gains (T21.2): 0.65.</summary>
    public const float DreadPulseMaxVolume = 0.65f;

    /// <summary>Volume change per second while the pulse follows a changing Dread value (T21.2).</summary>
    public const float DreadPulseFadePerSecond = 1f;

    /// <summary>Phantom whisper of a high-Dread hallucination; nothing is actually there (T7.4).</summary>
    public const string PhantomWhisperCue = "sfx_phantom_whisper";

    /// <summary>Phantom footsteps of a high-Dread hallucination; no enemy is walking (T7.4).</summary>
    public const string PhantomFootstepCue = "sfx_phantom_footstep";

    /// <summary>Phantom breath of a high-Dread hallucination; a stalker dissolving at the player (T7.4).</summary>
    public const string PhantomBreathCue = "sfx_phantom_breath";

    /// <summary>Cue of a discovered bestiary clue or lore altar (T8.4).</summary>
    public const string LoreDiscoverCue = "sfx_lore_discover";

    /// <summary>Random pitch spread applied to footstep cues, so repeated steps do not sound mechanical (T10.3).</summary>
    public const float FootstepPitchVariation = 0.08f;

    /// <summary>Length of the ambient crossfade, in seconds.</summary>
    public const float DefaultCrossfadeSeconds = 1.5f;

    /// <summary>Explore music layer key (T24.2).</summary>
    public const string MusicExploreKey = "bgm_explore";

    /// <summary>Combat music layer key (T24.2).</summary>
    public const string MusicCombatKey = "bgm_combat";

    /// <summary>Dread music layer key (T24.2).</summary>
    public const string MusicDreadKey = "bgm_dread";

    /// <summary>Boss music layer key (T24.2).</summary>
    public const string MusicBossKey = "bgm_boss";

    /// <summary>Dread at which the dread music layer starts to rise; same threshold as the T21.2 heartbeat.</summary>
    public const float DreadMusicMinDread = StealthSystem.RattledDreadThreshold;

    /// <summary>Distance in pixels at which an idle hostile enemy already counts as combat (T24.2).</summary>
    public const float CombatProximityDistance = 420f;

    /// <summary>Distance in pixels at which a one-shot cue becomes silent.</summary>
    public const float DefaultHearingDistance = 900f;

    /// <summary>Pitch drop at the hearing distance, in semitones of MonoGame pitch (-1..1).</summary>
    public const float DefaultPitchRange = 0.3f;

    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<AIComponent> _ais;
    private readonly ComponentPool<BossComponent> _bosses;
    private readonly ComponentPool<FactionComponent> _factions;
    private readonly EventBus _events;
    private readonly IAudioOutput _output;
    private readonly Action<DamageDealtEvent> _damageHandler;
    private readonly Action<EntityDiedEvent> _deathHandler;
    private readonly Action<ItemCollectedEvent> _pickupHandler;
    private readonly Action<HitDefendedEvent> _defendedHandler;
    private readonly Action<GuardClankEvent> _guardClankHandler;
    private readonly Action<GuardBreakEvent> _guardBreakHandler;
    private readonly Action<BackstepEvent> _backstepHandler;
    private readonly Action<TelegraphGlintEvent> _telegraphGlintHandler;
    private readonly Action<DodgeEvent> _dodgeHandler;
    private readonly Action<EnemyAttackWindupEvent> _enemyAttackWindupHandler;
    private readonly Action<FootstepEvent> _footstepHandler;
    private readonly Action<ZoneChangedEvent> _zoneHandler;
    private readonly Action<DreadThresholdChangedEvent> _dreadThresholdHandler;
    private readonly Action<PhantomSoundEvent> _phantomSoundHandler;
    private readonly Action<WorldPropMessageEvent> _worldPropMessageHandler;
    private readonly Action<CampfireRestedEvent> _campfireRestedHandler;
    private readonly Action<PlayerDiedEvent> _playerDiedHandler;
    private readonly Action<PlayerRespawnedEvent> _playerRespawnedHandler;
    private readonly float _crossfadeSeconds;
    private readonly Random _random = new();

    private string _ambientKey = string.Empty;
    private string _previousAmbientKey = string.Empty;
    private float _fadeElapsed;
    private float _masterVolume = 1f;
    private float _sfxVolume = 1f;
    private float _ambientVolumeGain = 1f;
    private Vector2 _listener;
    private bool _disposed;
    private bool _dreadPulseStarted;
    private bool _dreadPulseSuppressed;
    private float _exploreMusicWeight;
    private float _combatMusicWeight;
    private float _dreadMusicWeight;
    private float _bossMusicWeight;
    private bool _exploreMusicStarted;
    private bool _combatMusicStarted;
    private bool _dreadMusicStarted;
    private bool _bossMusicStarted;
    private bool _musicSilenced;
    private bool _musicSnap;

    public AudioService(EntityManager entities, EventBus events, IAudioOutput output, float crossfadeSeconds = DefaultCrossfadeSeconds)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(output);

        _transforms = entities.GetPool<TransformComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _stealths = entities.GetPool<StealthComponent>();
        _ais = entities.GetPool<AIComponent>();
        _bosses = entities.GetPool<BossComponent>();
        _factions = entities.GetPool<FactionComponent>();
        _events = events;
        _output = output;
        _crossfadeSeconds = MathF.Max(crossfadeSeconds, 0f);
        HearingDistance = DefaultHearingDistance;
        PitchRange = DefaultPitchRange;

        // Cached delegates, so Dispose can unsubscribe exactly the handlers that were subscribed.
        _damageHandler = OnDamageDealt;
        _deathHandler = OnEntityDied;
        _pickupHandler = OnItemCollected;
        _defendedHandler = OnHitDefended;
        _guardClankHandler = OnGuardClank;
        _guardBreakHandler = OnGuardBreak;
        _backstepHandler = OnBackstep;
        _telegraphGlintHandler = OnTelegraphGlint;
        _dodgeHandler = OnDodge;
        _enemyAttackWindupHandler = OnEnemyAttackWindup;
        _footstepHandler = OnFootstep;
        _zoneHandler = OnZoneChanged;
        _dreadThresholdHandler = OnDreadThresholdChanged;
        _phantomSoundHandler = OnPhantomSound;
        _worldPropMessageHandler = OnWorldPropMessage;
        _campfireRestedHandler = OnCampfireRested;
        _playerDiedHandler = OnPlayerDied;
        _playerRespawnedHandler = OnPlayerRespawned;

        events.Subscribe(_damageHandler);
        events.Subscribe(_deathHandler);
        events.Subscribe(_pickupHandler);
        events.Subscribe(_defendedHandler);
        events.Subscribe(_guardClankHandler);
        events.Subscribe(_guardBreakHandler);
        events.Subscribe(_backstepHandler);
        events.Subscribe(_telegraphGlintHandler);
        events.Subscribe(_dodgeHandler);
        events.Subscribe(_enemyAttackWindupHandler);
        events.Subscribe(_footstepHandler);
        events.Subscribe(_zoneHandler);
        events.Subscribe(_dreadThresholdHandler);
        events.Subscribe(_phantomSoundHandler);
        events.Subscribe(_worldPropMessageHandler);
        events.Subscribe(_campfireRestedHandler);
        events.Subscribe(_playerDiedHandler);
        events.Subscribe(_playerRespawnedHandler);
    }

    /// <summary>Overall gain of every cue and loop, in the 0..1 range.</summary>
    public float MasterVolume
    {
        get => _masterVolume;
        set
        {
            float clamped = ClampVolume(value);

            if (clamped == _masterVolume)
            {
                return;
            }

            _masterVolume = clamped;
            RefreshAmbientVolumes();
        }
    }

    /// <summary>Gain of one-shot cues on top of <see cref="MasterVolume"/>, in the 0..1 range.</summary>
    public float SfxVolume
    {
        get => _sfxVolume;
        set => _sfxVolume = ClampVolume(value);
    }

    /// <summary>Gain of ambient loops on top of <see cref="MasterVolume"/>, in the 0..1 range (T8.6).</summary>
    public float AmbientVolumeGain
    {
        get => _ambientVolumeGain;
        set
        {
            float clamped = ClampVolume(value);

            if (clamped == _ambientVolumeGain)
            {
                return;
            }

            _ambientVolumeGain = clamped;
            RefreshAmbientVolumes();
        }
    }

    /// <summary>Layer selected from the current game state (T24.2).</summary>
    public MusicLayer ActiveMusicLayer { get; private set; }

    /// <summary>True while campfire rest or player death cuts every music layer (T24.2).</summary>
    public bool IsMusicSilenced => _musicSilenced;

    /// <summary>Current gain of the explore music layer, scaled by the master and ambient settings (T24.2).</summary>
    public float ExploreMusicVolume => Math.Clamp(_exploreMusicWeight * MusicGain, 0f, 1f);

    /// <summary>Current gain of the combat music layer (T24.2).</summary>
    public float CombatMusicVolume => Math.Clamp(_combatMusicWeight * MusicGain, 0f, 1f);

    /// <summary>Current gain of the dread music layer (T24.2).</summary>
    public float DreadMusicVolume => Math.Clamp(_dreadMusicWeight * MusicGain, 0f, 1f);

    /// <summary>Current gain of the boss music layer (T24.2).</summary>
    public float BossMusicVolume => Math.Clamp(_bossMusicWeight * MusicGain, 0f, 1f);

    private float MusicGain => Math.Clamp(_masterVolume * _ambientVolumeGain, 0f, 1f);

    /// <summary>Distance in pixels at which a cue fades to silence.</summary>
    public float HearingDistance { get; }

    /// <summary>Pitch drop applied to cues at <see cref="HearingDistance"/>.</summary>
    public float PitchRange { get; }

    /// <summary>Ambient loop of the current zone; empty when the zone has no ambience.</summary>
    public string AmbientKey => _ambientKey;

    /// <summary>Ambient loop that is fading out after a zone change; empty when no crossfade runs.</summary>
    public string PreviousAmbientKey => _previousAmbientKey;

    /// <summary>Current volume of <see cref="AmbientKey"/>, already scaled by <see cref="MasterVolume"/> and <see cref="AmbientVolumeGain"/>.</summary>
    public float AmbientVolume { get; private set; }

    /// <summary>Current volume of <see cref="PreviousAmbientKey"/>.</summary>
    public float PreviousAmbientVolume { get; private set; }

    /// <summary>Player position that positional cues are measured from.</summary>
    public Vector2 ListenerPosition => _listener;

    /// <summary>Current volume of the high-Dread heartbeat loop, already scaled by the volume settings (T21.2).</summary>
    public float DreadPulseVolume { get; private set; }

    /// <summary>True while the high-Dread heartbeat loop is running (T21.2).</summary>
    public bool IsDreadPulseActive => _dreadPulseStarted;

    /// <summary>Selects the music layer for the given state: boss overrides combat, combat overrides dread, dread overrides explore (T24.2).</summary>
    public static MusicLayer SelectMusicLayer(bool bossActive, bool combatActive, float dread)
    {
        if (bossActive)
        {
            return MusicLayer.Boss;
        }

        if (combatActive)
        {
            return MusicLayer.Combat;
        }

        return GetDreadMusicWeight(dread) > 0f ? MusicLayer.Dread : MusicLayer.Explore;
    }

    /// <summary>Weight of the dread music layer for <paramref name="dread"/>: 0 below 50, linear rise to 1 at 100 Dread (T24.2).</summary>
    public static float GetDreadMusicWeight(float dread)
    {
        if (!float.IsFinite(dread) || dread <= DreadMusicMinDread)
        {
            return 0f;
        }

        float span = StatsComponent.MaxDread - DreadMusicMinDread;
        return span <= 0f ? 1f : Math.Clamp((dread - DreadMusicMinDread) / span, 0f, 1f);
    }

    /// <summary>Linear crossfade step: moves <paramref name="current"/> toward <paramref name="target"/> by <paramref name="dt"/> over the crossfade length (T24.2).</summary>
    public static float StepCrossfade(float current, float target, float dt, float crossfadeSeconds)
    {
        if (!float.IsFinite(crossfadeSeconds) || crossfadeSeconds <= 0f)
        {
            return target;
        }

        float step = MathF.Max(dt, 0f) / crossfadeSeconds;
        float delta = target - current;

        return MathF.Abs(delta) <= step ? target : current + (MathF.Sign(delta) * step);
    }

    /// <summary>
    /// Volume curve of the high-Dread pulse for <paramref name="dread"/>: 0 below 50, then a linear rise to
    /// <see cref="DreadPulseMaxVolume"/> at 100 Dread (T21.2).
    /// </summary>
    public static float GetDreadPulseVolume(float dread)
    {
        if (!float.IsFinite(dread) || dread <= DreadPulseMinDread)
        {
            return 0f;
        }

        float span = StatsComponent.MaxDread - DreadPulseMinDread;
        float t = span <= 0f ? 1f : Math.Clamp((dread - DreadPulseMinDread) / span, 0f, 1f);
        return t * DreadPulseMaxVolume;
    }

    /// <summary>
    /// Volume factor of a cue at <paramref name="distance"/> pixels: 1 at the listener, straight falloff to 0 at
    /// <paramref name="maxDistance"/>. A non-positive range is silent.
    /// </summary>
    public static float GetDistanceVolume(float distance, float maxDistance)
    {
        if (maxDistance <= 0f || distance >= maxDistance)
        {
            return 0f;
        }

        if (distance <= 0f)
        {
            return 1f;
        }

        return 1f - (distance / maxDistance);
    }

    /// <summary>
    /// Pitch offset of a cue at <paramref name="distance"/> pixels: 0 at the listener, <paramref name="pitchRange"/>
    /// lower at <paramref name="maxDistance"/>, so far hits sound duller.
    /// </summary>
    public static float GetDistancePitch(float distance, float maxDistance, float pitchRange = DefaultPitchRange)
    {
        if (maxDistance <= 0f || pitchRange <= 0f)
        {
            return 0f;
        }

        float falloff = GetDistanceVolume(distance, maxDistance);
        return -pitchRange * (1f - falloff);
    }

    /// <summary>Pitch of a connecting hit: heavier damage sounds lower.</summary>
    public static float GetDamagePitch(float amount)
    {
        return -MathF.Min(MathF.Max(amount, 0f) / 200f, 0.2f);
    }

    /// <summary>Applies the three persisted settings volume channels at once (T8.6).</summary>
    public void SetVolumes(float master, float sfx, float ambient)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _masterVolume = ClampVolume(master);
        _sfxVolume = ClampVolume(sfx);
        _ambientVolumeGain = ClampVolume(ambient);
        RefreshAmbientVolumes();
    }

    /// <summary>Advances the ambient crossfade and keeps the listener on the player.</summary>
    public void Update(float dt)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        float step = MathF.Max(dt, 0f);
        UpdateListener();
        UpdateDreadPulse(step);
        UpdateMusic(step);

        if (_fadeElapsed >= _crossfadeSeconds)
        {
            AmbientVolume = EffectiveAmbientVolume(1f, _ambientKey);
            return;
        }

        _fadeElapsed = MathF.Min(_fadeElapsed + step, _crossfadeSeconds);
        ApplyAmbientVolumes(_fadeElapsed / _crossfadeSeconds);

        if (_fadeElapsed >= _crossfadeSeconds)
        {
            CompleteCrossfade();
        }
    }

    /// <summary>
    /// Crossfades to the ambience of another zone. The old loop fades out over the crossfade length while the new loop
    /// fades in; an empty key fades everything out to silence.
    /// </summary>
    public void SetZone(string? ambientKey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        string key = string.IsNullOrWhiteSpace(ambientKey) ? string.Empty : ambientKey.Trim();

        if (string.Equals(key, _ambientKey, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (_previousAmbientKey.Length > 0)
        {
            _output.StopLoop(_previousAmbientKey);
        }

        _previousAmbientKey = _ambientKey;
        _ambientKey = key;
        _fadeElapsed = 0f;
        ResetMusicToExploreImmediate();

        if (_ambientKey.Length > 0)
        {
            _output.StartLoop(_ambientKey, 0f);
        }

        if (_crossfadeSeconds <= 0f)
        {
            CompleteCrossfade();
            return;
        }

        ApplyAmbientVolumes(0f);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _events.Unsubscribe(_damageHandler);
        _events.Unsubscribe(_deathHandler);
        _events.Unsubscribe(_pickupHandler);
        _events.Unsubscribe(_defendedHandler);
        _events.Unsubscribe(_guardClankHandler);
        _events.Unsubscribe(_guardBreakHandler);
        _events.Unsubscribe(_backstepHandler);
        _events.Unsubscribe(_telegraphGlintHandler);
        _events.Unsubscribe(_dodgeHandler);
        _events.Unsubscribe(_enemyAttackWindupHandler);
        _events.Unsubscribe(_footstepHandler);
        _events.Unsubscribe(_zoneHandler);
        _events.Unsubscribe(_dreadThresholdHandler);
        _events.Unsubscribe(_phantomSoundHandler);
        _events.Unsubscribe(_worldPropMessageHandler);
        _events.Unsubscribe(_campfireRestedHandler);
        _events.Unsubscribe(_playerDiedHandler);
        _events.Unsubscribe(_playerRespawnedHandler);

        _output.StopAll();
        _output.Dispose();
    }

    private void OnDamageDealt(DamageDealtEvent evt)
    {
        Vector2 position = TryGetPosition(evt.SourceId, out Vector2 sourcePosition) ? sourcePosition : _listener;
        string cue = evt.IsCrit
            ? BackstabCriticalCue
            : evt.Amount >= HeavyHitThreshold ? HitHeavyCue : HitLightCue;
        PlayCue(cue, position, GetDamagePitch(evt.Amount));
    }

    private void OnEntityDied(EntityDiedEvent evt)
    {
        Vector2 position = TryGetPosition(evt.EntityId, out Vector2 deathPosition) ? deathPosition : _listener;
        PlayCue(DeathCue, position, 0f);
    }

    private void OnItemCollected(ItemCollectedEvent evt)
    {
        Vector2 position = TryGetPosition(evt.CollectorId, out Vector2 pickupPosition) ? pickupPosition : _listener;
        PlayCue(PickupCue, position, 0f);
    }

    private void OnHitDefended(HitDefendedEvent evt)
    {
        if (evt.Outcome == DefenseOutcome.Evaded)
        {
            return;
        }

        Vector2 position = TryGetPosition(evt.DefenderId, out Vector2 defenderPosition) ? defenderPosition : _listener;
        string cue = evt.Outcome == DefenseOutcome.Parried ? ParryCue : BlockThudCue;
        PlayCue(cue, position, 0f);
    }

    /// <summary>Metallic clank of a strike that hit a raised guard (T7.1b).</summary>
    private void OnGuardClank(GuardClankEvent evt)
    {
        Vector2 position = TryGetPosition(evt.DefenderId, out Vector2 defenderPosition) ? defenderPosition : _listener;
        PlayCue(GuardClankCue, position, 0f);
    }

    /// <summary>Heavier shatter of a guard that broke open (T7.2).</summary>
    private void OnGuardBreak(GuardBreakEvent evt)
    {
        PlayCue(GuardBreakCue, evt.Position, 0f);
    }

    /// <summary>Crisp boot scrape of the grounded quick backstep (T7.2).</summary>
    private void OnBackstep(BackstepEvent evt)
    {
        PlayCue(BackstepCue, evt.Position, 0f);
    }

    /// <summary>Quick footwork cue of a class dodge entering its active window (T11.2).</summary>
    private void OnDodge(DodgeEvent evt)
    {
        PlayCue(DodgeCue, evt.Position, 0f);
    }

    /// <summary>Windup warning of a non-player attacker so the player can read and answer it (T11.2).</summary>
    private void OnEnemyAttackWindup(EnemyAttackWindupEvent evt)
    {
        PlayCue(EnemyAttackWindupCue, evt.Position, 0f);
    }

    /// <summary>Bright ping of the one-frame windup glint (T7.2).</summary>
    private void OnTelegraphGlint(TelegraphGlintEvent evt)
    {
        PlayCue(TelegraphGlintCue, evt.Position, 0f);
    }

    /// <summary>Surface-aware footstep cue named by the animation system (T7.2), slightly pitch-varied (T10.3).</summary>
    private void OnFootstep(FootstepEvent evt)
    {
        if (evt.CueKey.Length > 0)
        {
            float pitch = (((float)_random.NextDouble() * 2f) - 1f) * FootstepPitchVariation;
            PlayCue(evt.CueKey, evt.Position, pitch);
        }
    }

    private void OnZoneChanged(ZoneChangedEvent evt)
    {
        SetZone(evt.AmbientAudioKey);
    }

    /// <summary>
    /// Plays a warning cue when Dread enters a worse band (T6.4). Recovering into a calmer band stays silent, so the
    /// cue only marks the moment the penalties start. The cue is not distance-scaled: the player is the listener.
    /// </summary>
    private void OnDreadThresholdChanged(DreadThresholdChangedEvent evt)
    {
        if (evt.Current <= evt.Previous)
        {
            return;
        }

        string cue = evt.Current == DreadThreshold.Terrified ? DreadTerrifiedCue : DreadRattledCue;
        float volume = Math.Clamp(_sfxVolume * _masterVolume, 0f, 1f);

        if (volume <= 0f)
        {
            return;
        }

        _output.Play(cue, volume, 0f);
    }

    /// <summary>
    /// Plays a high-Dread phantom cue (T7.4). The event comes from <see cref="Systems.DreadHallucinationSystem"/> and
    /// carries the position behind the player and a small pitch offset, so the sound has no visible source.
    /// </summary>
    private void OnPhantomSound(PhantomSoundEvent evt)
    {
        if (evt.CueKey.Length == 0)
        {
            return;
        }

        PlayCue(evt.CueKey, evt.Position, evt.Pitch);
    }

    /// <summary>Plays the lore discovery cue for a corpse clue or lore altar inspection (T8.4).</summary>
    private void OnWorldPropMessage(WorldPropMessageEvent evt)
    {
        if (evt.Kind == WorldPropMessageKind.LoreDiscovered)
        {
            PlayCue(LoreDiscoverCue, evt.Position, 0f);
        }
    }

    /// <summary>
    /// Rests at a campfire clear Dread and cut the pulse at once (T21.2). The pulse stays silent until Dread
    /// falls below the start threshold again.
    /// </summary>
    private void OnCampfireRested(CampfireRestedEvent evt)
    {
        _dreadPulseSuppressed = true;
        CutDreadPulse();
        _musicSilenced = true;
        CutAllMusic();
    }

    /// <summary>Cuts every music layer at once when the player dies (T24.2).</summary>
    private void OnPlayerDied(PlayerDiedEvent evt)
    {
        _musicSilenced = true;
        CutAllMusic();
    }

    /// <summary>Returns to the explore layer at once after the player respawns (T24.2).</summary>
    private void OnPlayerRespawned(PlayerRespawnedEvent evt)
    {
        _musicSilenced = false;
        ResetMusicToExploreImmediate();
    }

    /// <summary>
    /// Scales the high-Dread heartbeat loop each tick (T21.2). The target follows the player Dread curve and the
    /// volume settings; a lit lantern or a campfire rest cuts the loop to zero at once. Reads pools and spans only.
    /// </summary>
    private void UpdateDreadPulse(float dt)
    {
        float dread = 0f;
        bool lit = false;

        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (_stats.TryGet(player, out StatsComponent stats))
            {
                dread = stats.CurrentDread;

                if (_stealths.TryGet(player, out StealthComponent stealth))
                {
                    lit = stealth.IsLanternLit;
                }

                break;
            }
        }

        if (dread < DreadPulseMinDread)
        {
            _dreadPulseSuppressed = false;
        }

        float target = lit || _dreadPulseSuppressed
            ? 0f
            : GetDreadPulseVolume(dread) * _sfxVolume * _masterVolume;

        if (target <= 0f)
        {
            CutDreadPulse();
            return;
        }

        if (!_dreadPulseStarted)
        {
            _dreadPulseStarted = true;
            DreadPulseVolume = 0f;
            _output.StartLoop(DreadPulseCue, 0f);
        }

        float delta = target - DreadPulseVolume;
        float maxStep = DreadPulseFadePerSecond * dt;

        DreadPulseVolume = MathF.Abs(delta) <= maxStep
            ? target
            : DreadPulseVolume + (MathF.Sign(delta) * maxStep);
        DreadPulseVolume = Math.Clamp(DreadPulseVolume, 0f, 1f);
        _output.SetLoopVolume(DreadPulseCue, DreadPulseVolume);
    }

    private void CutDreadPulse()
    {
        DreadPulseVolume = 0f;

        if (!_dreadPulseStarted)
        {
            return;
        }

        _dreadPulseStarted = false;
        _output.StopLoop(DreadPulseCue);
    }

    /// <summary>Plays a positional cue: volume falls off with distance, pitch drops with distance and cue pitch.</summary>
    private void PlayCue(string key, Vector2 position, float pitch)
    {
        float distance = Vector2.Distance(position, _listener);
        float volume = GetDistanceVolume(distance, HearingDistance) * _sfxVolume * _masterVolume;

        if (volume <= 0f)
        {
            return;
        }

        float resolvedPitch = Math.Clamp(pitch + GetDistancePitch(distance, HearingDistance, PitchRange), -1f, 1f);
        _output.Play(key, Math.Clamp(volume, 0f, 1f), resolvedPitch);
    }

    private void UpdateListener()
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            if (_transforms.TryGet(players[i], out TransformComponent transform))
            {
                _listener = transform.Position;
                return;
            }
        }
    }

    private bool TryGetPosition(int entity, out Vector2 position)
    {
        if (_transforms.TryGet(entity, out TransformComponent transform))
        {
            position = transform.Position;
            return true;
        }

        position = _listener;
        return false;
    }

    /// <summary>Sets both loop volumes for crossfade progress <paramref name="progress"/> in the 0..1 range.</summary>
    private void ApplyAmbientVolumes(float progress)
    {
        float clamped = Math.Clamp(progress, 0f, 1f);

        AmbientVolume = EffectiveAmbientVolume(clamped, _ambientKey);
        PreviousAmbientVolume = EffectiveAmbientVolume(1f - clamped, _previousAmbientKey);

        if (_ambientKey.Length > 0)
        {
            _output.SetLoopVolume(_ambientKey, AmbientVolume);
        }

        if (_previousAmbientKey.Length > 0)
        {
            _output.SetLoopVolume(_previousAmbientKey, PreviousAmbientVolume);
        }
    }

    private void CompleteCrossfade()
    {
        _fadeElapsed = _crossfadeSeconds;

        if (_previousAmbientKey.Length > 0)
        {
            _output.StopLoop(_previousAmbientKey);
            _previousAmbientKey = string.Empty;
        }

        PreviousAmbientVolume = 0f;
        AmbientVolume = EffectiveAmbientVolume(1f, _ambientKey);

        if (_ambientKey.Length > 0)
        {
            _output.SetLoopVolume(_ambientKey, AmbientVolume);
        }
    }

    /// <summary>Re-applies the current gain to running loops when a persisted volume changes mid-scene.</summary>
    private void RefreshAmbientVolumes()
    {
        if (_disposed)
        {
            return;
        }

        if (_fadeElapsed >= _crossfadeSeconds)
        {
            PreviousAmbientVolume = 0f;
            AmbientVolume = EffectiveAmbientVolume(1f, _ambientKey);

            if (_ambientKey.Length > 0)
            {
                _output.SetLoopVolume(_ambientKey, AmbientVolume);
            }

            if (_previousAmbientKey.Length > 0)
            {
                _output.SetLoopVolume(_previousAmbientKey, PreviousAmbientVolume);
            }
        }
        else
        {
            ApplyAmbientVolumes(_fadeElapsed / _crossfadeSeconds);
        }

        RefreshMusicVolumes();
    }

    /// <summary>Reads pools and moves the four music layer weights toward the state targets with no allocations (T24.2).</summary>
    private void UpdateMusic(float dt)
    {
        bool bossActive = IsBossEncounterActive();
        bool combatActive = !bossActive && IsCombatActive();
        float dread = ReadPlayerDread();

        ActiveMusicLayer = SelectMusicLayer(bossActive, combatActive, dread);

        if (_musicSilenced && (bossActive || combatActive))
        {
            _musicSilenced = false;
        }

        bool hasPlayer = _players.Entities.Length > 0;
        float exploreTarget = 0f;
        float combatTarget = 0f;
        float dreadTarget = 0f;
        float bossTarget = 0f;

        if (hasPlayer && !_musicSilenced)
        {
            if (bossActive)
            {
                bossTarget = 1f;
            }
            else if (combatActive)
            {
                combatTarget = 1f;
            }
            else
            {
                dreadTarget = GetDreadMusicWeight(dread);
                exploreTarget = 1f - dreadTarget;
            }
        }

        bool snap = _musicSnap || _crossfadeSeconds <= 0f;
        _exploreMusicWeight = snap ? exploreTarget : StepCrossfade(_exploreMusicWeight, exploreTarget, dt, _crossfadeSeconds);
        _combatMusicWeight = snap ? combatTarget : StepCrossfade(_combatMusicWeight, combatTarget, dt, _crossfadeSeconds);
        _dreadMusicWeight = snap ? dreadTarget : StepCrossfade(_dreadMusicWeight, dreadTarget, dt, _crossfadeSeconds);
        _bossMusicWeight = snap ? bossTarget : StepCrossfade(_bossMusicWeight, bossTarget, dt, _crossfadeSeconds);
        _musicSnap = false;

        ApplyMusicLayer(MusicExploreKey, _exploreMusicWeight, ref _exploreMusicStarted);
        ApplyMusicLayer(MusicCombatKey, _combatMusicWeight, ref _combatMusicStarted);
        ApplyMusicLayer(MusicDreadKey, _dreadMusicWeight, ref _dreadMusicStarted);
        ApplyMusicLayer(MusicBossKey, _bossMusicWeight, ref _bossMusicStarted);
    }

    private void ApplyMusicLayer(string key, float weight, ref bool started)
    {
        float volume = Math.Clamp(weight * MusicGain, 0f, 1f);

        if (weight > 0f && MusicGain > 0f)
        {
            if (!started)
            {
                _output.StartLoop(key, volume);
                started = true;
            }
            else
            {
                _output.SetLoopVolume(key, volume);
            }
        }
        else if (started)
        {
            _output.StopLoop(key);
            started = false;
        }
    }

    private void CutAllMusic()
    {
        _exploreMusicWeight = 0f;
        _combatMusicWeight = 0f;
        _dreadMusicWeight = 0f;
        _bossMusicWeight = 0f;
        _musicSnap = false;
        StopMusicLayer(MusicExploreKey, ref _exploreMusicStarted);
        StopMusicLayer(MusicCombatKey, ref _combatMusicStarted);
        StopMusicLayer(MusicDreadKey, ref _dreadMusicStarted);
        StopMusicLayer(MusicBossKey, ref _bossMusicStarted);
    }

    private void ResetMusicToExploreImmediate()
    {
        _exploreMusicWeight = 1f;
        _combatMusicWeight = 0f;
        _dreadMusicWeight = 0f;
        _bossMusicWeight = 0f;
        _musicSnap = true;
        StopMusicLayer(MusicCombatKey, ref _combatMusicStarted);
        StopMusicLayer(MusicDreadKey, ref _dreadMusicStarted);
        StopMusicLayer(MusicBossKey, ref _bossMusicStarted);
    }

    private void StopMusicLayer(string key, ref bool started)
    {
        if (!started)
        {
            return;
        }

        started = false;
        _output.StopLoop(key);
    }

    private void RefreshMusicVolumes()
    {
        if (_exploreMusicStarted)
        {
            _output.SetLoopVolume(MusicExploreKey, ExploreMusicVolume);
        }

        if (_combatMusicStarted)
        {
            _output.SetLoopVolume(MusicCombatKey, CombatMusicVolume);
        }

        if (_dreadMusicStarted)
        {
            _output.SetLoopVolume(MusicDreadKey, DreadMusicVolume);
        }

        if (_bossMusicStarted)
        {
            _output.SetLoopVolume(MusicBossKey, BossMusicVolume);
        }
    }

    private bool IsBossEncounterActive()
    {
        ReadOnlySpan<int> bosses = _bosses.Entities;

        for (int i = 0; i < bosses.Length; i++)
        {
            if (_stats.TryGet(bosses[i], out StatsComponent stats) && stats.CurrentHealth > 0f)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsCombatActive()
    {
        ReadOnlySpan<int> ais = _ais.Entities;
        float proximitySq = CombatProximityDistance * CombatProximityDistance;

        for (int i = 0; i < ais.Length; i++)
        {
            int entity = ais[i];

            if (_factions.TryGet(entity, out FactionComponent faction)
                && (faction.Faction == Faction.Player || faction.Faction == Faction.NeutralNPC))
            {
                continue;
            }

            if (_stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f)
            {
                continue;
            }

            if (_ais.TryGet(entity, out AIComponent ai)
                && ai.State is AIState.Chase or AIState.Attack or AIState.Reposition or AIState.Retreat)
            {
                return true;
            }

            if (_transforms.TryGet(entity, out TransformComponent transform)
                && Vector2.DistanceSquared(transform.Position, _listener) <= proximitySq)
            {
                return true;
            }
        }

        return false;
    }

    private float ReadPlayerDread()
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            if (_stats.TryGet(players[i], out StatsComponent stats))
            {
                return stats.CurrentDread;
            }
        }

        return 0f;
    }

    private float EffectiveAmbientVolume(float fadeFactor, string key)
    {
        if (key.Length == 0)
        {
            return 0f;
        }

        return Math.Clamp(fadeFactor * _masterVolume * _ambientVolumeGain, 0f, 1f);
    }

    private static float ClampVolume(float value)
    {
        return float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
    }
}

/// <summary>
/// MonoGame playback of <see cref="AudioService"/> through <see cref="AssetManager"/>. A missing sound, a broken file or
/// missing audio hardware mutes the output once and never throws (AGENTS.md fallback rule).
/// </summary>
public sealed class SoundEffectOutput : IAudioOutput
{
    private readonly AssetManager _assets;
    private readonly Dictionary<string, SoundEffectInstance> _loops = new(StringComparer.OrdinalIgnoreCase);

    private bool _muted;
    private bool _disposed;

    public SoundEffectOutput(AssetManager assets, Action<string>? warningSink = null)
    {
        ArgumentNullException.ThrowIfNull(assets);

        _assets = assets;
        WarningSink = warningSink ?? DefaultWarningSink;
    }

    /// <summary>True when audio hardware or the audio engine is unavailable; every call is a no-op then.</summary>
    public bool IsMuted => _muted;

    private Action<string> WarningSink { get; }

    public void Play(string key, float volume, float pitch)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_muted)
        {
            return;
        }

        SoundEffect? sound = _assets.GetSoundEffect(key);

        if (sound is null)
        {
            return;
        }

        try
        {
            sound.Play(Math.Clamp(volume, 0f, 1f), Math.Clamp(pitch, -1f, 1f), 0f);
        }
        catch (Exception exception) when (exception is InvalidOperationException or NoAudioHardwareException)
        {
            Mute(exception);
        }
    }

    public void StartLoop(string key, float volume)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_muted || string.IsNullOrWhiteSpace(key) || _loops.ContainsKey(key))
        {
            return;
        }

        SoundEffect? sound = _assets.GetSoundEffect(key);

        if (sound is null)
        {
            return;
        }

        try
        {
            SoundEffectInstance instance = sound.CreateInstance();
            instance.IsLooped = true;
            instance.Volume = Math.Clamp(volume, 0f, 1f);
            instance.Play();
            _loops[key] = instance;
        }
        catch (Exception exception) when (exception is InvalidOperationException or NoAudioHardwareException)
        {
            Mute(exception);
        }
    }

    public void SetLoopVolume(string key, float volume)
    {
        if (_disposed || !_loops.TryGetValue(key, out SoundEffectInstance? instance))
        {
            return;
        }

        instance.Volume = Math.Clamp(volume, 0f, 1f);
    }

    public void StopLoop(string key)
    {
        if (!_loops.Remove(key, out SoundEffectInstance? instance))
        {
            return;
        }

        instance.Stop();
        instance.Dispose();
    }

    public void StopAll()
    {
        foreach (SoundEffectInstance instance in _loops.Values)
        {
            instance.Stop();
            instance.Dispose();
        }

        _loops.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopAll();
    }

    private void Mute(Exception exception)
    {
        if (_muted)
        {
            return;
        }

        _muted = true;
        WarningSink($"Audio output is unavailable ({exception.Message}); continuing without sound.");
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[SoundEffectOutput] " + message);
    }
}
