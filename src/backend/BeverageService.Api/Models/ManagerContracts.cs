using System.ComponentModel.DataAnnotations;

namespace BeverageService.Api.Models;

public sealed record ManagerInterventionResponse(
    Guid OrderId,
    int TableNumber,
    DateTimeOffset? DeliveredAt,
    Guid? WaiterId,
    string? WaiterDisplayName,
    IReadOnlyCollection<ManagerInterventionItemResponse> Items);

public sealed record ManagerInterventionItemResponse(string Name, int Quantity);

public sealed record ResolveManagerInterventionRequest([Required] string Note);

public sealed record ManagerInterventionActionResponse(
    Guid OrderId,
    string InterventionStatus,
    Guid? ResolvedByManagerId,
    DateTimeOffset? ResolvedAt,
    string? ResolutionNote);
