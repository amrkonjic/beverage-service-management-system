namespace BeverageService.Api.Services;

public sealed class WaiterRequestException : Exception
{
    private WaiterRequestException(int statusCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
    }

    public int StatusCode { get; }

    public static WaiterRequestException BadRequest(string message)
    {
        return new(StatusCodes.Status400BadRequest, message);
    }

    public static WaiterRequestException Forbidden(string message)
    {
        return new(StatusCodes.Status403Forbidden, message);
    }

    public static WaiterRequestException NotFound(string message)
    {
        return new(StatusCodes.Status404NotFound, message);
    }

    public static WaiterRequestException Conflict(string message)
    {
        return new(StatusCodes.Status409Conflict, message);
    }
}
