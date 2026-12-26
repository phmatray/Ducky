using Bunit;
using Ducky.Blazor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace Ducky.Docs.Tests.Blazor;

// The "Reacting to a change" snippet of docs/guides/blazor/render-modes.md.
public sealed class WatchGuideTests : BunitContext
{
    // The 1 s default fails on a saturated runner before the first check runs ("Check count: 0").
    public WatchGuideTests() => DefaultWaitTimeout = TimeSpan.FromSeconds(10);

    // The quick start's generated registration also registers ScanSlice, so DocsJson covers ScanState.
    public sealed record ScanState(long? LatestCompleteId);

    public sealed record ScanCompleted(long Id);

    public sealed class ScanSlice : Slice<ScanState>
    {
        public ScanSlice() => On<ScanCompleted>((_, action) => new ScanState(action.Id));

        public override string Key => "scan";

        protected override ScanState Initial => new(LatestCompleteId: null);
    }

    public interface IRepositoryList
    {
        Task<IReadOnlyList<string>> ReadAsync();
    }

    // Non-normative (#368): a finished scan reads the list again, once, and the page renders the result.
    [Fact]
    public void Watch_ScanCompleted_ReadsListAgainAndRenders()
    {
        var list = new CountingList();
        Services.AddSingleton<IRepositoryList>(list);
        Services.AddDucky(d => d.AddSlice<ScanSlice>());
        var cut = Render<RepositoriesPage>();
        cut.Markup.ShouldBe("0 repositories");

        Services.GetRequiredService<IStore>().Dispatch(new ScanCompleted(1));

        cut.WaitForAssertion(() => cut.Markup.ShouldBe("2 repositories"));
        list.Reads.ShouldBe(1);
    }

    private sealed class RepositoriesPage : DuckyComponent
    {
        #region watch
        private IReadOnlyList<string> _repositories = [];

        [Inject]
        private IRepositoryList List { get; set; } = null!;

        protected override void OnInitialized() =>
            Watch((ScanState scan) => scan.LatestCompleteId, async (_, _) =>
                _repositories = await List.ReadAsync()); // the page renders once the read completes
        #endregion

        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, $"{_repositories.Count} repositories");
    }

    private sealed class CountingList : IRepositoryList
    {
        public int Reads { get; private set; }

        public async Task<IReadOnlyList<string>> ReadAsync()
        {
            await Task.Yield(); // a real read answers later
            Reads++;
            return ["Ducky", "Virgil"];
        }
    }
}
