using System.ComponentModel.DataAnnotations;

namespace BeverageService.Api.Models;

public sealed record GuestAccessRequest([Required] string TableCode);

public sealed record GuestTokenResponse(string AccessToken, DateTimeOffset ExpiresAt);

public sealed record GuestAccessResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    int TableNumber);

public sealed record MenuDrinkResponse(Guid Id, string Name, decimal UnitPrice);

public sealed record GuestOrderRequest(IReadOnlyCollection<GuestOrderItemRequest>? Items);

public sealed record GuestOrderItemRequest(Guid DrinkId, int Quantity);

public sealed record GuestOrderItemResponse(
    Guid DrinkId,
    string DrinkName,
    decimal UnitPrice,
    int Quantity);

public sealed record GuestOrderResponse(
    Guid OrderId,
    Guid TableSessionId,
    string Status,
    IReadOnlyCollection<GuestOrderItemResponse> Items,
    string? SessionToken,
    DateTimeOffset? SessionTokenExpiresAt);
