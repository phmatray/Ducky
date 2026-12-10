using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ducky.Docs.Tests.Blazor;

#region source-state
public sealed record Scoreboard(IReadOnlyList<string> Leaders, DateTimeOffset At);

// No reducer for the source: the built-in one replaces the state with each published value.
public sealed class ScoreboardSlice : Slice<Scoreboard>
{
    protected override Scoreboard Initial => new([], default);
}
#endregion

#region source-publisher
public sealed class ScoreboardRefresher(StateSource<Scoreboard> scoreboard, TimeProvider time) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), time);
        do
        {
            // Publish returns at once: each circuit reduces the value later, on a thread-pool thread.
            scoreboard.Publish(new Scoreboard(["ada", "linus"], time.GetUtcNow()));
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
#endregion

#region source-mapping
public sealed record Header(string Leader);

// Maps the source into a slice of another state type.
public sealed class HeaderSlice : Slice<Header>
{
    public HeaderSlice() =>
        On<SourcePublished<Scoreboard>>((_, action) => new Header(action.Value.Leaders is [var leader, ..] ? leader : "nobody"));

    protected override Header Initial => new("nobody");
}
#endregion

// The snippets of docs/guides/blazor/server-sources.md.
public sealed class ServerSourcesGuideTests
{
    private static IServiceCollection Register(IServiceCollection services)
    {
        #region source-registration
        services.AddDucky(ducky => ducky
            .AddSlice<ScoreboardSlice>()
            .AddSlice<HeaderSlice>()
            .AddStateSource<Scoreboard>());
        services.AddHostedService<ScoreboardRefresher>();
        #endregion
        return services;
    }

    [Fact]
    public async Task StateSource_TwoCircuits_ReceiveTheSamePublishedValue()
    {
        await using var provider = Register(new ServiceCollection()).BuildServiceProvider();
        var source = provider.GetRequiredService<StateSource<Scoreboard>>();
        var published = new Scoreboard(["ada"], DateTimeOffset.UnixEpoch);
        source.Publish(published);
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();

        // Each scope stands for one circuit; each store receives the current value when it initializes.
        foreach (var scope in new[] { first, second })
        {
            var store = scope.ServiceProvider.GetRequiredService<IStore>();
            await store.InitializeAsync(TestContext.Current.CancellationToken);
            store.State.Get<Scoreboard>().ShouldBeSameAs(published);
            store.State.Get<Header>().Leader.ShouldBe("ada");
        }
    }
}
