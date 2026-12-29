using Microsoft.Xna.Framework;

namespace Vaelmoor;

/// <summary>
/// Published by <see cref="Systems.StealthSystem"/> when the Dread meter of the player reaches its maximum (T5.4).
/// Floating combat text subscribes to it, so the stealth system never calls the UI directly.
/// </summary>
public readonly struct DreadMaxReachedEvent
{
    public DreadMaxReachedEvent(int playerId, Vector2 position)
    {
        PlayerId = playerId;
        Position = position;
    }

    /// <summary>Player entity whose Dread reached the maximum.</summary>
    public int PlayerId { get; }

    /// <summary>World position of the player when the meter filled.</summary>
    public Vector2 Position { get; }
}

/// <summary>
/// Published by <see cref="Systems.StealthSystem"/> when the Dread of the player crosses a threshold (T6.4):
/// <see cref="Components.DreadThreshold.Rattled"/> at 50 or <see cref="Components.DreadThreshold.Terrified"/> at 80.
/// Audio and floating text subscribe to it, so the stealth system never calls the UI directly (AGENTS.md rule).
/// </summary>
public readonly struct DreadThresholdChangedEvent
{
    public DreadThresholdChangedEvent(int playerId, Vector2 position, Components.DreadThreshold previous, Components.DreadThreshold current)
    {
        PlayerId = playerId;
        Position = position;
        Previous = previous;
        Current = current;
    }

    /// <summary>Player entity whose Dread band changed.</summary>
    public int PlayerId { get; }

    /// <summary>World position of the player when the band changed.</summary>
    public Vector2 Position { get; }

    /// <summary>Threshold before the change.</summary>
    public Components.DreadThreshold Previous { get; }

    /// <summary>Threshold after the change.</summary>
    public Components.DreadThreshold Current { get; }
}

/// <summary>
/// Published by <see cref="Systems.DreadHallucinationSystem"/> when a high-Dread episode produces a phantom sound
/// (T7.4). <see cref="Services.AudioService"/> subscribes to it, so the hallucination system never calls audio
/// directly (AGENTS.md event-driven rule). The cue is real audio at a real position — the horror is that no
/// entity is there.
/// </summary>
public readonly struct PhantomSoundEvent
{
    public PhantomSoundEvent(int playerId, Vector2 position, string cueKey, float pitch)
    {
        PlayerId = playerId;
        Position = position;
        CueKey = cueKey ?? string.Empty;
        Pitch = pitch;
    }

    /// <summary>Player entity that is hallucinating; the listener.</summary>
    public int PlayerId { get; }

    /// <summary>World position the cue appears to come from; a point behind the player.</summary>
    public Vector2 Position { get; }

    /// <summary>Audio key of the phantom cue, for example <c>sfx_phantom_whisper</c>.</summary>
    public string CueKey { get; }

    /// <summary>Cue pitch offset in the <c>-1..1</c> MonoGame range, so repeated whispers never sound identical.</summary>
    public float Pitch { get; }
}

/// <summary>Reason why the lantern cannot be lit or went out.</summary>
public enum LanternUnavailableReason
{
    /// <summary>No lantern sits in the off-hand slot.</summary>
    NotEquipped,

    /// <summary>The lantern is equipped, but the oil flask is empty.</summary>
    NoOil,
}

/// <summary>
/// Published by <see cref="Systems.StealthSystem"/> when the player presses the lantern key and the lantern
/// cannot be lit (not equipped or no oil), or when a lit lantern burns out of oil. The floating text system
/// subscribes to it, so the stealth system never calls the UI directly (AGENTS.md rule).
/// </summary>
public readonly struct LanternUnavailableEvent
{
    public LanternUnavailableEvent(int playerId, Vector2 position, LanternUnavailableReason reason)
    {
        PlayerId = playerId;
        Position = position;
        Reason = reason;
    }

    /// <summary>Player entity that tried to use the lantern or lost its light.</summary>
    public int PlayerId { get; }

    /// <summary>World position of the player.</summary>
    public Vector2 Position { get; }

    /// <summary>Why the lantern is unavailable.</summary>
    public LanternUnavailableReason Reason { get; }
}

