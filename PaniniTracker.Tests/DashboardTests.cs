using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using PaniniTracker.Core.Models;
using PaniniTracker.Web.Components;
using Xunit;

namespace PaniniTracker.Tests;

public class DashboardTests
{
    private static async Task<string> Render<T>(Dictionary<string, object?> parameters) where T : IComponent
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services,
            services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var component = await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(parameters));
            return System.Net.WebUtility.HtmlDecode(component.ToHtmlString());
        });
    }

    [Theory]
    [InlineData(true, 468)]
    [InlineData(false, 991)]
    public async Task DashboardSeparatesBaseAndOptionalProgress(bool extra, int count)
    {
        var album = extra ? AlbumDefinition.EuroLeague : AlbumDefinition.Fifa;
        var html = await Render<CollectionDashboard>(new()
        {
            ["Album"] = album,
            ["Summary"] = new CollectionSummary { Owned = count, Total = count, CompletionPercentage = 100 },
            ["Duplicates"] = 27,
            ["Extras"] = new CollectionSummary { Owned = 7, Total = 40, CompletionPercentage = 17.5 },
            ["Rare"] = new CollectionSummary { Owned = 5, Total = 20 },
            ["SuperRare"] = new CollectionSummary { Owned = 2, Total = 20 }
        });
        Assert.Contains(album.Name, html);
        Assert.Contains("100%", html);
        Assert.Contains($"max=\"{count}\"", html);
        Assert.Contains("<dd>27</dd>", html);
        Assert.Equal(extra, html.Contains("Extra Stickers"));
        Assert.Equal(extra, html.Contains("17,5%"));
        Assert.Equal(extra, html.Contains("5 / 20"));
        Assert.Equal(extra, html.Contains("2 / 20"));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("owned")]
    [InlineData("duplicates")]
    [InlineData("stats")]
    [InlineData("manage")]
    public async Task NavigationHasFiveOptionsWithOneSelected(string active)
    {
        var html = await Render<CollectionNav>(new() { ["Active"] = active });
        Assert.Equal(5, html.Split("<button").Length - 1);
        Assert.Equal(1, html.Split("aria-pressed=\"true\"").Length - 1);
    }

    [Fact]
    public async Task QuickEntryDisplaysAlbumSpecificExampleAndAllActions()
    {
        foreach (var album in new[] { AlbumDefinition.Fifa, AlbumDefinition.EuroLeague })
        {
            var html = await Render<QuickEntry>(new() { ["Example"] = album.InputExample });
            Assert.Contains(album.InputExample, html);
            Assert.Contains("Προσθήκη", html);
            Assert.Contains("Αφαίρεση", html);
            Assert.Contains("Καθαρισμός πεδίου", html);
        }
    }
}
