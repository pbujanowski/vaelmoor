using Vaelmoor.Components;

namespace Vaelmoor.Models;

/// <summary>Authored metadata of one hallucination variant (T26.3): its localized keys and reused sprite.</summary>
public readonly struct HallucinationVariantDefinition
{
    public HallucinationVariantDefinition(
        HallucinationVariantKind kind,
        string nameKey,
        string flavorKey,
        string spriteKey)
    {
        Kind = kind;
        NameKey = nameKey;
        FlavorKey = flavorKey;
        SpriteKey = spriteKey;
    }

    /// <summary>Which variant this entry describes.</summary>
    public HallucinationVariantKind Kind { get; }

    /// <summary>Localization key of the variant name.</summary>
    public string NameKey { get; }

    /// <summary>Localization key of the authored flavor prose (at least two sentences in every language).</summary>
    public string FlavorKey { get; }

    /// <summary>Existing manifest sprite key; no new art is introduced by T26.3.</summary>
    public string SpriteKey { get; }
}

/// <summary>
/// Handcrafted catalog of the three false signals (T26.3). Data stays in constants because the variants need no
/// tuning beyond the system rules; localized prose lives in <c>en.json</c> and <c>pl.json</c>.
/// </summary>
public static class HallucinationVariantCatalog
{
    /// <summary>Number of authored variants; must match the <see cref="HallucinationVariantKind"/> values.</summary>
    public const int VariantCount = 3;

    public const string FalseLootNameKey = "hallucination.falseLoot.name";

    public const string FalseLootFlavorKey = "hallucination.falseLoot.flavor";

    public const string MimicShadeNameKey = "hallucination.mimicShade.name";

    public const string MimicShadeFlavorKey = "hallucination.mimicShade.flavor";

    public const string WhisperHintNameKey = "hallucination.whisperHint.name";

    public const string WhisperHintFlavorKey = "hallucination.whisperHint.flavor";

    private static readonly HallucinationVariantDefinition[] _definitions =
    {
        new(
            HallucinationVariantKind.FalseLoot,
            FalseLootNameKey,
            FalseLootFlavorKey,
            "loot_drop"),
        new(
            HallucinationVariantKind.MimicShade,
            MimicShadeNameKey,
            MimicShadeFlavorKey,
            "enemy_shadowstalker"),
        new(
            HallucinationVariantKind.WhisperHint,
            WhisperHintNameKey,
            WhisperHintFlavorKey,
            "icon_jar_of_mire_willo_the_wisp"),
    };

    /// <summary>Returns the definition of one variant; an unknown value falls back to <see cref="HallucinationVariantKind.FalseLoot"/>.</summary>
    public static HallucinationVariantDefinition Get(HallucinationVariantKind kind)
    {
        int index = (int)kind;

        if ((uint)index >= (uint)_definitions.Length)
        {
            index = 0;
        }

        return _definitions[index];
    }
}
