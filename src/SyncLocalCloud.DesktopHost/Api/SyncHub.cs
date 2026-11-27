using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SyncLocalCloud.Infrastructure.Security;

namespace SyncLocalCloud.DesktopHost.Api;

[Authorize]
public sealed class SyncHub : Hub
{
    public static string BuildUserGroup(Guid userId) => $"user:{userId:N}";

    public override async Task OnConnectedAsync()
    {
        var userIdRaw = Context.User?.FindFirstValue(JwtTokenService.ClaimUserId)
                     ?? Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);

        if (Guid.TryParse(userIdRaw, out var userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, BuildUserGroup(userId));
        }

        await base.OnConnectedAsync();
    }
}
