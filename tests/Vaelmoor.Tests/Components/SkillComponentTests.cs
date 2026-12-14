using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Tests.Components;

public sealed class SkillComponentTests
{
    [Fact]
    public void ConstructorStartsWithNoPointsAndNoSkills()
    {
        SkillComponent skills = new();

        Assert.Equal(0, skills.UnspentAttributePoints);
        Assert.Equal(0, skills.UnspentSkillPoints);
        Assert.Empty(skills.UnlockedSkills);
    }

    [Fact]
    public void ConstructorKeepsTheGivenPoints()
    {
        SkillComponent skills = new(3, 2);

        Assert.Equal(3, skills.UnspentAttributePoints);
        Assert.Equal(2, skills.UnspentSkillPoints);
    }

    [Fact]
    public void ConstructorClampsNegativePointsToZero()
    {
        SkillComponent skills = new(-4, -7);

        Assert.Equal(0, skills.UnspentAttributePoints);
        Assert.Equal(0, skills.UnspentSkillPoints);
    }

    [Fact]
    public void UnlockedSkillsUseACaseInsensitiveLookup()
    {
        SkillComponent skills = new();
        skills.UnlockedSkills["SwordMastery"] = 2;

        Assert.Equal(2, skills.UnlockedSkills["swordmastery"]);
        Assert.Equal(2, skills.UnlockedSkills["SWORDMASTERY"]);
    }

    [Fact]
    public void UnknownSkillIsAbsentFromUnlockedSkills()
    {
        SkillComponent skills = new();

        Assert.False(skills.UnlockedSkills.ContainsKey("Stealth"));
    }
}
