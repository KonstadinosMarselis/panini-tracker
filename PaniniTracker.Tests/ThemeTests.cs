using Microsoft.JSInterop;
using PaniniTracker.Web.Services;
using Xunit;

namespace PaniniTracker.Tests;

public sealed class ThemeTests
{
    [Theory]
    [InlineData("midnight")]
    [InlineData("light")]
    [InlineData("ocean")]
    [InlineData("emerald")]
    [InlineData("sunset")]
    [InlineData("royal")]
    [InlineData("graphite")]
    public async Task SelectionSurvivesReinitializationAndCanReset(string id)
    {
        Assert.Contains(id, ThemeService.Options);
        var js = new ThemeRuntime();
        var theme = new ThemeService(js);
        await theme.SelectAsync(id);
        Assert.True(theme.Saved);
        Assert.Equal(id, js.Value);
        var next = new ThemeService(js);
        await next.InitializeAsync();
        Assert.Equal(id, next.Current);
        await next.SelectAsync(ThemeService.Default);
        Assert.Equal("midnight", js.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("Light")]
    public async Task InvalidPreferenceFallsBackWithoutWriting(string? stored)
    {
        var js = new ThemeRuntime { Value = stored };
        var service = new ThemeService(js);
        await service.InitializeAsync();
        Assert.Equal("midnight", service.Current);
        Assert.Equal(0, js.Writes);
    }

    [Fact]
    public async Task FailedPersistenceIsReportedAndCanBeRetried()
    {
        var js = new ThemeRuntime { Fail = true };
        var service = new ThemeService(js);
        await service.SelectAsync("royal");
        Assert.Equal("royal", service.Current);
        Assert.False(service.Saved);
        Assert.Null(js.Value);
        js.Fail = false;
        await service.SelectAsync("royal");
        Assert.True(service.Saved);
        Assert.Equal("royal", js.Value);
    }

    private sealed class ThemeRuntime : IJSRuntime
    {
        public string? Value;
        public bool Fail;
        public int Writes;

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args)
            => InvokeAsync<T>(identifier, args);

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            if (identifier == "paniniTheme.current")
                return ValueTask.FromResult((T)(object)Value!);
            Assert.Equal("paniniTheme.select", identifier);
            if (!Fail) Value = Assert.IsType<string>(Assert.Single(args!));
            Writes++;
            return ValueTask.FromResult((T)(object)!Fail);
        }
    }
}
