namespace Whitehatone.Web.Models;

public record WebActivity(DateTimeOffset Time, string Action, string Browser, string Platform, string Address);

public sealed class ActivityHistory
{
    private readonly Queue<(string UserId, WebActivity Entry)> recent = new();

    public void Record(string userId, string action, HttpContext context)
    {
        var agent = context.Request.Headers.UserAgent.ToString();
        var browser = agent.Contains("Edg/") ? "Edge" : agent.Contains("Firefox/") ? "Firefox"
            : agent.Contains("Chrome/") ? "Chrome" : agent.Contains("Safari/") ? "Safari" : "Other";
        var platform = agent.Contains("Android") ? "Android" : agent.Contains("Windows") ? "Windows"
            : agent.Contains("iPhone") || agent.Contains("iPad") ? "iOS" : agent.Contains("Macintosh")
            ? "macOS" : agent.Contains("Linux") ? "Linux" : "Unknown";
        var ip = context.Connection.RemoteIpAddress;
        if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
        var entry = new WebActivity(DateTimeOffset.UtcNow, action, browser, platform, ip?.ToString() ?? "Unknown");
        lock (recent)
        {
            recent.Enqueue((userId, entry));
            if (recent.Count > 2000) recent.Dequeue();
        }
    }

    public WebActivity[] For(string userId, int limit = 100)
    {
        lock (recent)
            return recent.Where(x => x.UserId == userId).Reverse().Take(limit).Select(x => x.Entry).ToArray();
    }
}
