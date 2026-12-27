namespace Vaelmoor.Services;

/// <summary>Immutable definition of one bestiary entry, loaded from <c>Data/Bestiary/bestiary.json</c> (T8.4).</summary>
public sealed class BestiaryDefinition
{
    public string Id { get; init; } = string.Empty;

    /// <summary>Localization key of the lore snippet unlocked at tier 1.</summary>
    public string LoreTextKey { get; init; } = string.Empty;

    /// <summary>Localization key of the tactical hint on how the enemy reacts to the Lantern.</summary>
    public string LightReactionKey { get; init; } = string.Empty;

    /// <summary>Permanent tactical bonus: backstab damage multiplier bonus vs this archetype (tier 3).</summary>
    public float BackstabDamageBonus { get; init; }

    /// <summary>Permanent tactical bonus: Dread gain multiplier from this archetype (tier 3).</summary>
    public float DreadGainMultiplier { get; init; } = 1f;

    /// <summary>Permanent tactical bonus: guard-break bonus vs this archetype (tier 3).</summary>
    public float GuardBreakBonus { get; init; }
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
