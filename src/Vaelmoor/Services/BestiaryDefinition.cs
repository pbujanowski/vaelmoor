namespace Vaelmoor.Services;

/// <summary>Immutable definition of one bestiary entry, loaded from <c>Data/Bestiary/bestiary.json</c> (T8.4).</summary>
public sealed class BestiaryDefinition
{
    public string Id { get; init; } = string.Empty;

    /// <summary>Localization key of the lore snippet unlocked at tier 1.</summary>
    public string LoreTextKey { get; init; } = string.Empty;

    /// <summary>Localization key of the tactical hint on how the enemy reacts to the Lantern.</summary>
    public string LightReactionKey { get; init; } = string.Empty;
}

/// <summary>
/// One zone-completion boon of the consolidated bestiary reward track (T22.4). The boon unlocks once every
/// archetype listed in <see cref="ArchetypeIds"/> reaches full mastery (tier 3) and changes how its zone plays.
/// </summary>
public sealed class BestiaryZoneRewardDefinition
{
    public const float MinBoonMultiplier = 0.5f;
    public const float MaxBoonMultiplier = 2f;

    public string ZoneId { get; init; } = string.Empty;

    public string BoonId { get; init; } = string.Empty;

    public string NameKey { get; init; } = string.Empty;

    public string DescriptionKey { get; init; } = string.Empty;

    /// <summary>Archetype ids (bestiary ids) that must each reach tier 3 to grant this zone boon.</summary>
    public IReadOnlyList<string> ArchetypeIds { get; init; } = Array.Empty<string>();

    /// <summary>Dread-rise multiplier while the player's lantern is completely dry in this zone.</summary>
    public float DryLanternDreadMultiplier { get; init; } = 1f;

    /// <summary>Dread-rise multiplier while unlit in this zone.</summary>
    public float DreadRiseMultiplier { get; init; } = 1f;

    /// <summary>Lantern fuel efficiency multiplier while in this zone.</summary>
    public float LanternFuelEfficiencyMultiplier { get; init; } = 1f;

    /// <summary>Dread-decay multiplier while the lantern is lit in this zone.</summary>
    public float LanternDreadDecayMultiplier { get; init; } = 1f;

    /// <summary>Damage multiplier against hostile monsters while in this zone.</summary>
    public float MonsterDamageMultiplier { get; init; } = 1f;
}

/// <summary>Parsed contents of <c>bestiary.json</c>: entries, per-zone completion boons and the global epilogue.</summary>
public sealed class BestiaryCatalog
{
    public IReadOnlyDictionary<string, BestiaryDefinition> Entries { get; init; } =
        new Dictionary<string, BestiaryDefinition>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<BestiaryZoneRewardDefinition> ZoneRewards { get; init; } = Array.Empty<BestiaryZoneRewardDefinition>();

    public string EpilogueTitleKey { get; init; } = BestiaryLoader.DefaultEpilogueTitleKey;

    public string EpilogueTextKey { get; init; } = BestiaryLoader.DefaultEpilogueTextKey;
}

/// <summary>Immutable definition of one cursed relic, loaded from <c>Data/Items/relics.json</c> (T8.4).</summary>
public sealed class RelicDefinition
{
    public string Id { get; init; } = string.Empty;

    public string NameKey { get; init; } = string.Empty;

    public string DescriptionKey { get; init; } = string.Empty;

    /// <summary>Manifest key of the unique 64x64 relic icon (T15.1).</summary>
    public string IconKey { get; init; } = string.Empty;

    /// <summary>Manifest key of the relic's unique 64x64 sprite; matches <see cref="IconKey"/> (T15.1).</summary>
    public string SpriteKey { get; init; } = string.Empty;

    public string BlessingKey { get; init; } = string.Empty;

    public string CurseKey { get; init; } = string.Empty;

    /// <summary>Localization key of the 2-3 sentence authored prose for the relic (T22.2).</summary>
    public string FlavorKey { get; init; } = string.Empty;

    public float MovementSpeedMultiplier { get; init; } = 1f;

    public float BackstepStaminaCostMultiplier { get; init; } = 1f;

    public bool TrapsVisibleInDarkness { get; init; }

    public bool CanBlock { get; init; } = true;

    public bool CanParry { get; init; } = true;

    public float ParryStaminaRestore { get; init; }

    public float ParryHeal { get; init; }

    public float IncomingDamageMultiplier { get; init; } = 1f;

    public float LanternFuelConsumptionMultiplier { get; init; } = 1f;

    public bool LanternBurnsNearby { get; init; }

    public float DreadGainMultiplierWhenExtinguished { get; init; } = 1f;

    public float MeleeDamageMultiplier { get; init; } = 1f;

    public bool InstantGuardBreakOnStaggered { get; init; }

    public float WindupDurationMultiplier { get; init; } = 1f;

    /// <summary>Damage multiplier while the wearer's lantern is lit (T22.2).</summary>
    public float LanternLitDamageMultiplier { get; init; } = 1f;

    /// <summary>Damage multiplier while the wearer's lantern is dark or dry (T22.2).</summary>
    public float LanternUnlitDamageMultiplier { get; init; } = 1f;

    /// <summary>Extra damage multiplier at full Dread, scaling linearly from zero Dread (T22.2).</summary>
    public float DreadDamageMultiplierBonus { get; init; }

    /// <summary>Scales off-hand catalyst damage, burn damage per second and guard damage (T22.2).</summary>
    public float CatalystPowerMultiplier { get; init; } = 1f;
}
