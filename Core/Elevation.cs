using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
using PcMaintenanceStudio.Core.Apps;
using PcMaintenanceStudio.Core.Cleanup;

namespace PcMaintenanceStudio.Core;

/// <summary>Work handed to a separate elevated copy of the app. The elevated copy revalidates everything itself.</summary>
public sealed class ElevatedJob
{
    public string Kind { get; set; } = "";            // cleanup | leftovers | regimport
    public List<CleanupPart> Cleanups { get; set; } = new();
    public CleanupMethod Method { get; set; }
    public List<LeftoverItem> Leftovers { get; set; } = new();
    public string? BackupFolder { get; set; }
    public bool UseRecycleBin { get; set; } = true;
    public string? ImportFile { get; set; }
    public bool Import32Bit { get; set; }
}

public sealed class CleanupPart
{
    public string CategoryId { get; set; } = "";
    public List<ScannedFile> Files { get; set; } = new();
}

public static class Elevation
{
    public const string Argument = "--elevated-job";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    /// <summary>Runs the job in an elevated copy of this app. Returns null if the user declined the Windows permission prompt.</summary>
    public static async Task<OperationReport?> RunAsync(ElevatedJob job, CancellationToken ct)
    {
        Directory.CreateDirectory(AppPaths.JobsRoot);
        var id = Guid.NewGuid().ToString("N");
        var jobPath = Path.Combine(AppPaths.JobsRoot, id + ".job.json");
        var resultPath = Path.Combine(AppPaths.JobsRoot, id + ".result.json");
        await File.WriteAllTextAsync(jobPath, JsonSerializer.Serialize(job, Json), ct);
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"{Argument} \"{jobPath}\" \"{resultPath}\"",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            Process? p;
            try { p = Process.Start(psi); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return null; }
            if (p == null) return null;
            using (p)
            using (ct.Register(() => { try { File.WriteAllText(jobPath + ".cancel", ""); } catch { } }))
            {
                await p.WaitForExitAsync(CancellationToken.None);
            }
            if (!File.Exists(resultPath))
            {
                var r = new OperationReport();
                r.Notes.Add("The administrator task ended without reporting results.");
                foreach (var f in job.Cleanups.SelectMany(c => c.Files)) r.Add(ItemResult.Fail(f.Path, "Not processed: the administrator task did not finish.", f.Size));
                foreach (var l in job.Leftovers) r.Add(ItemResult.Fail(l.Location, "Not processed: the administrator task did not finish."));
                return r;
            }
            return JsonSerializer.Deserialize<OperationReport>(await File.ReadAllTextAsync(resultPath, CancellationToken.None)) ?? new OperationReport();
        }
        finally
        {
            foreach (var f in new[] { jobPath, resultPath, jobPath + ".cancel" })
                try { File.Delete(f); } catch { }
        }
    }

    /// <summary>Entry point of the elevated copy: read the job, do it with full revalidation, write the result.</summary>
    public static int RunJobFile(string jobPath, string resultPath)
    {
        OperationReport report;
        try
        {
            var job = JsonSerializer.Deserialize<ElevatedJob>(File.ReadAllText(jobPath)) ?? throw new InvalidDataException("Empty job.");
            using var cts = new CancellationTokenSource();
            using var timer = new Timer(_ => { if (File.Exists(jobPath + ".cancel")) cts.Cancel(); }, null, 250, 250);
            report = job.Kind switch
            {
                "cleanup" => RunCleanup(job, cts.Token),
                "leftovers" => LeftoverRemover.Remove(job.Leftovers, job.BackupFolder ?? AppPaths.NewBackupFolder("leftovers"), job.UseRecycleBin, cts.Token),
                "regimport" => RunImport(job),
                _ => throw new InvalidDataException("Unknown job kind."),
            };
        }
        catch (Exception ex)
        {
            report = new OperationReport();
            report.Notes.Add("The administrator task failed: " + ex.Message);
        }
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, Json));
        return 0;
    }

    private static OperationReport RunCleanup(ElevatedJob job, CancellationToken ct)
    {
        // Roots come from this process's own catalog, never from the job file.
        var catalog = CleanupCatalog.Build();
        var report = new OperationReport();
        foreach (var part in job.Cleanups)
        {
            var category = catalog.FirstOrDefault(c => c.Id == part.CategoryId);
            if (category == null) { report.Notes.Add("Unknown cleanup category: " + part.CategoryId); continue; }
            var scan = new CategoryScan(category);
            scan.Files.AddRange(part.Files);
            report.Merge(CleanupExecutor.Clean(scan, job.Method, null, ct));
        }
        return report;
    }

    private static OperationReport RunImport(ElevatedJob job)
    {
        var report = new OperationReport();
        var file = job.ImportFile ?? "";
        if (!PathSafety.TryCanonicalize(file, out var canon, out _) ||
            !PathSafety.IsWithin(canon, AppPaths.BackupsRoot) || !canon.EndsWith(".reg", StringComparison.OrdinalIgnoreCase))
        {
            report.Add(ItemResult.Fail(file, "Only backups made by this app can be restored."));
            return report;
        }
        report.Add(RegistryBackup.TryImport(canon, job.Import32Bit ? RegistryView.Registry32 : RegistryView.Registry64, out var err)
            ? new ItemResult { Location = canon, Outcome = Outcome.Skipped, Detail = "Restored." }
            : ItemResult.Fail(canon, err));
        return report;
    }
}
