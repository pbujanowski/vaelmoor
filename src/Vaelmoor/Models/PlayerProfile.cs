namespace Vaelmoor.Models;

/// <summary>Grammatical gender of the player character (T10.7).</summary>
public enum CharacterGender
{
    Male = 0,
    Female = 1,
}

/// <summary>
/// Pure data and naming rules for the character creator profile (T10.7). No ECS or rendering logic lives here.
/// </summary>
public static class PlayerProfileRules
{
    /// <summary>Number of appearance variants available in the creator.</summary>
    public const int AppearanceVariantCount = 8;

    /// <summary>Preset dark-fantasy names cycled on the name row.</summary>
    public static IReadOnlyList<string> NamePresets { get; } = new[]
    {
        "Aldric",
        "Maren",
        "Cedrik",
        "Ysolde",
        "Bran",
        "Rowena",
    };

    private static readonly string[] _classes = { "vanguard", "stalker", "witchhunter" };

    // Pre-built base sprite keys: [class][gender][variant], so Update/Draw never allocate.
    private static readonly string[,,] _spriteBaseKeys = BuildSpriteBaseKeys();

    /// <summary>Clamps an appearance preset to the valid 0..7 range (T12.2).</summary>
    public static int ClampVariant(int variant)
    {
        return Math.Clamp(variant, 0, AppearanceVariantCount - 1);
    }

    /// <summary>Returns the class-independent sprite base key, for example <c>player_vanguard_female_2</c>.</summary>
    public static string GetSpriteBaseKey(string? classId, CharacterGender gender, int variant)
    {
        int classIndex = GetClassIndex(classId);
        int genderIndex = gender == CharacterGender.Female ? 1 : 0;
        return _spriteBaseKeys[classIndex, genderIndex, ClampVariant(variant)];
    }

    /// <summary>Returns the sprite base key of a class enum.</summary>
    public static string GetSpriteBaseKey(PlayerClass playerClass, CharacterGender gender, int variant)
    {
        int classIndex = Math.Clamp((int)playerClass - 1, 0, _classes.Length - 1);
        int genderIndex = gender == CharacterGender.Female ? 1 : 0;
        return _spriteBaseKeys[classIndex, genderIndex, ClampVariant(variant)];
    }

    /// <summary>Normalizes a profile name; blank names fall back to the first preset.</summary>
    public static string NormalizeName(string? name)
    {
        string trimmed = (name ?? string.Empty).Trim();

        if (trimmed.Length > 24)
        {
            trimmed = trimmed[..24];
        }

        return trimmed.Length == 0 ? NamePresets[0] : trimmed;
    }

    private static int GetClassIndex(string? classId)
    {
        if (string.Equals(classId, "Stalker", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (string.Equals(classId, "WitchHunter", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        return 0;
    }

    private static string[,,] BuildSpriteBaseKeys()
    {
        string[,,] keys = new string[_classes.Length, 2, AppearanceVariantCount];

        for (int c = 0; c < _classes.Length; c++)
        {
            for (int g = 0; g < 2; g++)
            {
                string gender = g == 0 ? "male" : "female";

                for (int v = 0; v < AppearanceVariantCount; v++)
                {
                    keys[c, g, v] = $"player_{_classes[c]}_{gender}_{v + 1}";
                }
            }
        }

        return keys;
    }
}
