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

public sealed record ManagerTableAssignmentRequest(
    Guid WaiterId,
    IReadOnlyCollection<Guid>? TableIds);

public sealed record ManagerTableAssignmentResponse(
    Guid TableId,
    int Number,
    Guid AssignedWaiterId,
    string AssignedWaiterDisplayName,
    int TransferredOrderCount);

public sealed record ManagerScheduleLockResponse(
    Guid ScheduleLockId,
    DateTimeOffset LockedAt,
    Guid LockedByManagerId);

public sealed record ManagerTablesResponse(
    ManagerLastScheduleLockResponse? LastScheduleLock,
    IReadOnlyCollection<ManagerTableResponse> Tables);

public sealed record ManagerLastScheduleLockResponse(
    DateTimeOffset LockedAt,
    string? LockedByDisplayName);

public sealed record ManagerTableResponse(
    Guid TableId,
    int Number,
    Guid? AssignedWaiterId,
    string? AssignedWaiterDisplayName,
    Guid? ActiveSessionId,
    DateTimeOffset? SessionOpenedAt,
    int UndeliveredOrderCount,
    int PendingInterventionCount);

public sealed record ManagerWaiterResponse(
    Guid Id,
    string DisplayName,
    int AssignedTableCount,
    IReadOnlyCollection<int> AssignedTableNumbers);

public sealed record ManagerOrderResponse(
    Guid OrderId,
    int TableNumber,
    string Status,
    string? DeliveryOutcome,
    string InterventionStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset? TakenAt,
    Guid? WaiterId,
    string? WaiterDisplayName,
    IReadOnlyCollection<ManagerInterventionItemResponse> Items);
