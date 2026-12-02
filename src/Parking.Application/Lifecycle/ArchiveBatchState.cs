namespace Parking.Application.Lifecycle;

public enum ArchiveBatchState
{
    Exported,
    Verified,
    Marked,

    /// <summary>The file did not match; nothing in it was marked from it.</summary>
    Failed,
}
