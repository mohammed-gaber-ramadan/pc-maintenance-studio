namespace PcMaintenanceStudio.Core.Cleanup;

/// <summary>Advice only: none of these steps bypass the cleanup safety checks.</summary>
public static class CleanupAdvice
{
    public static bool IsBlocked(ItemResult item) => item.Outcome is Outcome.Skipped or Outcome.Failed;

    public static bool IsInUse(ItemResult item) =>
        IsBlocked(item) && item.Detail.Contains("In use", StringComparison.OrdinalIgnoreCase);

    public static string For(ItemResult item)
    {
        if (!IsBlocked(item)) return "";
        var reason = item.Detail;
        if (reason.Contains("Already gone", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("Already empty", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("No longer exists", StringComparison.OrdinalIgnoreCase))
            return "Nothing to remove. Scan again to refresh the list.";
        if (IsInUse(item))
            return "Check which app or service is using this file. Save your work, close the app normally, then scan again. If it stays locked, restart Windows and retry before opening apps.";
        if (reason.Contains("Read-only", StringComparison.OrdinalIgnoreCase))
            return "Only if you recognize this disposable file: open its Properties in File Explorer, clear Read-only, then scan again. Otherwise leave it alone.";
        if (reason.Contains("Permission", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("administrator", StringComparison.OrdinalIgnoreCase))
            return "Allow the administrator prompt for protected cleanup categories. If access is still denied, ask the device administrator; do not take ownership of Windows files.";
        if (reason.Contains("Changed", StringComparison.OrdinalIgnoreCase))
            return "Close the app that is updating this file, then scan again and review the new results. Recently used temporary files are kept for 24 hours.";
        if (reason.Contains("link", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("junction", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("System file", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("Protected", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("Outside", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("Shared", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("not accepted", StringComparison.OrdinalIgnoreCase))
            return "Leave this item alone. It is outside the safe cleanup rules; use the owning app or Windows Storage settings instead.";
        return "Scan again to check the current file. If it still fails, restart Windows and retry, or use Windows Settings > System > Storage > Temporary files. Keep files you do not recognize.";
    }
}
