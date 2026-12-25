using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Whitehatone.Web.Hubs;

[Authorize(AuthenticationSchemes = "Web")]
public sealed class NotificationHub : Hub;