/// <summary>
/// Published by <see cref="Systems.PlayerDeathSystem"/> when the player entity dies (T5.2). The HUD, audio and
/// the later save system (T5.3) subscribe to it instead of being called by the death system directly
/// (AGENTS.md event-driven rule).
/// </summary>
public readonly struct PlayerDiedEvent
{
    public PlayerDiedEvent(int playerId, int lostXp, int remainingXp, Vector2 deathPosition)
    {
        PlayerId = playerId;
        LostXp = lostXp;
        RemainingXp = remainingXp;
        DeathPosition = deathPosition;
    }

    /// <summary>Player entity whose health reached zero.</summary>
    public int PlayerId { get; }

    /// <summary>Unspent experience deducted by the death penalty.</summary>
    public int LostXp { get; }

    /// <summary>Unspent experience left after the penalty.</summary>
    public int RemainingXp { get; }

    /// <summary>World position where the player died, for the death overlay and later effects.</summary>
    public Vector2 DeathPosition { get; }
}

/// <summary>
/// Published by <see cref="Systems.PlayerDeathSystem"/> after the player respawned at the last rested campfire.
/// </summary>
public readonly struct PlayerRespawnedEvent
{
    public PlayerRespawnedEvent(int playerId, int campfireEntity, Vector2 respawnPosition)
    {
        PlayerId = playerId;
        CampfireEntity = campfireEntity;
        RespawnPosition = respawnPosition;
    }

    /// <summary>Player entity that came back.</summary>
    public int PlayerId { get; }

    /// <summary>Campfire the player woke up at; <see cref="EntityManager.InvalidEntity"/> when no campfire was rested yet.</summary>
    public int CampfireEntity { get; }

    /// <summary>World position the player was moved to.</summary>
    public Vector2 RespawnPosition { get; }
}

/// <summary>
/// Published by <see cref="Services.TrialOfAshService"/> while the Trial of Ash suppresses the death XP penalty
/// (T21.3). <see cref="Systems.PlayerDeathSystem"/> subscribes to it, so practice deaths cost nothing
/// (AGENTS.md event-driven rule).
/// </summary>
public readonly struct XpPenaltySuppressionEvent
{
    public XpPenaltySuppressionEvent(bool suppressed)
    {
        Suppressed = suppressed;
    }

    /// <summary>True while a death must not deduct unspent experience.</summary>
    public bool Suppressed { get; }
}

/// <summary>
/// Published by <see cref="Services.TrialOfAshService"/> when a Trial of Ash run ends, by victory or by death.
/// The player is already back in camp when the event fires.
/// </summary>
public readonly struct TrialOfAshFinishedEvent
{
    public TrialOfAshFinishedEvent(int playerId, bool victory, int wavesCleared, int waveCount)
    {
        PlayerId = playerId;
        Victory = victory;
        WavesCleared = wavesCleared;
        WaveCount = waveCount;
    }

    /// <summary>Player entity that ran the trial.</summary>
    public int PlayerId { get; }

    /// <summary>True when every authored wave was defeated.</summary>
    public bool Victory { get; }

    /// <summary>Number of waves the player defeated before the run ended.</summary>
    public int WavesCleared { get; }

    /// <summary>Number of waves the trial offered.</summary>
    public int WaveCount { get; }
}

/// <summary>
/// Published by <see cref="Systems.CampfireSystem"/> after the player rested at a campfire: vitals are restored,
/// Dread is cleared and the zone may respawn its enemies (T5.2).
/// </summary>
public readonly struct CampfireRestedEvent
{
    public CampfireRestedEvent(int campfireEntity, int playerId, Vector2 restPosition, bool respawnsZoneEnemies)
    {
        CampfireEntity = campfireEntity;
        PlayerId = playerId;
        RestPosition = restPosition;
        RespawnsZoneEnemies = respawnsZoneEnemies;
    }

    /// <summary>Campfire entity the player used.</summary>
    public int CampfireEntity { get; }

    /// <summary>Player entity that rested.</summary>
    public int PlayerId { get; }

    /// <summary>Campfire center, which becomes the next respawn point.</summary>
    public Vector2 RestPosition { get; }

    /// <summary>True when the campfire also respawns the enemies of the zone.</summary>
    public bool RespawnsZoneEnemies { get; }
}

