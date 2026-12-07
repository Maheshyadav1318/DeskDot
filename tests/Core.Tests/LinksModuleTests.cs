using System;
using System.IO;
using System.Threading.Tasks;
using DeskDot.Core.Modules;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class LinksModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.LinksTests",
        Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("https://example.com/docs", true, "https://example.com/docs")]
    [InlineData("http://localhost:8080/health", true, "http://localhost:8080/health")]
    [InlineData("github.com/dotnet", true, "https://github.com/dotnet")]
    [InlineData("javascript:alert(1)", false, null)]
    [InlineData("file:///C:/Windows/win.ini", false, null)]
    [InlineData("", false, null)]
    public void TryNormalizeHttpUri_EnforcesHttpOrHttpsOnly(string raw, bool expectedOk, string? expectedPrefix)
    {
        bool ok = LinksModule.TryNormalizeHttpUri(raw, out Uri? uri);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.NotNull(uri);
            Assert.StartsWith(expectedPrefix!, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            Assert.Null(uri);
        }
    }

    [Fact]
    public async Task SearchEnginesAndSavedLinks_PersistAndInvokeLauncherOnExplicitClick()
    {
        AppPaths paths = new(_tempRoot);
        FakeUriLauncher launcher = new();

        using (LinksModule module = new(paths, launcher))
        {
            await module.InitializeAsync();

            SearchEngineOption wikipedia = Assert.Single(module.Engines, e => e.Id == "wikipedia");
            await module.SelectEngineCommand.ExecuteAsync(wikipedia);

            module.SearchQuery = "WinRT GSMTC";
            module.ExecuteWebSearchCommand.Execute(null);
            Assert.NotNull(launcher.LastOpenedUri);
            Assert.Equal("https://en.wikipedia.org/wiki/Special:Search?search=WinRT%20GSMTC", launcher.LastOpenedUri.AbsoluteUri);

            module.NewTitle = "Docs";
            module.NewUrl = "learn.microsoft.com";
            await module.AddLinkCommand.ExecuteAsync(null);
            Assert.Single(module.Links);

            module.OpenLinkCommand.Execute(module.Links[0]);
            Assert.Equal("https://learn.microsoft.com/", launcher.LastOpenedUri.AbsoluteUri);
        }

        using (LinksModule reloaded = new(paths, launcher))
        {
            await reloaded.InitializeAsync();
            Assert.Equal("wikipedia", reloaded.SelectedEngine.Id);
            SavedLinkViewModel saved = Assert.Single(reloaded.Links);
            Assert.Equal("Docs", saved.Title);

            await reloaded.DeleteLinkCommand.ExecuteAsync(saved);
            Assert.Empty(reloaded.Links);
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class FakeUriLauncher : IExternalUriLauncher
    {
        public Uri? LastOpenedUri { get; private set; }

        public bool TryOpenHttpUri(Uri uri, out string? errorMessage)
        {
            LastOpenedUri = uri;
            errorMessage = null;
            return true;
        }
    }
}
