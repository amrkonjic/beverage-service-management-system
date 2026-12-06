using BeverageService.Api.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace BeverageService.Api.Services;

public sealed class StaffNotifier(
    IHubContext<StaffHub> hubContext,
    ILogger<StaffNotifier> logger) : IStaffNotifier
{
    private const string ChangedEvent = "changed";

    public async Task NotifyAsync(string type, IEnumerable<Guid?> waiterIds)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(waiterIds);

        var message = new { type };
        await SendSafelyAsync(
            () => hubContext.Clients.Group(StaffHub.ManagersGroup)
                .SendAsync(ChangedEvent, message),
            type,
            recipient: StaffHub.ManagersGroup);

        var uniqueWaiterIds = waiterIds
            .Where(waiterId => waiterId.HasValue && waiterId.Value != Guid.Empty)
            .Select(waiterId => waiterId!.Value)
            .Distinct();

        foreach (var waiterId in uniqueWaiterIds)
        {
            var userId = waiterId.ToString("D");
            await SendSafelyAsync(
                () => hubContext.Clients.User(userId).SendAsync(ChangedEvent, message),
                type,
                recipient: userId);
        }
    }

    private async Task SendSafelyAsync(
        Func<Task> send,
        string type,
        string recipient)
    {
        try
        {
            await send();
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Could not send staff notification {NotificationType} to {Recipient}.",
                type,
                recipient);
        }
    }
}
