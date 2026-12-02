using Parking.Application.Lifecycle;
using Parking.Application.Messaging;

namespace Parking.Application.DomainProjection;

/// <summary>
/// Inbox retention (F3-DOMAIN item 7; F4-LIFE), part of the lifecycle: off with it (J1). A consumer
/// group recreated from the start replays everything the stream still holds, so a row is deleted only
/// when every copy it was recorded from is older, by a margin, than the oldest entry left; the margin
/// covers a reconciler round that publishes a copy as the row is judged. Ages and the clock play no
/// part: positions are compared with positions. With an empty stream nothing is deleted.
/// </summary>
public sealed class InboxRetention(IInboxRetention inbox, IDomainStreamHistory stream, LifecycleSettings settings)
{
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        if (!settings.Enabled || await stream.OldestEntryMsAsync(cancellationToken) is not { } oldest)
        {
            return 0;
        }

        var before = oldest - (long)settings.InboxMargin.TotalMilliseconds;
        var total = 0;
        int deleted;
        do
        {
            deleted = await inbox.DeleteSettledAsync(before, settings.BatchSize, cancellationToken);
            total += deleted;
        }
        while (deleted > 0);

        return total;
    }
}
