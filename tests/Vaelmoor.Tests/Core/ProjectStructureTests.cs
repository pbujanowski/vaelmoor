using Microsoft.Xna.Framework;

using Xunit;

namespace Vaelmoor.Tests.Core;

public sealed class ProjectStructureTests
{
    [Fact]
    public void GameTypeDerivesFromGame()
    {
        Assert.True(typeof(Game).IsAssignableFrom(typeof(VaelmoorGame)));
    }

    [Fact]
    public void GameAssemblyIsNamedVaelmoor()
    {
        Assert.Equal("Vaelmoor", typeof(VaelmoorGame).Assembly.GetName().Name);
    }

    [Theory]
    [InlineData("Data/Localization")]
    [InlineData("Data/Classes")]
    [InlineData("Data/Items")]
    [InlineData("Data/Enemies")]
    [InlineData("Data/Quests")]
    [InlineData("Content/Raw/Maps")]
    [InlineData("Data/Character")]
    public void DataDirectoriesAreCopiedToOutput(string relativePath)
    {
        Assert.True(Directory.Exists(Path.Combine(AppContext.BaseDirectory, relativePath)));
    }
}
