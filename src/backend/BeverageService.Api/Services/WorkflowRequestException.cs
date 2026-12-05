namespace BeverageService.Api.Services;

public sealed class WorkflowRequestException : Exception
{
    private WorkflowRequestException(int statusCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
    }

    public int StatusCode { get; }

    public static WorkflowRequestException BadRequest(string message)
    {
        return new(StatusCodes.Status400BadRequest, message);
    }

    public static WorkflowRequestException Forbidden(string message)
    {
        return new(StatusCodes.Status403Forbidden, message);
    }

    public static WorkflowRequestException NotFound(string message)
    {
        return new(StatusCodes.Status404NotFound, message);
    }

    public static WorkflowRequestException Conflict(string message)
    {
        return new(StatusCodes.Status409Conflict, message);
    }
}
