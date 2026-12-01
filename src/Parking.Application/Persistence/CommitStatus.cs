namespace Parking.Application.Persistence;

public enum CommitStatus
{
    Committed,
    StaleVersion,
    UniqueViolation,
}
