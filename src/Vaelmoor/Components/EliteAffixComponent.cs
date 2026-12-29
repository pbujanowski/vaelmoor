using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>
/// Authored affix carried by an elite enemy (T26.1). Pure data: resolved once at spawn from
/// <c>Data/Enemies/affixes.json</c>; the nameplate reads <see cref="NameKey"/> and the combat systems read the
/// leech values. Bosses never carry this component.
/// </summary>
public struct EliteAffixComponent
{
    /// <summary>Affix id from the data file, for example <c>Ashen</c>.</summary>
    public string AffixId;

    /// <summary>Localization key of the affix name shown on the elite nameplate.</summary>
    public string NameKey;

    /// <summary>Visual cue colour of the affix: sprite rim tint and nameplate accent.</summary>
    public Color Tint;

    /// <summary>Fraction of damage dealt that is healed back to the attacker on a landed hit.</summary>
    public float LeechPercent;

    /// <summary>Cap per hit as a fraction of the attacker's max health.</summary>
    public float LeechCap;
}
