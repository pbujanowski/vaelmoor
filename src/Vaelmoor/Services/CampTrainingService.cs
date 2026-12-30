using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Systems;

namespace Vaelmoor.Services;

/// <summary>One authored camp training wave (T26.6): prompt option, localized label and existing enemy ids.</summary>
public sealed class TrainingWaveDefinition
{
    /// <summary>Dialogue option id that starts this wave.</summary>
    public string OptionId { get; init; } = string.Empty;

    /// <summary>Localization key of the choice label.</summary>
    public string LabelKey { get; init; } = string.Empty;

    /// <summary>Existing enemy ids spawned together, in spawn-offset order.</summary>
    public string[] EnemyIds { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Camp training ground (T26.6).
/// <para>
/// The Sparring Post in <c>VaelmoorCamp</c> offers two curated practice waves built from existing enemies: a
/// guard-heavy duel drill and a dire-wolf swarm drill. Every spawned enemy carries a
/// <see cref="TrainingEnemyComponent"/>, so experience, loot, quest credit, bestiary credit and ecology credit are
/// suppressed while the training day lasts. A player death during training returns to camp with no experience
/// loss through <see cref="XpPenaltySuppressionEvent"/>, matching the Trial of Ash safe-return rule.
/// </para>
/// <para>
/// The service is purely event-driven: it holds no per-frame state and allocates nothing in steady state.
/// Finishing both waves, resting at the campfire, dying or leaving camp destroys every live training enemy.
/// Nothing is persisted.
/// </para>
/// </summary>
public sealed class CampTrainingService : IDisposable
{
    /// <summary>Zone id of the camp where the training occurs.</summary>
    public const string CampZoneId = "VaelmoorCamp";

    /// <summary>Stable prop id of the Sparring Post dialogue.</summary>
    public const string PropId = "CampTrainingPost";

    /// <summary>Localization key of the Sparring Post title.</summary>
    public const string TitleKey = "training.title";

    /// <summary>Localization key of the authored flavor line.</summary>
    public const string FlavourKey = "training.flavour";

    /// <summary>Option id of the duel drill wave.</summary>
    public const string DuelOptionId = "training.duel";

    /// <summary>Option id of the swarm drill wave.</summary>
    public const string SwarmOptionId = "training.swarm";

    /// <summary>Localization key of the duel drill choice label.</summary>
    public const string DuelLabelKey = "dialogue.choice.training.duel";

    /// <summary>Localization key of the swarm drill choice label.</summary>
    public const string SwarmLabelKey = "dialogue.choice.training.swarm";

    /// <summary>Portrait key of the Sparring Post dialogue; reuses the gnarled-tree prop sprite.</summary>
    public const string PortraitKey = "prop_gnarled_tree";

    /// <summary>Two curated waves built only from existing enemy ids.</summary>
    public static readonly TrainingWaveDefinition[] Waves =
    {
        new()
        {
            OptionId = DuelOptionId,
            LabelKey = DuelLabelKey,
            EnemyIds = new[] { "DeserterBandit" },
        },
        new()
        {
            OptionId = SwarmOptionId,
            LabelKey = SwarmLabelKey,
            EnemyIds = new[] { "DireWolf", "DireWolf", "DireWolf" },
        },
    };

    /// <summary>Offsets from the player spawn where each wave enemy rises, in world pixels.</summary>
    private static readonly Vector2[] _spawnOffsets =
    {
        new(140f, 0f),
        new(-110f, -70f),
        new(110f, -70f),
        new(0f, 110f),
        new(-140f, 40f),
        new(140f, 40f),
    };

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;
    private readonly ZoneTransitionService _zoneTransitions;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly List<int> _allEnemies = new(4);
    private readonly List<int> _waveEnemies = new(4);

    private int _playerId = EntityManager.InvalidEntity;
    private int _waveIndex;
    private int _remainingEnemies;
    private bool _pendingPenaltyReset;

    public CampTrainingService(
        EntityManager entities,
        EventBus events,
        IReadOnlyDictionary<string, EnemyDefinition> enemies,
        ZoneTransitionService zoneTransitions)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(enemies);
        ArgumentNullException.ThrowIfNull(zoneTransitions);

        _entities = entities;
        _events = events;
        _enemies = enemies;
        _zoneTransitions = zoneTransitions;
        _transforms = entities.GetPool<TransformComponent>();
        _stats = entities.GetPool<StatsComponent>();
        WaveCount = Waves.Length;

        _events.Subscribe<EntityDiedEvent>(OnEntityDied);
        _events.Subscribe<PlayerRespawnedEvent>(OnPlayerRespawned);
        _events.Subscribe<ZoneChangedEvent>(OnZoneChanged);
        _events.Subscribe<CampfireRestedEvent>(OnCampfireRested);
    }

    /// <summary>True while a training wave is in progress.</summary>
    public bool IsActive { get; private set; }

    /// <summary>Number of authored waves.</summary>
    public int WaveCount { get; }

    /// <summary>Zero-based index of the wave alive right now.</summary>
    public int WaveIndex => _waveIndex;

    /// <summary>Enemy ids of the current wave, or an empty array when no training is active.</summary>
    public IReadOnlyList<int> ActiveEnemyIds => _waveEnemies;

    /// <summary>Player entity that runs the training, or <see cref="EntityManager.InvalidEntity"/>.</summary>
    public int PlayerId => _playerId;

    /// <summary>
    /// Starts the wave that matches <paramref name="optionId"/> for <paramref name="playerEntityId"/>.
    /// Returns false when a run is already active, the option does not match a wave or no enemy could spawn.
    /// </summary>
    public bool TryStart(int playerEntityId, string optionId)
    {
        if (IsActive || !_entities.IsAlive(playerEntityId))
        {
            return false;
        }

        int waveIndex = -1;

        for (int i = 0; i < Waves.Length; i++)
        {
            if (string.Equals(Waves[i].OptionId, optionId, StringComparison.OrdinalIgnoreCase))
            {
                waveIndex = i;
                break;
            }
        }

        if (waveIndex < 0)
        {
            return false;
        }

        _playerId = playerEntityId;
        _waveIndex = waveIndex;
        _pendingPenaltyReset = false;
        IsActive = true;
        _events.Publish(new XpPenaltySuppressionEvent(true));

        if (!SpawnWave(waveIndex))
        {
            Abort();
            return false;
        }

        return true;
    }

    /// <summary>Ends an active training without a result, despawns its enemies and restores the death penalty.</summary>
    public void Abort()
    {
        if (!IsActive)
        {
            return;
        }

        DespawnActiveEnemies();
        IsActive = false;
        _playerId = EntityManager.InvalidEntity;
        _waveIndex = 0;
        _pendingPenaltyReset = false;
        _events.Publish(new XpPenaltySuppressionEvent(false));
    }

    /// <summary>Clears the active run state when a new campaign or save is loaded.</summary>
    public void Reset()
    {
        Abort();
    }

    /// <summary>Drops all event subscriptions and despawns any live training enemy.</summary>
    public void Dispose()
    {
        DespawnActiveEnemies();
        _events.Unsubscribe<EntityDiedEvent>(OnEntityDied);
        _events.Unsubscribe<PlayerRespawnedEvent>(OnPlayerRespawned);
        _events.Unsubscribe<ZoneChangedEvent>(OnZoneChanged);
        _events.Unsubscribe<CampfireRestedEvent>(OnCampfireRested);
    }

    private bool SpawnWave(int waveIndex)
    {
        _waveEnemies.Clear();
        TrainingWaveDefinition wave = Waves[waveIndex];
        Vector2 origin = _transforms.Contains(_playerId)
            ? _transforms.Get(_playerId).Position
            : _zoneTransitions.SpawnPoint;

        for (int i = 0; i < wave.EnemyIds.Length; i++)
        {
            if (!_enemies.TryGetValue(wave.EnemyIds[i], out EnemyDefinition? definition))
            {
                continue;
            }

            Vector2 offset = _spawnOffsets[i % _spawnOffsets.Length];
            int enemy = DataLoader.SpawnEnemy(
                _entities,
                definition,
                origin + offset,
                _zoneTransitions.NewGamePlusCycle,
                vowEffects: _zoneTransitions.VowEffects);
            _entities.AddComponent(enemy, new TrainingEnemyComponent());

            if (_stats.TryGet(enemy, out StatsComponent _))
            {
                ref StatsComponent stats = ref _stats.Get(enemy);
                stats.XPReward = 0;
                stats.GoldDropMultiplier = 0f;
            }

            _waveEnemies.Add(enemy);
            _allEnemies.Add(enemy);
        }

        _remainingEnemies = _waveEnemies.Count;
        return _waveEnemies.Count > 0;
    }

    private void OnEntityDied(EntityDiedEvent evt)
    {
        if (!IsActive)
        {
            return;
        }

        int dead = evt.EntityId;

        if (dead == _playerId)
        {
            Finish(victory: false);
            return;
        }

        if (!ContainsEnemy(_waveEnemies, dead))
        {
            return;
        }

        _remainingEnemies--;

        if (_remainingEnemies > 0)
        {
            return;
        }

        _waveIndex++;

        if (_waveIndex >= Waves.Length)
        {
            Finish(victory: true);
            return;
        }

        if (!SpawnWave(_waveIndex))
        {
            Finish(victory: true);
        }
    }

    private static bool ContainsEnemy(List<int> enemies, int entity)
    {
        for (int i = 0; i < enemies.Count; i++)
        {
            if (enemies[i] == entity)
            {
                return true;
            }
        }

        return false;
    }

    private void Finish(bool victory)
    {
        if (!IsActive)
        {
            return;
        }

        DespawnActiveEnemies();
        IsActive = false;
        _playerId = EntityManager.InvalidEntity;
        _waveIndex = 0;

        // On defeat the suppression stays on until the respawn event, so the death handler never sees it flip
        // before applying its penalty.
        _pendingPenaltyReset = !victory;

        if (victory)
        {
            _events.Publish(new XpPenaltySuppressionEvent(false));
        }
    }

    private void DespawnActiveEnemies()
    {
        for (int i = 0; i < _allEnemies.Count; i++)
        {
            int enemy = _allEnemies[i];

            if (_entities.IsAlive(enemy))
            {
                _entities.DestroyEntity(enemy);
            }
        }

        _allEnemies.Clear();
        _waveEnemies.Clear();
        _remainingEnemies = 0;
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
        if (IsActive)
        {
            Abort();
        }
    }

    private void OnCampfireRested(CampfireRestedEvent evt)
    {
        if (IsActive)
        {
            Abort();
        }
    }
}
