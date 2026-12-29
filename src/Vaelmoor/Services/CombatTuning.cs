using Microsoft.Xna.Framework;

namespace Vaelmoor.Services;

/// <summary>
/// Data-driven combat balance tuning loaded from <c>Data/Combat/combat.json</c> (T11.2).
/// All durations are seconds, distances/reach are world pixels, impulses are pixels per second, dot thresholds are
/// cosines in <c>[-1, 1]</c> and multipliers scale the base value. Immutable after loading; the runtime systems hold
/// one cached instance, so reading it never allocates.
/// </summary>
public class CombatTuningConfig
{
    public ActionTuning Action { get; init; } = new();

    public MeleeTuning Melee { get; init; } = new();

    public DefenseTuning Defense { get; init; } = new();

    public ProjectileTuning Projectile { get; init; } = new();

    public AssistTuning Assist { get; init; } = new();

    /// <summary>Fallback rules used when <c>combat.json</c> is missing, empty or malformed.</summary>
    public static CombatTuningConfig Default { get; } = new();
}

/// <summary>Accessibility assist preset multipliers (T24.3); distinct from Run Vows.</summary>
public sealed class AssistTuning
{
    public float EnemyDamageMultiplier { get; init; } = 0.75f;

    public float TelegraphWindowMultiplier { get; init; } = 1.2f;

    public float DreadGainMultiplier { get; init; } = 0.75f;

    public static AssistTuning Default { get; } = new();
}

/// <summary>Concrete shipped combat configuration; alias-friendly name for the cached provider.</summary>
public sealed class CombatConfig : CombatTuningConfig
{
}

/// <summary>Action state machine tuning: input buffer, stamina costs, phase windows and backstep footwork.</summary>
public sealed class ActionTuning
{
    public float InputBufferWindow { get; init; } = 0.15f;

    public float AttackStaminaCost { get; init; } = 12f;

    public float DodgeStaminaCost { get; init; } = 18f;

    public float AttackWindupDuration { get; init; } = 0.2f;

    public float AttackActiveDuration { get; init; } = 0.12f;

    public float AttackRecoveryDuration { get; init; } = 0.35f;

    public float DodgeWindupDuration { get; init; } = 0.05f;

    public float DodgeActiveDuration { get; init; } = 0.18f;

    public float DodgeRecoveryDuration { get; init; } = 0.22f;

    public float BackstepStaminaCost { get; init; } = 12f;

    public float BackstepDistance { get; init; } = 36f;

    public float BackstepWindupDuration { get; init; } = 0.05f;

    public float BackstepActiveDuration { get; init; } = 0.12f;

    public float BackstepRecoveryDuration { get; init; } = 0.18f;

    public float MinimumAttackWindupDuration { get; init; } = 0.01f;

    public static ActionTuning Default { get; } = new();
}

/// <summary>Melee hit resolution, guard/backstab multipliers, hit feedback and VenomEdge tuning.</summary>
public sealed class MeleeTuning
{
    public float ConeDotThreshold { get; init; } = 0.5f;

    public float BackstabFacingDotThreshold { get; init; } = 0.7f;

    public float BackstabMultiplier { get; init; } = 1.5f;

    public float DefaultWeaponRange { get; init; } = 56f;

    public float DefaultKnockbackForce { get; init; } = 220f;

    public float DefaultBaseDamage { get; init; } = 10f;

    public float DefaultStrengthDamageScale { get; init; } = 0.5f;

    public float DefaultDexterityDamageScale { get; init; } = 0.25f;

    public float MinimumLandedDamage { get; init; } = 1f;

    public float HitstopDuration { get; init; } = 0.04f;

    public float CameraShakeIntensity { get; init; } = 2f;

    public float CameraShakeDuration { get; init; } = 0.08f;

    public float GuardDamageMultiplier { get; init; } = 0.2f;

    public float GuardRecoilForce { get; init; } = 90f;

    public float VenomEdgeDuration { get; init; } = 4f;

    public float VenomEdgeDamageRank1 { get; init; } = 4f;

    public float VenomEdgeDamageRank2 { get; init; } = 7f;

    public static MeleeTuning Default { get; } = new();
}

/// <summary>Block, parry, guard, class mechanic and defensive skill tuning.</summary>
public sealed class DefenseTuning
{
    public float FrontalBlockDotThreshold { get; init; } = 0.5f;

    public float BlockedDamageMultiplier { get; init; } = 0.15f;

    public float BlockStaminaCost { get; init; } = 15f;

    public float ParryWindow { get; init; } = 0.15f;

    public float ParryStaggerDuration { get; init; } = 1.5f;

    public float StaminaBreakStaggerDuration { get; init; } = 1.5f;

    public float ShadowstepDistance { get; init; } = 32f;

    public float ShadowstepRange { get; init; } = 96f;

    public float ShadowstepStaminaCost { get; init; } = 20f;

    public float ShadowstepInvulnerability { get; init; } = 0.25f;

    public float SnapShotInvulnerability { get; init; } = 0.2f;

    public float SnapShotRange { get; init; } = 220f;

    public float SnapShotConeDotThreshold { get; init; } = 0.5f;

    public float SnapShotDamage { get; init; } = 6f;

    public float SnapShotSlowFactor { get; init; } = 0.5f;

    public float SnapShotSlowDuration { get; init; } = 1.5f;

    public float GuardBreakThreshold { get; init; } = 100f;

    public float GuardBreakGainPerHit { get; init; } = 2.5f;

    public float GuardBreakFlatGain { get; init; } = 5f;

    public float GuardBreakDecayPerSecond { get; init; } = 18f;

    public float PostAttackGuardDrop { get; init; } = 0.45f;

    public float GuardBreakStaggerDuration { get; init; } = 1.2f;

    public float GuardArcDotThreshold { get; init; } = -0.342f;

    public float ShieldBashDamageRank1 { get; init; } = 15f;

    public float ShieldBashDamageRank2 { get; init; } = 30f;

    public float ShieldBashKnockbackForce { get; init; } = 400f;

    public float LanternWardRadius { get; init; } = 110f;

    public float LanternWardSlowMultiplier { get; init; } = 0.7f;

    public float LanternWardSlowDuration { get; init; } = 0.25f;

    public float IronResolveReductionRank1 { get; init; } = 0.25f;

    public float IronResolveReductionRank2 { get; init; } = 0.4f;

    public float ShadowVeilDurationRank1 { get; init; } = 1.5f;

    public float ShadowVeilDurationRank2 { get; init; } = 2.5f;

    public static DefenseTuning Default { get; } = new();
}

/// <summary>Ranged aim assist, projectile collision/feedback and ranged skill tuning.</summary>
public sealed class ProjectileTuning
{
    public float AimAssistDotThreshold { get; init; } = 0.96f;

    public float MuzzleOffset { get; init; } = 16f;

    public int ProjectileColliderSize { get; init; } = 6;

    public float DefaultBodyRadius { get; init; } = 16f;

    public float SnapShotRange { get; init; } = 220f;

    public float SilveredTipsIgnoreRank1 { get; init; } = 0.5f;

    public float SilveredTipsIgnoreRank2 { get; init; } = 1f;

    public float PinnedDownDurationRank1 { get; init; } = 1f;

    public float PinnedDownDurationRank2 { get; init; } = 1.75f;

    public float ProjectileKnockbackForce { get; init; } = 140f;

    public static ProjectileTuning Default { get; } = new();
}
