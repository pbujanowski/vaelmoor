using System.Diagnostics;

using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Systems;

namespace Vaelmoor.Services;

/// <summary>
/// Camp Trial of Ash boss rush (T21.3).
/// <para>
/// The Ashen Brazier in <c>VaelmoorCamp</c> sends the player into the dedicated <c>TrialArena</c> zone and spawns
/// the defeated campaign bosses back-to-back in a fixed authored order with escalating intent (Crypt Warden ->
/// Ashen Inquisitor -> The Mire Sovereign -> Void Shepherd). Waves only include bosses already marked as defeated
/// in the current save through the <c>boss_defeated.&lt;EnemyId&gt;</c> world flags, so the brazier never spoils
/// an unbroken encounter. Bosses spawned here give no experience and no extra gold, so the trial is practice, not
/// a farm.
/// </para>
/// <para>
/// The player always returns to camp: victory reloads <c>VaelmoorCamp</c> at the <c>from_trial</c> entry, death
/// reloads camp in the same way while <see cref="XpPenaltySuppressionEvent"/> keeps the death penalty at zero until
/// the player respawns. The service is event-driven (no per-frame allocations) and holds no persistent state, so
/// save and load stay safe.
/// </para>
/// </summary>
public sealed class TrialOfAshService : IDisposable
{
    /// <summary>Zone id of the dedicated arena.</summary>
    public const string ArenaZoneId = "TrialArena";

    /// <summary>Zone id the player returns to after the trial.</summary>
    public const string CampZoneId = "VaelmoorCamp";

    /// <summary>Entry tag used when the player returns to camp, next to the Ashen Brazier.</summary>
    public const string CampEntryTag = "from_trial";

    /// <summary>Entry tag used when the player arrives in the arena.</summary>
    public const string ArenaEntryTag = "default";

    /// <summary>Stable prop id of the Ashen Brazier dialogue.</summary>
    public const string BrazierId = "TrialOfAsh";

    /// <summary>Localization key of the brazier title (dialogue name line).</summary>
    public const string BrazierNameKey = "trial.ash.title";

    /// <summary>Localization key of the flavor line shown when the trial is available.</summary>
    public const string BrazierFlavourKey = "trial.ash.flavour";

    /// <summary>Localization key shown when no boss was defeated yet in this save.</summary>
    public const string BrazierLockedKey = "trial.ash.locked";

    /// <summary>Option id of the "begin the trial" dialogue choice.</summary>
    public const string BeginOptionId = "trial.begin";

    /// <summary>Localization key of the "begin the trial" choice label.</summary>
    public const string BeginLabelKey = "dialogue.choice.trial";

    /// <summary>Portrait key of the brazier dialogue; reuses the campfire sprite, with a greybox fallback.</summary>
    public const string BrazierPortraitKey = "world_campfire";

    /// <summary>Prefix of the persisted world flag that records a defeated boss (T21.3).</summary>
    public const string BossDefeatedFlagPrefix = "boss_defeated.";

    /// <summary>Fixed authored boss order of the trial, from the first guard to the final shepherd.</summary>
    public static readonly string[] AuthoredBossOrder =
    {
        "CryptWarden",
        "AshenInquisitor",
        "TheMireSovereign",
        "VoidShepherd",
    };

    /// <summary>Offset from the player spawn where the next boss rises in the arena, in world pixels.</summary>
    public static readonly Vector2 BossSpawnOffset = new(0f, -240f);

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;
    private readonly ZoneTransitionService _zoneTransitions;
    private readonly QuestService _quests;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly string[] _waves = new string[AuthoredBossOrder.Length];

    private int _waveCount;
    private int _waveIndex;
    private int _bossEntity = EntityManager.InvalidEntity;
    private int _playerId = EntityManager.InvalidEntity;
    private bool _pendingPenaltyReset;

    public TrialOfAshService(
        EntityManager entities,
        EventBus events,
        IReadOnlyDictionary<string, EnemyDefinition> enemies,
        ZoneTransitionService zoneTransitions,
        QuestService quests)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(enemies);
        ArgumentNullException.ThrowIfNull(zoneTransitions);
        ArgumentNullException.ThrowIfNull(quests);

        _entities = entities;
        _events = events;
        _enemies = enemies;
        _zoneTransitions = zoneTransitions;
        _quests = quests;
        _players = entities.GetPool<PlayerTagComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _stats = entities.GetPool<StatsComponent>();

