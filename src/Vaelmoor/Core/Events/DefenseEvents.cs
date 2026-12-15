using Microsoft.Xna.Framework;
using Vaelmoor.Components;

namespace Vaelmoor;

/// <summary>
/// Published by the combat system when a hit was defended. <see cref="Systems.DefenseSystem"/> spends the block
/// stamina and staggers the attacker on a parry, so the two systems never call each other directly
/// (AGENTS.md event-driven rule).
/// </summary>
public readonly struct HitDefendedEvent
{
    public HitDefendedEvent(int defenderId, int attackerId, DefenseOutcome outcome)
    {
        DefenderId = defenderId;
        AttackerId = attackerId;
        Outcome = outcome;
    }

    /// <summary>Entity that defended the hit.</summary>
    public int DefenderId { get; }

    /// <summary>Entity whose attack was defended.</summary>
    public int AttackerId { get; }

    /// <summary>How the hit was defended.</summary>
    public DefenseOutcome Outcome { get; }
}

/// <summary>
/// Published when a hit landed on the raised directional guard of an entity (T7.1b). The guard absorbs most of the
/// damage, so the attacker gets a metallic clank, a spark burst and a small recoil instead of full damage.
/// <see cref="Systems.DefenseSystem"/> builds the guard meter from it and <see cref="Services.AudioService"/> plays
/// <c>sfx_guard_clank</c>.
/// </summary>
public readonly struct GuardClankEvent
{
    public GuardClankEvent(int defenderId, int attackerId, Vector2 hitDirection, float guardDamage)
    {
        DefenderId = defenderId;
        AttackerId = attackerId;
        HitDirection = hitDirection;
        GuardDamage = guardDamage;
    }

    /// <summary>Entity that held the guard.</summary>
    public int DefenderId { get; }

    /// <summary>Entity whose attack clanged off the guard.</summary>
    public int AttackerId { get; }

    /// <summary>Normalized direction of the hit, from the attacker toward the defender.</summary>
    public Vector2 HitDirection { get; }

    /// <summary>Damage the guard absorbed before it was reduced, so the meter grows with the weight of the strike.</summary>
    public float GuardDamage { get; }
}

/// <summary>
/// Published when a guard reaches the break threshold and its holder is staggered (T7.2).
/// <see cref="Services.AudioService"/> plays <c>sfx_guard_break</c>.
/// </summary>
public readonly struct GuardBreakEvent
{
    public GuardBreakEvent(int entityId, Vector2 position)
    {
        EntityId = entityId;
        Position = position;
    }

    /// <summary>Entity whose guard broke.</summary>
    public int EntityId { get; }

    /// <summary>World position where the guard broke.</summary>
    public Vector2 Position { get; }
}

/// <summary>
/// Published when an entity performs the grounded quick backstep (T7.2). <see cref="Services.AudioService"/> plays
/// <c>sfx_backstep</c>.
/// </summary>
public readonly struct BackstepEvent
{
    public BackstepEvent(int entityId, Vector2 position)
    {
        EntityId = entityId;
        Position = position;
    }

    /// <summary>Entity that stepped back.</summary>
    public int EntityId { get; }

    /// <summary>World position that the entity landed on (entity center).</summary>
    public Vector2 Position { get; }
}

/// <summary>
/// Published when an entity emits the one-frame windup glint (T7.2). <see cref="Services.AudioService"/> plays
/// <c>sfx_telegraph_glint</c>.
/// </summary>
public readonly struct TelegraphGlintEvent
{
    public TelegraphGlintEvent(int entityId, Vector2 position, Color glintColor)
    {
        EntityId = entityId;
        Position = position;
        GlintColor = glintColor;
    }

    /// <summary>Entity that telegraphed a strike.</summary>
    public int EntityId { get; }

    /// <summary>World position of the entity center.</summary>
    public Vector2 Position { get; }

    /// <summary>Glint color: warm amber <c>#FFD27A</c> or teal <c>#7FCFB8</c> (T7.2).</summary>
    public Color GlintColor { get; }
}

/// <summary>
/// Published on every surface-aware footstep of a moving entity (T7.2). <see cref="Services.AudioService"/> plays the
/// cue named by <see cref="CueKey"/> (<c>sfx_step_camp</c>, <c>sfx_step_woods</c> or <c>sfx_step_swamp</c>).
/// </summary>
public readonly struct FootstepEvent
{
    public FootstepEvent(int entityId, Vector2 position, string cueKey)
    {
        EntityId = entityId;
        Position = position;
        CueKey = cueKey ?? string.Empty;
    }

    /// <summary>Entity that made the step.</summary>
    public int EntityId { get; }

    /// <summary>World position of the entity center.</summary>
    public Vector2 Position { get; }

    /// <summary>Audio asset key of the surface under the foot.</summary>
    public string CueKey { get; }
}

/// <summary>Published when a Stalker dashes behind an attacking enemy. SFX and VFX subscribe to it.</summary>
public readonly struct ShadowstepEvent
{
    public ShadowstepEvent(int defenderId, int attackerId, Vector2 position)
    {
        DefenderId = defenderId;
        AttackerId = attackerId;
        Position = position;
    }

    /// <summary>Entity that stepped.</summary>
    public int DefenderId { get; }

    /// <summary>Attacking entity that the step moved behind.</summary>
    public int AttackerId { get; }

    /// <summary>World position that the defender landed on (entity center).</summary>
    public Vector2 Position { get; }
}

/// <summary>
/// Published when a WitchHunter dodge fires the automatic crossbow bolt. The projectile system (T2.5)
/// turns it into a real bolt, so this task never spawns projectiles itself.
/// </summary>
public readonly struct SnapShotFiredEvent
{
    public SnapShotFiredEvent(int shooterId, int targetId, Vector2 direction, float damage, float slowFactor, float slowDuration)
    {
        ShooterId = shooterId;
        TargetId = targetId;
        Direction = direction;
        Damage = damage;
        SlowFactor = slowFactor;
        SlowDuration = slowDuration;
    }

    /// <summary>Entity that fired the bolt.</summary>
    public int ShooterId { get; }

    /// <summary>Nearest enemy in front of the shooter at the moment the bolt left the crossbow.</summary>
    public int TargetId { get; }

    /// <summary>Normalized travel direction of the bolt.</summary>
    public Vector2 Direction { get; }

    /// <summary>Damage of the bolt.</summary>
    public float Damage { get; }

    /// <summary>Movement multiplier applied to a target that the bolt slows, for example <c>0.5</c>.</summary>
    public float SlowFactor { get; }

    /// <summary>Length of the slow in seconds.</summary>
    public float SlowDuration { get; }
}
