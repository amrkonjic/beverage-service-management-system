using System.ComponentModel.DataAnnotations;

namespace BeverageService.Api.Models;

public sealed record WaiterOrdersResponse(
    IReadOnlyCollection<WaiterOrderResponse> Incoming,
    IReadOnlyCollection<WaiterOrderResponse> InProgress);

public sealed record WaiterOrderResponse(
    Guid OrderId,
    int TableNumber,
    DateTimeOffset CreatedAt,
    DateTimeOffset? TakenAt,
    string Status,
    IReadOnlyCollection<WaiterOrderItemResponse> Items);

public sealed record WaiterOrderItemResponse(string Name, int Quantity);

public sealed record WaiterTableResponse(
    Guid TableId,
    int Number,
    Guid? ActiveSessionId,
    DateTimeOffset? SessionOpenedAt,
    int UndeliveredOrderCount,
    int PendingInterventionCount);

public sealed record WaiterOrderActionResponse(
    Guid OrderId,
    string Status,
    Guid? TakenByEmployeeId,
    DateTimeOffset? TakenAt,
    string? Outcome);

public sealed record DeliverWaiterOrderRequest([Required] string Outcome);
