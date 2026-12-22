using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class QueuePresentation
{
    private async Task<RecommendationBatch> GetQueueContinuationAsync(PlaybackQueueSnapshot state, CancellationToken token)
    {
        if (Ui.Runtime.Demo || Ui.Runtime.Api.Session?.IsValid() != true || Ui.Identity.User == null) return new([], Exhausted: true);
        var batch = await queueContinuation.FetchAsync(state, Ui.AllowsRecommendation, async (id, cursor, cancellation) =>
        {
            try { return cursor != null ? await Ui.Runtime.Api.GetNextPageAsync(cursor, cancellation) : await Ui.Runtime.Api.GetRelatedTracksAsync(id, cancellation); }
            catch (SoundCloudException error) when (!error.RequiresBrowserVerification && error.StatusCode is 404 or 410)
            { return new([], null); }
        }, token);
        return batch with { Tracks = batch.Tracks.Where(Ui.AllowsRecommendation).ToArray() };
    }
}
