namespace BeverageService.Infrastructure.Persistence;

public sealed class RowLockOptions
{
    public const string SectionName = "Database:RowLocks";

    public int LockTimeoutMilliseconds { get; set; } = 5_000;
}
