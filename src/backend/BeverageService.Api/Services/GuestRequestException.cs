using Microsoft.AspNetCore.Http;

namespace BeverageService.Api.Services;

public sealed class GuestRequestException : Exception
{
    private GuestRequestException(
        int statusCode,
        string message,
        IReadOnlyCollection<string>? errors = null)
        : base(message)
    {
        StatusCode = statusCode;
        Errors = errors ?? [];
    }

    public int StatusCode { get; }

    public IReadOnlyCollection<string> Errors { get; }

    public static GuestRequestException BadRequest(
        string message,
        IReadOnlyCollection<string>? errors = null)
    {
        return new GuestRequestException(StatusCodes.Status400BadRequest, message, errors);
    }

    public static GuestRequestException NotFound(string message)
    {
        return new GuestRequestException(StatusCodes.Status404NotFound, message);
    }

    public static GuestRequestException Conflict(string message)
    {
        return new GuestRequestException(StatusCodes.Status409Conflict, message);
    }

    public static GuestRequestException Unauthorized(string message)
    {
        return new GuestRequestException(StatusCodes.Status401Unauthorized, message);
    }
}
