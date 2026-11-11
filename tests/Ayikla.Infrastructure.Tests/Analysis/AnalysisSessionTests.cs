using Ayikla.Core.Analysis;
using Ayikla.Core.Files;
using Ayikla.Infrastructure.Analysis;

namespace Ayikla.Infrastructure.Tests.Analysis;

public class AnalysisSessionTests
{
    private static readonly IReadOnlyList<PhotoItem> Items = [new PhotoItem(@"C:\a\IMG_1.CR2", null)];

    [Fact]
    public async Task Second_run_after_completion_runs()
    {
        // Bir oturumda ikinci klasör: önceki analiz bitmişti, yenisi sessizce başlamamazlık etmemeli.
        var pipeline = new FakePipeline();
        var session = new AnalysisSession(pipeline);

        Assert.Equal(AnalysisRunOutcome.Completed, await session.RunAsync(Items, _ => { }));
        Assert.Equal(AnalysisRunOutcome.Completed, await session.RunAsync(Items, _ => { }));
        Assert.Equal(2, pipeline.Runs);
        Assert.False(session.IsRunning);
    }

    [Fact]
    public async Task Run_after_stop_runs()
    {
        var pipeline = new FakePipeline { BlockUntilCancelled = true };
        var session = new AnalysisSession(pipeline);

        var first = session.RunAsync(Items, _ => { });
        await pipeline.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        session.Stop();
        Assert.Equal(AnalysisRunOutcome.Cancelled, await first);

        pipeline.BlockUntilCancelled = false;
        Assert.Equal(AnalysisRunOutcome.Completed, await session.RunAsync(Items, _ => { }));
    }

    [Fact]
    public async Task New_run_cancels_previous()
    {
        var pipeline = new FakePipeline { BlockUntilCancelled = true };
        var session = new AnalysisSession(pipeline);

        var first = session.RunAsync(Items, _ => { });
        await pipeline.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        pipeline.BlockUntilCancelled = false;
        var second = session.RunAsync(Items, _ => { });

        Assert.Equal(AnalysisRunOutcome.Superseded, await first);
        Assert.Equal(AnalysisRunOutcome.Completed, await second);
    }

    [Fact]
    public async Task Stop_without_run_does_nothing()
    {
        var session = new AnalysisSession(new FakePipeline());

        session.Stop();

        Assert.Equal(AnalysisRunOutcome.Completed, await session.RunAsync(Items, _ => { }));
    }

    private sealed class FakePipeline : IAnalysisPipeline
    {
        public int Runs { get; private set; }

        public bool BlockUntilCancelled { get; set; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch, CancellationToken ct)
        {
            Runs++;
            var block = BlockUntilCancelled;
            Started.TrySetResult();
            if (block)
            {
                await Task.Delay(Timeout.Infinite, ct);
            }

            onBatch(new AnalysisBatch([], new AnalysisProgress(items.Count, items.Count, 0, 0, null), IsFinal: true));
        }
    }
}
