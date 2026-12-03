namespace BeverageService.Infrastructure.Persistence;

public static class DatabaseIndexNames
{
    public const string OrderTableSessionId = "IX_Orders_TableSessionId";
    public const string OrderIdempotencyKey = "UX_Orders_IdempotencyKey";
    public const string TableNumber = "UX_Tables_Number";
    public const string TablePublicCode = "UX_Tables_PublicCode";
    public const string ActiveTableSessionTableId = "UX_TableSessions_Active_TableId";
}
