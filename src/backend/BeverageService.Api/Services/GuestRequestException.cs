using Microsoft.AspNetCore.Http;

namespace BeverageService.Api.Services;

public sealed class GuestRequestException : Exception
{
    private GuestRequestException(int statusCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
    }

    public int StatusCode { get; }

    public static GuestRequestException BadRequest(string message)
    {
        return new GuestRequestException(StatusCodes.Status400BadRequest, message);
    }

    public static GuestRequestException NotFound(string message)
    {
        return new GuestRequestException(StatusCodes.Status404NotFound, message);
    }

    public static GuestRequestException Conflict(string message)
    {
        return new GuestRequestException(StatusCodes.Status409Conflict, message);
    }
}
