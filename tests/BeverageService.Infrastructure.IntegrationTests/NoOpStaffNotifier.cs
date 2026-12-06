using BeverageService.Api.Services;

namespace BeverageService.Infrastructure.IntegrationTests;

internal sealed class NoOpStaffNotifier : IStaffNotifier
{
    public Task NotifyAsync(string type, IEnumerable<Guid?> waiterIds)
    {
        return Task.CompletedTask;
    }
}
