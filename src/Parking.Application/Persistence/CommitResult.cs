namespace Parking.Application.Persistence;

/// <summary>
/// Outcome of a commit. Expected conflicts are values, not exceptions (error-handling.md):
/// a lost optimistic concurrency race (<see cref="CommitStatus.StaleVersion"/>) or a broken
/// uniqueness rule, named by a <see cref="ConstraintKeys"/> value.
/// </summary>
public readonly record struct CommitResult(CommitStatus Status, string? Constraint = null)
{
    public static CommitResult Committed => new(CommitStatus.Committed);

    public static CommitResult StaleVersion => new(CommitStatus.StaleVersion);

    public static CommitResult UniqueViolation(string constraint) => new(CommitStatus.UniqueViolation, constraint);

    public bool IsCommitted => Status == CommitStatus.Committed;
}
