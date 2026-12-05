namespace BeverageService.Api.Models;

public sealed record CloseSessionResponse(
    Guid SessionId,
    string Status,
    Guid ClosedByEmployeeId,
    DateTimeOffset ClosedAt);
