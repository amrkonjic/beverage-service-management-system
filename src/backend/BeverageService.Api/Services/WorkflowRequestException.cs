namespace BeverageService.Api.Services;

public sealed class WorkflowRequestException : Exception
{
    private WorkflowRequestException(
        int statusCode,
        string message,
        IReadOnlyDictionary<string, object?>? extensions = null)
        : base(message)
    {
        StatusCode = statusCode;
        Extensions = extensions ?? new Dictionary<string, object?>();
    }

    public int StatusCode { get; }

    public IReadOnlyDictionary<string, object?> Extensions { get; }

    public static WorkflowRequestException BadRequest(
        string message,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        return new(StatusCodes.Status400BadRequest, message, extensions);
    }

    public static WorkflowRequestException Forbidden(
        string message,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        return new(StatusCodes.Status403Forbidden, message, extensions);
    }

    public static WorkflowRequestException NotFound(
        string message,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        return new(StatusCodes.Status404NotFound, message, extensions);
    }

    public static WorkflowRequestException Conflict(
        string message,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        return new(StatusCodes.Status409Conflict, message, extensions);
    }
}
