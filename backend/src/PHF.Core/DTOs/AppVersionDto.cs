namespace PHF.Core.DTOs;

public class AppVersionDto
{
    public string LatestVersion { get; set; } = "1.0.4";
    public int VersionCode { get; set; } = 104;
    public string ReleaseNotes { get; set; } = "• Added in-app Password Viewing & Self-Service Password Reset (on Sign-In screen & top header).\n• Added Show/Hide password toggles and clipboard copy for saved credentials.\n• Classified IDEs and development environments as active (Antigravity, VS Code, Android Studio, Emulators).\n• Auto-update dialog foreground focus, infinite SignalR reconnect, and Apple Design System UI.";
    public string DownloadUrl { get; set; } = "https://punyya.org/task/downloads/PunnyaHeartDesk.exe";
    public string FallbackDownloadUrl { get; set; } = "https://punnya-api.onrender.com/downloads/PunnyaHeartDesk.exe";
    public DateTime ReleaseDate { get; set; } = DateTime.UtcNow;
    public bool IsMandatory { get; set; } = false;
}
