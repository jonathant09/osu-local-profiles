using System.Net;
using OsuLocalProfiles.Clients;
using OsuLocalProfiles.Http;

namespace OsuLocalProfiles.Tests;

/// <summary>FavoriteMetadataWorker: the queue of favourites still missing osu!'s details.</summary>
public sealed class MetadataWorkerTests : IDisposable
{
    private readonly TempDb h = new();

    public void Dispose() => h.Dispose();

    /// <summary>osu!, answering "no such beatmapset" to each request once it is let go, and counting them.</summary>
    private sealed class HeldOsu(TaskCompletionSource started, Task release) : HttpMessageHandler
    {
        public int Requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            started.TrySetResult();
            await release;
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task Stopping_lets_the_request_in_flight_finish_and_asks_osu_nothing_more()
    {
        Favorites.AddMany(h.Db, new FavoriteScope(h.ProfileId, false), [100, 200]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var osu = new HeldOsu(started, release.Task);
        using var stop = new CancellationTokenSource();
        var worker = new FavoriteMetadataWorker(h.Db, new OsuWeb(osu, new RequestGate(0)), new LiveFeed()).Run(stop.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        stop.Cancel();
        // Still waiting on osu!: the app awaits this before it closes the database.
        Assert.False(worker.IsCompleted);
        release.SetResult();
        await worker.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, osu.Requests);
        // The set osu! has no page for is given up on; the other waits for the next start.
        Assert.Equal((1, 1), Favorites.MetadataQueueCounts(h.Db));
    }

    /// <summary>osu!, out of reach until <see cref="Online"/>.</summary>
    private sealed class PatchyOsu : HttpMessageHandler
    {
        public int Requests;
        public volatile bool Online;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            if (!Online) throw new HttpRequestException("no such host");
            var id = request.RequestUri!.Segments[^1];
            var page = FakeOsu.BeatmapsetPage($$"""{"id":{{id}},"title":"t","artist":"a","status":"ranked","video":false,"beatmaps":[]}""");
            return Task.FromResult(FakeOsu.Answer(page));
        }
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 1000 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public async Task Offline_one_request_pauses_the_whole_queue()
    {
        var scope = new FavoriteScope(h.ProfileId, false);
        double now = 1_000_000;
        Favorites.AddMany(h.Db, scope, [100, 200, 300], now);
        var osu = new PatchyOsu();
        using var stop = new CancellationTokenSource();
        var worker = new FavoriteMetadataWorker(h.Db, new OsuWeb(osu, new RequestGate(0)), new LiveFeed(),
            () => Volatile.Read(ref now), TimeSpan.FromMilliseconds(5)).Run(stop.Token);
        async Task Settles(int requests)
        {
            await Until(() => Volatile.Read(ref osu.Requests) >= requests);
            await Task.Delay(150);
            Assert.Equal(requests, Volatile.Read(ref osu.Requests));
        }

        // Three wait, one is asked for, and none is counted as having failed.
        await Settles(1);
        Assert.Equal((3, 0), Favorites.MetadataQueueCounts(h.Db));
        Assert.Equal(0L, Convert.ToInt64(h.Db.Scalar("SELECT SUM(attempts) FROM favorite_metadata_queue")));

        // The pause doubles each time.
        Volatile.Write(ref now, now + FavoriteMetadataWorker.FirstPauseMs);
        await Settles(2);
        Volatile.Write(ref now, now + FavoriteMetadataWorker.FirstPauseMs);
        await Settles(2);
        Volatile.Write(ref now, now + FavoriteMetadataWorker.FirstPauseMs);
        await Settles(3);

        // A favorite added meanwhile asks at once, and with osu! back everything waiting arrives.
        osu.Online = true;
        Volatile.Write(ref now, now + 1);
        Favorites.AddMany(h.Db, scope, [400], now);
        await Until(() => Favorites.MetadataQueueCounts(h.Db) == (0, 0));
        Assert.Equal(7, osu.Requests);

        stop.Cancel();
        await worker.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
