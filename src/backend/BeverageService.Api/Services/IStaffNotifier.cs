namespace BeverageService.Api.Services;

public interface IStaffNotifier
{
    Task NotifyAsync(string type, IEnumerable<Guid?> waiterIds);
}

public static class StaffNotifierExtensions
{
    public static async Task NotifySafelyAsync(
        this IStaffNotifier notifier,
        ILogger logger,
        string type,
        IEnumerable<Guid?> waiterIds)
    {
        try
        {
            await notifier.NotifyAsync(type, waiterIds);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Could not send staff notification {NotificationType}.",
                type);
        }
    }
}