        _events.Subscribe<EntityDiedEvent>(OnEntityDied);
        _events.Subscribe<PlayerRespawnedEvent>(OnPlayerRespawned);
        _events.Subscribe<ZoneChangedEvent>(OnZoneChanged);
    }

    /// <summary>True while a trial run is in progress.</summary>
    public bool IsActive { get; private set; }

    /// <summary>Number of waves of the current run.</summary>
    public int WaveCount => _waveCount;

    /// <summary>Zero-based index of the boss that is alive right now.</summary>
    public int WaveIndex => _waveIndex;

    /// <summary>Enemy id of the current wave, or an empty string when no trial is active.</summary>
    public string CurrentBossId => IsActive && _waveIndex >= 0 && _waveIndex < _waveCount ? _waves[_waveIndex] : string.Empty;

    /// <summary>Entity id of the boss of the current wave, or <see cref="EntityManager.InvalidEntity"/>.</summary>
    public int ActiveBossEntity => _bossEntity;

    /// <summary>Player entity that runs the trial, or <see cref="EntityManager.InvalidEntity"/>.</summary>
    public int PlayerId => _playerId;

    /// <summary>Born world flag that records <paramref name="bossId"/> as defeated.</summary>
    public static string BossDefeatedFlag(string bossId)
    {
        return BossDefeatedFlagPrefix + (bossId ?? string.Empty);
    }

    /// <summary>Number of authored bosses already defeated in this save.</summary>
    public int CountAvailableBosses()
    {
        int count = 0;

        for (int i = 0; i < AuthoredBossOrder.Length; i++)
        {
            if (_quests.HasWorldFlag(BossDefeatedFlag(AuthoredBossOrder[i])) && _enemies.ContainsKey(AuthoredBossOrder[i]))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>True when at least one authored boss can be replayed.</summary>
    public bool HasAvailableBosses => CountAvailableBosses() > 0;

    /// <summary>
    /// Starts the trial for <paramref name="playerEntityId"/>: loads the arena and spawns the first authored wave.
    /// Returns false when a run is already active or no boss was defeated yet in this save.
    /// </summary>
    public bool TryStart(int playerEntityId)
    {
        if (IsActive || !_entities.IsAlive(playerEntityId))
        {
            return false;
        }

        BuildWaveList();

        if (_waveCount == 0)
        {
            return false;
        }

        if (!_zoneTransitions.LoadZone(ArenaZoneId, ArenaEntryTag, playerEntityId))
        {
            _waveCount = 0;
            return false;
        }

        _playerId = playerEntityId;
        _waveIndex = 0;
        _bossEntity = EntityManager.InvalidEntity;
        _pendingPenaltyReset = false;
        IsActive = true;
        _events.Publish(new XpPenaltySuppressionEvent(true));
        SpawnCurrentWave();
        return true;
    }

    /// <summary>
    /// Ends an active run without a wave result, for example when the player leaves the arena through another
    /// transition. Restores the XP penalty and clears the wave state.
    /// </summary>
    public void Abort()
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        _bossEntity = EntityManager.InvalidEntity;
        _waveIndex = 0;
        _waveCount = 0;
        _pendingPenaltyReset = false;
        _events.Publish(new XpPenaltySuppressionEvent(false));
    }

    /// <summary>Clears the active run state when a new campaign or save is loaded.</summary>
    public void Reset()
    {
        Abort();
    }

    /// <summary>Drops all event subscriptions.</summary>
    public void Dispose()
    {
        _events.Unsubscribe<EntityDiedEvent>(OnEntityDied);
        _events.Unsubscribe<PlayerRespawnedEvent>(OnPlayerRespawned);
        _events.Unsubscribe<ZoneChangedEvent>(OnZoneChanged);
    }

    private void BuildWaveList()
    {
        _waveCount = 0;

        for (int i = 0; i < AuthoredBossOrder.Length; i++)
        {
            string bossId = AuthoredBossOrder[i];

            if (_quests.HasWorldFlag(BossDefeatedFlag(bossId)) && _enemies.ContainsKey(bossId))
            {
                _waves[_waveCount] = bossId;
                _waveCount++;
            }
        }
    }

    private void SpawnCurrentWave()
    {
        string bossId = _waves[_waveIndex];

        if (!_enemies.TryGetValue(bossId, out EnemyDefinition? definition))
        {
            _bossEntity = EntityManager.InvalidEntity;
            return;
        }

        Vector2 origin = _transforms.Contains(_playerId)
            ? _transforms.Get(_playerId).Position
            : _zoneTransitions.SpawnPoint;
        int boss = DataLoader.SpawnEnemy(_entities, definition, origin + BossSpawnOffset, _zoneTransitions.NewGamePlusCycle, vowEffects: _zoneTransitions.VowEffects);

        // Practice only: a trial boss pays no experience and no extra gold (T21.3).
        if (_stats.TryGet(boss, out StatsComponent _))
        {
            ref StatsComponent stats = ref _stats.Get(boss);
            stats.XPReward = 0;
            stats.GoldDropMultiplier = 0f;
        }

        _bossEntity = boss;
    }

    private void OnEntityDied(EntityDiedEvent evt)
    {
        if (!IsActive)
        {
            return;
        }

        int dead = evt.EntityId;

        if (dead == _bossEntity)
        {
            _bossEntity = EntityManager.InvalidEntity;
            _waveIndex++;

            if (_waveIndex >= _waveCount)
            {
                Finish(victory: true);
            }
            else
            {
                SpawnCurrentWave();
            }

            return;
        }

        if (dead == _playerId)
        {
            Finish(victory: false);
        }
    }

    private void Finish(bool victory)
    {
        int player = _playerId;
        int cleared = victory ? _waveCount : _waveIndex;
        int total = _waveCount;
        IsActive = false;
        _bossEntity = EntityManager.InvalidEntity;
        _waveIndex = 0;
        _waveCount = 0;

        // On defeat the suppression stays on until the respawn event, so the death handler never sees it flip
        // before applying its penalty.
        _pendingPenaltyReset = !victory;
        _zoneTransitions.LoadZone(CampZoneId, CampEntryTag, player);
        _events.Publish(new TrialOfAshFinishedEvent(player, victory, cleared, total));

        if (victory)
        {
            _events.Publish(new XpPenaltySuppressionEvent(false));
        }
    }

    private void OnPlayerRespawned(PlayerRespawnedEvent evt)
    {
        if (!_pendingPenaltyReset)
        {
            return;
        }

        _pendingPenaltyReset = false;
        _events.Publish(new XpPenaltySuppressionEvent(false));
    }

    private void OnZoneChanged(ZoneChangedEvent evt)
    {
        // A transition outside the trial's own arena reload aborts the run.
        if (IsActive && !string.Equals(evt.ZoneId, ArenaZoneId, StringComparison.OrdinalIgnoreCase))
        {
            Abort();
        }
    }
}
