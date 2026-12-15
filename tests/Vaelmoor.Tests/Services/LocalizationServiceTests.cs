using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class LocalizationServiceTests : IDisposable
{
    private readonly string _directory;

    public LocalizationServiceTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-loc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void LoadReadsFlatJsonDictionary()
    {
        WriteLanguageFile("en", """{ "hud.health": "Health", "menu.play": "Play" }""");

        LocalizationService service = LocalizationService.Load(_directory);

        Assert.Equal("en", service.Language);
        Assert.Equal(2, service.Count);
        Assert.Equal("Health", service.Get("hud.health"));
        Assert.Equal("Play", service.Get("menu.play"));
    }

    [Fact]
    public void LoadReadsRequestedLanguage()
    {
        WriteLanguageFile("en", """{ "hud.health": "Health" }""");
        WriteLanguageFile("pl", """{ "hud.health": "Zdrowie" }""");

        LocalizationService service = LocalizationService.Load(_directory, "pl");

        Assert.Equal("pl", service.Language);
        Assert.Equal("Zdrowie", service.Get("hud.health"));
    }

    [Fact]
    public void GetReturnsKeyAndWarnsWhenKeyIsMissing()
    {
        WriteLanguageFile("en", """{ "hud.health": "Health" }""");
        List<string> warnings = new();
        LocalizationService service = LocalizationService.Load(_directory, "en", warnings.Add);

        string text = service.Get("hud.missing");

        Assert.Equal("hud.missing", text);
        Assert.Single(warnings);
        Assert.Contains("hud.missing", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void GetDoesNotWarnForExistingKey()
    {
        WriteLanguageFile("en", """{ "hud.health": "Health" }""");
        List<string> warnings = new();
        LocalizationService service = LocalizationService.Load(_directory, "en", warnings.Add);

        _ = service.Get("hud.health");

        Assert.Empty(warnings);
    }

    [Fact]
    public void LoadFallsBackToDefaultLanguageWhenFileIsMissing()
    {
        WriteLanguageFile("en", """{ "hud.health": "Health" }""");
        List<string> warnings = new();

        LocalizationService service = LocalizationService.Load(_directory, "de", warnings.Add);

        Assert.Equal(LocalizationService.DefaultLanguage, service.Language);
        Assert.Equal("Health", service.Get("hud.health"));
        Assert.NotEmpty(warnings);
    }

    [Fact]
    public void LoadWithMissingDirectoryReturnsKeyFallbackWithoutThrowing()
    {
        List<string> warnings = new();
        LocalizationService service = LocalizationService.Load(Path.Combine(_directory, "absent"), "en", warnings.Add);

        Assert.Equal(0, service.Count);
        Assert.Equal("menu.play", service.Get("menu.play"));
        Assert.Equal(2, warnings.Count);
    }

    [Fact]
    public void LoadWithInvalidJsonReturnsEmptyServiceWithoutThrowing()
    {
        WriteLanguageFile("en", "{ not json");
        List<string> warnings = new();

        LocalizationService service = LocalizationService.Load(_directory, "en", warnings.Add);

        Assert.Equal(0, service.Count);
        Assert.Equal("hud.health", service.Get("hud.health"));
        Assert.NotEmpty(warnings);
    }

    [Fact]
    public void LoadFallsBackToDefaultLanguageWhenRequestedFileHasInvalidJson()
    {
        WriteLanguageFile("en", """{ "hud.health": "Health" }""");
        WriteLanguageFile("pl", "{ not json");
        List<string> warnings = new();

        LocalizationService service = LocalizationService.Load(_directory, "pl", warnings.Add);

        Assert.Equal(LocalizationService.DefaultLanguage, service.Language);
        Assert.Equal("Health", service.Get("hud.health"));
        Assert.NotEmpty(warnings);
    }

    [Fact]
    public void GetEmptyValueIsReturnedAsIs()
    {
        WriteLanguageFile("en", """{ "empty": "" }""");
        LocalizationService service = LocalizationService.Load(_directory);

        Assert.Equal(string.Empty, service.Get("empty"));
    }

    [Fact]
    public void ShippedEnglishAndPolishFilesLoadAndShareKeys()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, "Data", "Localization");

        LocalizationService english = LocalizationService.Load(localizationDirectory, "en");
        LocalizationService polish = LocalizationService.Load(localizationDirectory, "pl");

        Assert.True(english.Count > 0);
        Assert.Equal(english.Count, polish.Count);
        Assert.Equal("Vaelmoor", english.Get("game.title"));
        Assert.Equal("Zdrowie", polish.Get("hud.health"));
    }

    [Fact]
    public void SetLanguageSwitchesStringsAndFiresChangedOnce()
    {
        WriteLanguageFile("en", """{ "hud.health": "Health" }""");
        WriteLanguageFile("pl", """{ "hud.health": "Zdrowie" }""");
        LocalizationService service = LocalizationService.Load(_directory, "en");
        List<LocalizationChangedEvent> changes = new();
        service.Changed += changes.Add;

        Assert.True(service.SetLanguage("pl"));

        Assert.Equal("pl", service.Language);
        Assert.Equal("Zdrowie", service.Get("hud.health"));
        LocalizationChangedEvent change = Assert.Single(changes);
        Assert.Equal("pl", change.Language);
        Assert.Equal("en", change.PreviousLanguage);
    }

    [Fact]
    public void SetLanguageToTheActiveLanguageFiresNoEvent()
    {
        WriteLanguageFile("en", """{ "hud.health": "Health" }""");
        LocalizationService service = LocalizationService.Load(_directory, "en");
        List<LocalizationChangedEvent> changes = new();
        service.Changed += changes.Add;

        Assert.False(service.SetLanguage("en"));

        Assert.Empty(changes);
    }

    [Fact]
    public void SetLanguageWithUnknownFileKeepsTheCurrentLanguage()
    {
        WriteLanguageFile("en", """{ "hud.health": "Health" }""");
        LocalizationService service = LocalizationService.Load(_directory, "en");
        List<LocalizationChangedEvent> changes = new();
        service.Changed += changes.Add;

        Assert.False(service.SetLanguage("de"));

        Assert.Equal("en", service.Language);
        Assert.Equal("Health", service.Get("hud.health"));
        Assert.Empty(changes);
    }

    private void WriteLanguageFile(string language, string json)
    {
        File.WriteAllText(Path.Combine(_directory, language + ".json"), json);
    }
}
