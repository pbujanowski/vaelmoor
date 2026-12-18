using Vaelmoor.Models;

namespace Vaelmoor.Components;

/// <summary>
/// Character creator metadata carried by the player entity (T10.7). Pure data: no rules or logic.
/// </summary>
public struct PlayerProfileComponent
{
    public string PlayerName;
    public CharacterGender Gender;
    public int AppearanceVariant;

    public PlayerProfileComponent(string playerName, CharacterGender gender = CharacterGender.Male, int appearanceVariant = 0)
    {
        PlayerName = playerName ?? string.Empty;
        Gender = gender == CharacterGender.Female ? CharacterGender.Female : CharacterGender.Male;
        AppearanceVariant = PlayerProfileRules.ClampVariant(appearanceVariant);
    }
}
