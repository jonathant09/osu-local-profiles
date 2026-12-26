using OsuLocalProfiles.Clients;
using OsuLocalProfiles.Db;
using OsuLocalProfiles.Http;

namespace OsuLocalProfiles;

/// <summary>Drains the durable favorite metadata queue, one beatmapset at a time through osu!'s request gate.</summary>
/// <remarks>
/// Offline, the whole queue waits rather than each job failing in turn: one request, then a pause that
/// doubles up to an hour. A favorite added meanwhile ends the pause early, since it may mean osu! is
/// back. The page hears only of details that arrived.
/// </remarks>
internal sealed class FavoriteMetadataWorker(Database db, OsuWeb osu, LiveFeed events, Func<double>? clock = null, TimeSpan? poll = null)
{
    internal const double FirstPauseMs = 30_000;
    internal const double MaxPauseMs = 60 * 60_000;

    private readonly Func<double> clock = clock ?? (() => Js.Now());
    private readonly TimeSpan poll = poll ?? TimeSpan.FromSeconds(2);
    private double pausedAt;
    private double pauseMs;

    /// <summary>Whether osu! was out of reach too recently to ask again. A clock set back ends the pause.</summary>
    private bool Paused() => clock() - pausedAt is >= 0 and var since && since < pauseMs && !Favorites.MetadataQueuedSince(db, pausedAt);

    public async Task Run(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var id = Paused() ? null : Favorites.ClaimMetadata(db, clock());
                if (id is null)
                {
                    await Task.Delay(poll, stop);
                    continue;
                }

                try
                {
                    if (!Favorites.IsFavoritedAnywhere(db, id.Value))
                    {
                        Favorites.CompleteMetadata(db, id.Value);
                        continue;
                    }
                    if (Favorites.NeedsMetadata(db, id.Value))
                    {
                        var details = await osu.FetchBeatmapset(id.Value);
                        pauseMs = 0;
                        Favorites.SaveDetails(db, details);
                    }
                    Favorites.CompleteMetadata(db, id.Value);
                }
                catch (Exception e) when (e is OsuUnreachable or SlowDown)
                {
                    Favorites.ReleaseMetadata(db, id.Value);
                    pausedAt = clock();
                    pauseMs = Math.Min(MaxPauseMs, Math.Max(FirstPauseMs, pauseMs * 2));
                    continue;
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    // Leave the claimed row in place; startup resets processing jobs to pending.
                    return;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    // osu! answered, if not with what was wanted: it can be reached.
                    pauseMs = 0;
                    Favorites.RetryMetadata(db, id.Value, e.Message, permanent: e is NoSuchBeatmapset, now: clock());
                    continue;
                }

                var counts = Favorites.MetadataQueueCounts(db);
                events.Broadcast("favorite-metadata", new { beatmapsetId = id.Value, pending = counts.Pending, failed = counts.Failed });
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }
}
