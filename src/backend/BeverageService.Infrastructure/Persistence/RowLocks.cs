using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BeverageService.Infrastructure.Persistence;

public sealed class RowLocks(
    BsmsDbContext dbContext,
    IOptions<RowLockOptions> options)
{
    public async Task<IDbContextTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken)
    {
        var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var timeout = $"{options.Value.LockTimeoutMilliseconds}ms";
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT set_config('lock_timeout', {timeout}, true)",
                cancellationToken);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public Task LockTablesForUpdateAsync(
        IEnumerable<Guid> tableIds,
        CancellationToken cancellationToken)
    {
        var orderedTableIds = tableIds.Distinct().Order().ToArray();
        return LockRowsAsync(
            """
            SELECT "Id"
            FROM "Tables"
            WHERE "Id" = ANY (@tableIds)
            ORDER BY "Id"
            FOR UPDATE
            """,
            cancellationToken,
            new NpgsqlParameter<Guid[]>("tableIds", orderedTableIds));
    }

    public Task LockTableForShareAsync(
        Guid tableId,
        CancellationToken cancellationToken)
    {
        return LockRowsAsync(
            """
            SELECT "Id"
            FROM "Tables"
            WHERE "Id" = @id
            FOR SHARE
            """,
            cancellationToken,
            new NpgsqlParameter<Guid>("id", tableId));
    }

    public Task LockSessionForUpdateAsync(
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        return LockRowsAsync(
            """
            SELECT "Id"
            FROM "TableSessions"
            WHERE "Id" = @id
            FOR UPDATE
            """,
            cancellationToken,
            new NpgsqlParameter<Guid>("id", sessionId));
    }

    public Task LockSessionForShareAsync(
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        return LockRowsAsync(
            """
            SELECT "Id"
            FROM "TableSessions"
            WHERE "Id" = @id
            FOR SHARE
            """,
            cancellationToken,
            new NpgsqlParameter<Guid>("id", sessionId));
    }

    public static bool IsLockTimeout(Exception exception)
    {
        return exception is PostgresException
        {
            SqlState: PostgresErrorCodes.LockNotAvailable
        };
    }

    private async Task LockRowsAsync(
        string commandText,
        CancellationToken cancellationToken,
        params object[] parameters)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        command.Transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException(
                "Row locks must be acquired inside an explicit database transaction.");
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(parameter);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
        }
    }
}
