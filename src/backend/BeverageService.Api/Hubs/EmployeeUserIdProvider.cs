using BeverageService.Api.Services;
using Microsoft.AspNetCore.SignalR;

namespace BeverageService.Api.Hubs;

public sealed class EmployeeUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection)
    {
        return connection.User?.TryGetEmployeeId(out var employeeId) == true
            ? employeeId.ToString("D")
            : null;
    }
}
