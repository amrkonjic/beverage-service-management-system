using BeverageService.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace BeverageService.Api.Hubs;

[Authorize(Policy = EmployeeTokenService.StaffAuthorizationPolicy)]
public sealed class StaffHub : Hub
{
    public const string ManagersGroup = "managers";

    public override async Task OnConnectedAsync()
    {
        if (Context.User?.IsInRole(EmployeeRoles.Manager) == true)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, ManagersGroup);
        }

        await base.OnConnectedAsync();
    }
}