/// <summary>
/// Published by <see cref="Services.RunTelemetry"/> once when the boss of a zone dies (T11.6). It does not end
/// the campaign; subscribers such as <see cref="Services.QuestService"/> record the defeat as a world flag.
/// </summary>
public readonly struct BossDefeatedEvent
{
    public BossDefeatedEvent(int bossEntityId, int killerId)
    {
        BossEntityId = bossEntityId;
        KillerId = killerId;
    }

    /// <summary>Entity id of the defeated boss.</summary>
    public int BossEntityId { get; }

    /// <summary>Entity id of the killer; <see cref="EntityManager.InvalidEntity"/> when unknown.</summary>
    public int KillerId { get; }
}

/// <summary>
/// Published once per run when the campaign is completed (T8.5, T11.6): the quest flagged
/// <c>completesCampaign</c> is handed in with a confirmed branch. Boss death alone never publishes it. The HUD, the
/// save service and the game state manager subscribe to it instead of being called by the telemetry tracker
/// directly (AGENTS.md event-driven rule).
/// </summary>
public readonly struct CampaignVictoryEvent
{
    public CampaignVictoryEvent(
        int newGamePlusCycle,
        int enemiesSlain,
        int parriesLanded,
        float playTimeSeconds,
        int deaths = 0,
        float damageTaken = 0f,
        int questBranches = 0,
        string zoneTimeSummary = "")
    {
        NewGamePlusCycle = newGamePlusCycle;
        EnemiesSlain = enemiesSlain;
        ParriesLanded = parriesLanded;
        PlayTimeSeconds = playTimeSeconds;
        Deaths = deaths;
        DamageTaken = damageTaken;
        QuestBranches = questBranches;
        ZoneTimeSummary = zoneTimeSummary ?? string.Empty;
    }

    /// <summary>Ashen Pilgrimage cycle the completed run belonged to; zero for the first run.</summary>
    public int NewGamePlusCycle { get; }

    /// <summary>Enemies slain during the run.</summary>
    public int EnemiesSlain { get; }

    /// <summary>Parries landed during the run.</summary>
    public int ParriesLanded { get; }

    /// <summary>Play time of the run in seconds.</summary>
    public float PlayTimeSeconds { get; }

    /// <summary>Player deaths during the run (T11.7).</summary>
    public int Deaths { get; }

    /// <summary>Damage taken by the player during the run (T11.7).</summary>
    public float DamageTaken { get; }

    /// <summary>Quest branches resolved during the run (T11.7).</summary>
    public int QuestBranches { get; }

    /// <summary>Pre-formatted "Zone mm:ss" list of the run, built once at victory (T11.7).</summary>
    public string ZoneTimeSummary { get; }
}

/// <summary>
/// Published by <see cref="Systems.CampfireSystem"/> when a campfire with auto-save is used. The save system
/// (T5.3) subscribes to it; until then nothing listens, and the rest still works (AGENTS.md fallback rule).
/// </summary>
public readonly struct AutoSaveRequestedEvent
{
    public AutoSaveRequestedEvent(int playerId, int campfireEntity)
    {
        PlayerId = playerId;
        CampfireEntity = campfireEntity;
    }

    /// <summary>Player entity whose progress must be saved.</summary>
    public int PlayerId { get; }

    /// <summary>Campfire that asked for the save.</summary>
    public int CampfireEntity { get; }
}

/// <summary>
/// Published by <see cref="Services.ShrineService"/> after a wayside shrine bargain was paid and applied (T26.4).
/// Telemetry, UI and audio may subscribe without the service knowing them.
/// </summary>
public readonly struct ShrineUsedEvent
{
    public ShrineUsedEvent(int playerId, string shrineId, string optionId)
    {
        PlayerId = playerId;
        ShrineId = shrineId ?? string.Empty;
        OptionId = optionId ?? string.Empty;
    }

    /// <summary>Player entity that made the bargain.</summary>
    public int PlayerId { get; }

    /// <summary>Id of the shrine that was used.</summary>
    public string ShrineId { get; }

    /// <summary>Id of the confirmed shrine option.</summary>
    public string OptionId { get; }
}
