using System.Security.Principal;
using System.Text;

namespace PcMaintenanceStudio.Core.Cleanup;

public enum RestoreOutcome { Restored, NotInRecycleBin, TargetExists, Failed }

public sealed record RestoreResult(string OriginalPath, RestoreOutcome Outcome, string Detail);

/// <summary>One item in the current user's Recycle Bin on one drive.</summary>
public sealed record RecycledEntry(string OriginalPath, long Size, DateTime DeletedUtc, string InfoFile, string DataPath);

/// <summary>
/// Puts items moved to the Recycle Bin back where they were. Windows keeps each recycled item as a pair in
/// &lt;drive&gt;:\$Recycle.Bin\&lt;your SID&gt;: an $I file recording the original path, size and deletion time,
/// and an $R file or folder holding the data. Restoring moves the $R item back to its original path
/// (never over an existing file) and removes the $I record, exactly what Explorer's Restore does.
/// </summary>
public static class RecycleBinRestore
{
    public static IReadOnlyList<RecycledEntry> FindAll(string originalPath)
    {
        var list = new List<RecycledEntry>();
        var root = Path.GetPathRoot(originalPath);
        var sid = CurrentSid();
        if (string.IsNullOrEmpty(root) || sid == null) return list;
        var bin = Path.Combine(root, "$Recycle.Bin", sid);
        if (!Directory.Exists(bin)) return list;
        IEnumerable<string> infos;
        try { infos = Directory.EnumerateFiles(bin, "$I*").ToList(); }
        catch { return list; }
        foreach (var info in infos)
        {
            var entry = ReadInfo(info);
            if (entry != null && string.Equals(entry.OriginalPath, originalPath, StringComparison.OrdinalIgnoreCase)) list.Add(entry);
        }
        return list.OrderByDescending(e => e.DeletedUtc).ToList();
    }

    /// <summary>Restores the most recent recycled copy of <paramref name="originalPath"/>; optionally only one deleted after a time and of a size.</summary>
    public static RestoreResult Restore(string originalPath, DateTime? deletedAfterUtc = null, long? expectedSize = null, DateTime? deletedBeforeUtc = null)
    {
        if (!PathSafety.TryCanonicalize(originalPath, out var target, out var reason))
            return new RestoreResult(originalPath, RestoreOutcome.Failed, reason);
        var candidates = FindAll(target)
            .Where(e => deletedAfterUtc == null || e.DeletedUtc >= deletedAfterUtc.Value.AddMinutes(-1))
            .Where(e => expectedSize == null || e.Size == expectedSize.Value)
            .Where(e => deletedBeforeUtc == null || e.DeletedUtc <= deletedBeforeUtc.Value.AddMinutes(1))
            .ToList();
        var entry = candidates.FirstOrDefault();
        if (entry == null)
            return new RestoreResult(target, RestoreOutcome.NotInRecycleBin, "Not found in the Recycle Bin; it may have been restored already or the Recycle Bin was emptied.");
        if (Path.Exists(target))
            return new RestoreResult(target, RestoreOutcome.TargetExists, "Something already exists at the original location; nothing was overwritten. Restore it from the Recycle Bin to choose another place.");
        try
        {
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            if (Directory.Exists(entry.DataPath)) Directory.Move(entry.DataPath, target);
            else if (File.Exists(entry.DataPath)) File.Move(entry.DataPath, target);
            else return new RestoreResult(target, RestoreOutcome.Failed, "The Recycle Bin record exists but its data is missing.");
            try { File.Delete(entry.InfoFile); } catch { /* Explorer tidies orphaned records */ }
            return new RestoreResult(target, RestoreOutcome.Restored, "Restored to its original location.");
        }
        catch (UnauthorizedAccessException) { return new RestoreResult(target, RestoreOutcome.Failed, "Permission denied (administrator permission may be needed)."); }
        catch (Exception ex) { return new RestoreResult(target, RestoreOutcome.Failed, ex.Message); }
    }

    /// <summary>Parses an $I record (format 1: Windows Vista–8.1, format 2: Windows 10 and later).</summary>
    public static RecycledEntry? ReadInfo(string infoFile)
    {
        try
        {
            var bytes = File.ReadAllBytes(infoFile);
            if (bytes.Length < 24) return null;
            long version = BitConverter.ToInt64(bytes, 0);
            long size = BitConverter.ToInt64(bytes, 8);
            var deleted = DateTime.FromFileTimeUtc(BitConverter.ToInt64(bytes, 16));
            string path;
            if (version == 2)
            {
                if (bytes.Length < 28) return null;
                int chars = BitConverter.ToInt32(bytes, 24);
                if (chars <= 0 || 28 + chars * 2 > bytes.Length) return null;
                path = Encoding.Unicode.GetString(bytes, 28, chars * 2).TrimEnd('\0');
            }
            else if (version == 1)
            {
                path = Encoding.Unicode.GetString(bytes, 24, Math.Min(520, bytes.Length - 24));
                int nul = path.IndexOf('\0');
                if (nul >= 0) path = path[..nul];
            }
            else return null;
            var name = Path.GetFileName(infoFile);
            var data = Path.Combine(Path.GetDirectoryName(infoFile)!, "$R" + name[2..]);
            return new RecycledEntry(path, size, deleted, infoFile, data);
        }
        catch { return null; }
    }

    private static string? CurrentSid()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return id.User?.Value;
        }
        catch { return null; }
    }
}
