using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PHF.Core.DTOs;
using PHF.Core.Interfaces;

namespace PHF.Api.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public class AppController : ControllerBase
{
    private static long _lastBroadcastTimestampMs = 0;

    public static long LastBroadcastTimestampMs => Volatile.Read(ref _lastBroadcastTimestampMs);

    public static long RecordBroadcastTimestamp()
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Interlocked.Exchange(ref _lastBroadcastTimestampMs, nowMs);
        return nowMs;
    }

    private readonly IConfiguration _config;
    private readonly IRealtimeNotifier _realtimeNotifier;

    public AppController(IConfiguration config, IRealtimeNotifier realtimeNotifier)
    {
        _config = config;
        _realtimeNotifier = realtimeNotifier;
    }

    [AllowAnonymous]
    [HttpGet("version")]
    public IActionResult GetLatestVersion()
    {
        var latest = _config["App:LatestVersion"] ?? "1.0.4";
        var notes = _config["App:ReleaseNotes"] ?? "• Added in-app Password Viewing & Self-Service Password Reset (on Sign-In screen & top header).\n• Added Show/Hide password toggles and clipboard copy for saved credentials.\n• Classified IDEs and development environments as active (Antigravity, VS Code, Android Studio, Emulators).\n• Auto-update dialog foreground focus, infinite SignalR reconnect, and Apple Design System UI.";
        var downloadUrl = _config["App:DownloadUrl"] ?? "https://punyya.org/task/downloads/PunnyaHeartDesk.exe";
        var fallbackUrl = _config["App:FallbackDownloadUrl"] ?? "https://punnya-api.onrender.com/downloads/PunnyaHeartDesk.exe";

        return Ok(new AppVersionDto
        {
            LatestVersion = latest,
            VersionCode = 104,
            ReleaseNotes = notes,
            DownloadUrl = downloadUrl,
            FallbackDownloadUrl = fallbackUrl,
            ReleaseDate = DateTime.UtcNow,
            IsMandatory = false
        });
    }

    [Authorize]
    [HttpPost("broadcast-update")]
    public async Task<IActionResult> BroadcastUpdateNotification(CancellationToken cancellationToken)
    {
        var latest = _config["App:LatestVersion"] ?? "1.0.4";
        var pushedAtMs = RecordBroadcastTimestamp();

        await _realtimeNotifier.BroadcastWorkstationEventAsync(new LiveWorkstationEventDto
        {
            StationId = "BROADCAST",
            EventType = "APP_UPDATE",
            Details = $"A new update (v{latest}) is available with password view & self-reset support. Please update."
        });

        return Ok(new
        {
            message = $"Update broadcast for version {latest} dispatched successfully.",
            latestVersion = latest,
            pushedAtMs = pushedAtMs.ToString()
        });
    }
}
