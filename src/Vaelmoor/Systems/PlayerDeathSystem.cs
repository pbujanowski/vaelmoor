using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Player death and respawn loop (T5.2).
/// <para>
/// Subscribes to <see cref="EntityDiedEvent"/>: when the reported entity carries a <see cref="PlayerTagComponent"/>
/// the system enters the death state, deducts 25% of the unspent <see cref="StatsComponent.CurrentXP"/> (rounded
/// down, never below zero), clears <see cref="StatsComponent.CurrentDread"/> and publishes
/// <see cref="PlayerDiedEvent"/>. The game keeps the player entity alive (death cleanup skips it) and shows the
/// <c>Press R to Respawn at Campfire</c> overlay while <see cref="IsPlayerDead"/> is true.
/// </para>
/// <para>
/// On the respawn key the player is moved to the last campfire it rested at. The system learns that campfire from
/// <see cref="CampfireRestedEvent"/>, so the campfire hub and the death loop stay decoupled (AGENTS.md
/// event-driven rule). Without a rested campfire the fallback spawn point set through
/// <see cref="SetFallbackRespawnPoint"/> is used. Respawn refills health and stamina, clears Dread and publishes
/// <see cref="PlayerRespawnedEvent"/>. One death pays the penalty once, even when several combat systems publish
/// the same event, and the update allocates nothing.
/// </para>
/// </summary>
public sealed class PlayerDeathSystem : ISystem, IDisposable
{
    /// <summary>Fraction of the unspent experience that a death deducts.</summary>
    public const float XpLossFraction = 0.25f;

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly InputService _input;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<PlayerTagComponent> _players;

    private Vector2 _fallbackRespawnPoint;
    private bool _hasRestedCampfire;
    private bool _xpPenaltySuppressed;

    public PlayerDeathSystem(EntityManager entities, EventBus events, InputService input)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(input);

        _entities = entities;
        _events = events;
        _input = input;

        _stats = entities.GetPool<StatsComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _players = entities.GetPool<PlayerTagComponent>();

        _events.Subscribe<EntityDiedEvent>(OnEntityDied);
        _events.Subscribe<CampfireRestedEvent>(OnCampfireRested);
        _events.Subscribe<XpPenaltySuppressionEvent>(OnXpPenaltySuppression);
    }

    /// <summary>True while a practice run (Trial of Ash) suppresses the death XP penalty (T21.3).</summary>
    public bool IsXpPenaltySuppressed => _xpPenaltySuppressed;

    /// <summary>Player entity that died last; <see cref="EntityManager.InvalidEntity"/> when nobody died yet.</summary>
    public int PlayerId { get; private set; } = EntityManager.InvalidEntity;

    /// <summary>True from the death until the respawn key is pressed.</summary>
    public bool IsPlayerDead { get; private set; }

    /// <summary>Unspent experience deducted by the last death.</summary>
    public int LastLostXp { get; private set; }

    /// <summary>Campfire the player respawns at; <see cref="EntityManager.InvalidEntity"/> until a campfire is rested.</summary>
    public int RespawnCampfire { get; private set; } = EntityManager.InvalidEntity;

    /// <summary>World position the next respawn moves the player to.</summary>
    public Vector2 RespawnPoint { get; private set; }

    /// <summary>Number of deaths handled since the system was created.</summary>
    public int DeathCount { get; private set; }

    /// <summary>
    /// Experience removed by a death: 25% of the unspent total, rounded down. Zero and negative totals lose nothing.
    /// </summary>
    public static int CalculateXpLoss(int unspentXp)
    {
        if (unspentXp <= 0)
        {
            return 0;
        }

        int loss = (int)MathF.Floor(unspentXp * XpLossFraction);
        return Math.Clamp(loss, 0, unspentXp);
    }

    /// <summary>Position used until the player rests at a campfire, normally the starting point of the run.</summary>
    public void SetFallbackRespawnPoint(Vector2 position)
    {
        _fallbackRespawnPoint = position;

        if (!_hasRestedCampfire)
        {
            RespawnPoint = position;
        }
    }

    /// <summary>Waits for the respawn key while the player is dead.</summary>
    public void Update(float dt)
    {
        if (!IsPlayerDead || !_input.IsRespawnPressed)
        {
            return;
        }

        Respawn();
    }

    /// <summary>
    /// Moves the player to the respawn point, refills health and stamina, clears Dread and announces the respawn.
    /// Returns <see langword="false"/> when the player is not dead.
    /// </summary>
    public bool Respawn()
    {
        if (!IsPlayerDead)
        {
            return false;
        }

        int player = PlayerId;

        if (_entities.IsAlive(player))
        {
            if (_transforms.Contains(player))
            {
                _transforms.Get(player).Position = RespawnPoint;
            }

            if (_stats.Contains(player))
            {
                ref StatsComponent stats = ref _stats.Get(player);
                stats.CurrentHealth = MathF.Max(stats.MaxHealth, 0f);
                stats.CurrentStamina = MathF.Max(stats.MaxStamina, 0f);
                stats.CurrentDread = 0f;
            }
        }

        IsPlayerDead = false;
        _events.Publish(new PlayerRespawnedEvent(player, RespawnCampfire, RespawnPoint));
        return true;
    }

    /// <summary>Removes the death and campfire subscriptions.</summary>
    public void Dispose()
    {
        _events.Unsubscribe<EntityDiedEvent>(OnEntityDied);
        _events.Unsubscribe<CampfireRestedEvent>(OnCampfireRested);
        _events.Unsubscribe<XpPenaltySuppressionEvent>(OnXpPenaltySuppression);
    }

    private void OnEntityDied(EntityDiedEvent evt)
    {
        int player = evt.EntityId;

        // A death can be published by several systems; the penalty applies once per life.
        if (IsPlayerDead
            || !_entities.IsAlive(player)
            || !_players.Contains(player))
        {
            return;
        }

        PlayerId = player;
        IsPlayerDead = true;
        DeathCount++;

        Vector2 deathPosition = _transforms.Contains(player) ? _transforms.Get(player).Position : Vector2.Zero;
        int lostXp = 0;
        int remainingXp = 0;

        if (_stats.Contains(player))
        {
            ref StatsComponent stats = ref _stats.Get(player);
            lostXp = _xpPenaltySuppressed ? 0 : CalculateXpLoss(stats.CurrentXP);
            stats.CurrentXP -= lostXp;
            stats.CurrentDread = 0f;
            remainingXp = stats.CurrentXP;
        }

        LastLostXp = lostXp;
        _events.Publish(new PlayerDiedEvent(player, lostXp, remainingXp, deathPosition));
    }

    private void OnCampfireRested(CampfireRestedEvent evt)
    {
        RespawnCampfire = evt.CampfireEntity;
        RespawnPoint = evt.RestPosition;
        _hasRestedCampfire = true;
    }

    private void OnXpPenaltySuppression(XpPenaltySuppressionEvent evt)
    {
        _xpPenaltySuppressed = evt.Suppressed;
    }
}
