using Microsoft.Xna.Framework;

using Xunit;

namespace Vaelmoor.Core.Tests.Core;

public sealed class ProjectStructureTests
{
    [Fact]
    public void GameTypeDerivesFromGame()
    {
        Assert.True(typeof(Game).IsAssignableFrom(typeof(VaelmoorGame)));
    }

    [Fact]
    public void GameAssemblyIsNamedVaelmoorCore()
    {
        Assert.Equal("Vaelmoor.Core", typeof(VaelmoorGame).Assembly.GetName().Name);
    }

    [Theory]
    [InlineData("Data/Localization")]
    [InlineData("Data/Classes")]
    [InlineData("Data/Items")]
    [InlineData("Data/Enemies")]
    [InlineData("Data/Quests")]
    [InlineData("Data/Maps")]
    [InlineData("Data/Character")]
    public void DataDirectoriesAreCopiedToOutput(string relativePath)
    {
        Assert.True(Directory.Exists(Path.Combine(AppContext.BaseDirectory, relativePath)));
    }
}
