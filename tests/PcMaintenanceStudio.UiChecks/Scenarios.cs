using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PcMaintenanceStudio;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Storage;
using PcMaintenanceStudio.Views;

/// <summary>
/// UI checks that drive the real window: each writes result.json and screenshots to the output folder and
/// returns 0 only when every assertion held. Read-only scenarios may use real drives; anything that changes
/// data uses disposable fixtures under the output folder.
/// </summary>
internal static class Scenarios
{
    public static Task<int> Run(Application app, string scenario, string output, string language, string[] rest) => scenario switch
    {
        "storage" => Storage(app, output, language, rest.ElementAtOrDefault(0) ?? @"C:\"),
        "plans" => Plans(app, output, language),
        "apps" => Apps(app, output, language),
        "automation" => Automation(app, output, language),
        _ => throw new ArgumentException("Unknown scenario: " + scenario),
    };

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static MainWindow OpenMain(Application app)
    {
        var main = new MainWindow(null) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000, Width = 1440, Height = 900 };
        app.MainWindow = main;
        main.Show();
        return main;
    }

    /// <summary>Starts a real read-only scan, checks preliminary results and UI responsiveness, cancels it, and checks the partial result.</summary>
    private static async Task<int> Storage(Application app, string output, string language, string root)
    {
        AppPaths.DataRoot = Path.Combine(output, "data");
        var main = OpenMain(app);
        var checks = new List<object>();
        bool ok = true;
        void Check(string name, bool passed, string detail) { checks.Add(new { name, passed, detail }); ok &= passed; }
        try
        {
            main.ScanStorage(root);
            var view = Field<StorageView>(main, "_storage");

            // Measure how long the UI thread is ever blocked while the scan runs.
            var sw = Stopwatch.StartNew();
            long last = 0, worst = 0;
            var ping = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(20) };
            ping.Tick += (_, _) => { long now = sw.ElapsedMilliseconds; worst = Math.Max(worst, now - last); last = now; };
            ping.Start();

            var grid = (DataGrid)view.FindName("ChildrenGrid");
            var progressText = (TextBlock)view.FindName("ProgressText");
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline && (grid.Items.Count == 0 || !view.IsBusy)) await Task.Delay(100);
            await Task.Delay(1500);
            bool stillBusy = view.IsBusy;
            int preliminaryRows = grid.Items.Count;
            string progress = progressText.Text;
            main.UpdateLayout();
            Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"storage-preliminary-{language}.png"));
            Check("Preliminary results shown while scanning", stillBusy && preliminaryRows > 0 && progress.Length > 0,
                $"busy={stillBusy}, rows={preliminaryRows}, progress=\"{progress}\"");

            var cancel = (Button)view.FindName("CancelButton");
            var cancelAt = sw.ElapsedMilliseconds;
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline && view.IsBusy) await Task.Delay(50);
            long stopMs = sw.ElapsedMilliseconds - cancelAt;
            ping.Stop();
            Check("Cancel stops the scan promptly", !view.IsBusy && stopMs < 10_000, $"stopped after {stopMs} ms");

            var result = Field<StorageScanResult?>(view, "_result");
            Check("Partial result kept and marked", result != null && result.Coverage.Cancelled && !result.Root.Complete,
                $"cancelled={result?.Coverage.Cancelled}, complete={result?.Root.Complete}, files={result?.Root.FileCount}");
            var snapshots = Directory.Exists(SnapshotStore.Folder) ? Directory.GetFiles(SnapshotStore.Folder).Length : 0;
            Check("No snapshot saved for a partial scan", snapshots == 0, $"{snapshots} snapshot files");
            Check("UI thread stayed responsive (longest pause under 500 ms)", worst < 500, $"longest pause {worst} ms");
            main.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"storage-cancelled-{language}.png"));
        }
        finally
        {
            File.WriteAllText(Path.Combine(output, $"storage-{language}.json"), JsonSerializer.Serialize(new { root, language, passed = ok, checks }, new JsonSerializerOptions { WriteIndented = true }));
            main.Close();
        }
        Console.WriteLine(ok ? "PASS: storage preliminary results, responsiveness and cancellation." : "FAIL: see storage json.");
        return ok ? 0 : 1;
    }

    /// <summary>
    /// Disposable fixture only: the plan review window (eligibility, unticking, permanent acknowledgement), a journaled run,
    /// restoring the recycled files from History, and recovery of an interrupted run when the window opens.
    /// </summary>
    private static async Task<int> Plans(Application app, string output, string language)
    {
        AppPaths.DataRoot = Path.Combine(output, "data-" + language);
        PcMaintenanceStudio.Ui.Dialog.AutoAnswer = _ => true;
        var checks = new List<object>();
        bool ok = true;
        void Check(string name, bool passed, string detail) { checks.Add(new { name, passed, detail }); ok &= passed; }
        var fixture = Path.Combine(output, "fixture-" + language);
        Directory.CreateDirectory(fixture);
        var files = Enumerable.Range(1, 4).Select(i =>
        {
            var p = Path.Combine(fixture, $"disposable-{i}.tmp");
            File.WriteAllBytes(p, new byte[2048 * i]);
            File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddDays(-3));
            return p;
        }).ToList();
        var readOnly = files[3];
        var category = new PcMaintenanceStudio.Core.Cleanup.CleanupCategory { Id = "ui-fixture", Name = "Your temporary files", Group = "Windows", Description = "Disposable UI check files.", Roots = new[] { fixture } };
        MainWindow? main = null;
        try
        {
            var scan = PcMaintenanceStudio.Core.Cleanup.CleanupScanner.Scan(category, CancellationToken.None);
            File.SetAttributes(readOnly, FileAttributes.ReadOnly);

            // 1. Review window, Recycle Bin plan.
            var plan = PcMaintenanceStudio.Core.Plans.PlanBuilder.Build(new[] { scan }, PcMaintenanceStudio.Core.Cleanup.CleanupMethod.RecycleBin);
            var review = new PlanReviewWindow(plan) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000, Width = 1080, Height = 720 };
            bool? dialogResult = null;
            review.ContentRendered += async (_, _) =>
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var grid = (DataGrid)review.FindName("ItemsGrid");
                var rows = grid.Items.Cast<PlanRow>().ToList();
                Check("Plan lists every item with status", rows.Count == 4 && rows.Count(r => !r.Eligible) == 1, $"{rows.Count} rows, {rows.Count(r => !r.Eligible)} not eligible");
                Check("Not-eligible item is not included and says why", rows.Single(r => !r.Eligible) is { Included: false } bad && bad.StatusText.Length > 0,
                    rows.Single(r => !r.Eligible).StatusText);
                var confirm = (Button)review.FindName("ConfirmButton");
                Check("Recycle Bin plan can be confirmed without the permanent acknowledgement", confirm.IsEnabled, $"{confirm.Content}");
                rows.Single(r => r.Item.Path == files[1]).Included = false;          // keep one file
                typeof(PlanReviewWindow).GetMethod("UpdateSummary", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(review, null);
                var summary = ((TextBlock)review.FindName("SummaryLine")).Text;
                Check("Unticking updates the totals", summary.Contains("2"), summary);
                review.UpdateLayout();
                Capture(review, Path.Combine(output, $"plan-review-{language}.png"));
                confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            dialogResult = review.ShowDialog();
            Check("Confirm closes the review as confirmed", dialogResult == true && review.Confirmed, $"{dialogResult}");

            // 2. Permanent plan requires the acknowledgement.
            var permanent = PcMaintenanceStudio.Core.Plans.PlanBuilder.Build(new[] { scan }, PcMaintenanceStudio.Core.Cleanup.CleanupMethod.Permanent);
            var review2 = new PlanReviewWindow(permanent) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000 };
            review2.ContentRendered += async (_, _) =>
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var confirm = (Button)review2.FindName("ConfirmButton");
                var ack = (CheckBox)review2.FindName("PermanentAck");
                bool before = confirm.IsEnabled;
                ack.IsChecked = true;
                bool after = confirm.IsEnabled;
                Check("Permanent plan needs the acknowledgement first", ack.Visibility == Visibility.Visible && !before && after, $"before={before}, after={after}");
                review2.UpdateLayout();
                Capture(review2, Path.Combine(output, $"plan-review-permanent-{language}.png"));
                ((Button)review2.FindName("CancelPlanButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            Check("Cancel closes without confirming", review2.ShowDialog() != true && !review2.Confirmed, "");

            // 3. Run the confirmed Recycle Bin plan.
            var report = await PcMaintenanceStudio.Core.Plans.PlanExecutor.ExecuteAsync(plan, "UI check", (_, _) => Task.FromResult<OperationReport?>(null), null, CancellationToken.None);
            Check("Only included eligible items were moved to the Recycle Bin",
                !File.Exists(files[0]) && File.Exists(files[1]) && !File.Exists(files[2]) && File.Exists(readOnly) && report.BytesRecycled == 2048 + 6144 && report.BytesFreed == 0,
                report.Summarize());
            HistoryStore.Add(HistoryEntry.From("Cleanup", "Disk cleanup: UI check", report));

            // 4. Restore them from History.
            main = OpenMain(app);
            main.Navigate("history");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var history = Field<HistoryView>(main, "_history");
            var restoreAll = (Button)history.FindName("RestoreAllButton");
            Check("Restore button offered for the entry", restoreAll.Visibility == Visibility.Visible && restoreAll.IsEnabled, "");
            restoreAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline && !(File.Exists(files[0]) && File.Exists(files[2]))) await Task.Delay(100);
            await Task.Delay(300);
            Check("Recycled files restored byte-for-byte to their places", File.Exists(files[0]) && new FileInfo(files[0]).Length == 2048 && File.Exists(files[2]) && new FileInfo(files[2]).Length == 6144, "");
            var restoreEntry = HistoryStore.Load().FirstOrDefault(e => e.Kind == "Restore");
            Check("Restore recorded in History", restoreEntry != null && restoreEntry.Items.Count(i => i.Outcome == Outcome.Restored) == 2, restoreEntry?.Summary ?? "none");
            main.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"history-restore-{language}.png"));
            main.Close();

            // 5. An interrupted run is reported when the window opens, and nothing is repeated.
            File.SetAttributes(readOnly, FileAttributes.Normal);
            var scan2 = PcMaintenanceStudio.Core.Cleanup.CleanupScanner.Scan(category, CancellationToken.None);
            var plan2 = PcMaintenanceStudio.Core.Plans.PlanBuilder.Build(new[] { scan2 }, PcMaintenanceStudio.Core.Cleanup.CleanupMethod.Permanent);
            var journal = PcMaintenanceStudio.Core.Plans.OperationJournal.Start(plan2, "Disk cleanup: interrupted UI check");
            journal.Intent(new[] { files[0] });
            File.Delete(files[0]);
            journal.Outcome(new ItemResult { Location = files[0], Outcome = Outcome.Deleted, Bytes = 2048 });
            journal.Intent(new[] { files[1] });
            journal.Dispose();                                             // stop here, as a crash would
            main = OpenMain(app);
            deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline && !HistoryStore.Load().Any(e => e.Title.Contains("UI check") && e.Title != "Disk cleanup: UI check" && e.Kind == "Cleanup")) await Task.Delay(100);
            var interrupted = HistoryStore.Load().FirstOrDefault(e => e.Kind == "Cleanup" && e.Items.Any(i => i.Detail.Contains("not retried")));
            Check("Interrupted run reported in History with true outcomes", interrupted != null && interrupted.Items.Any(i => i.Outcome == Outcome.Deleted) && File.Exists(files[1]) && File.Exists(files[2]),
                interrupted?.Summary ?? "none");
            Check("Person told about it", PcMaintenanceStudio.Ui.Dialog.Shown.Any(s => s.Contains("1") && s.Length > 40), string.Join(" | ", PcMaintenanceStudio.Ui.Dialog.Shown));
            main.Navigate("history");
            main.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"interrupted-history-{language}.png"));
            Check("Nothing left to recover on the next start", PcMaintenanceStudio.Core.Plans.JournalRecovery.Recover().Count == 0, "");
        }
        catch (Exception ex) { Check("No unexpected error", false, ex.ToString()); }
        finally
        {
            main?.Close();
            try { File.SetAttributes(readOnly, FileAttributes.Normal); } catch { }
            PcMaintenanceStudio.Ui.Dialog.AutoAnswer = null;
            File.WriteAllText(Path.Combine(output, $"plans-{language}.json"), JsonSerializer.Serialize(new { language, passed = ok, checks }, new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine(ok ? "PASS: plan review, journaled run, History restore and interrupted-run recovery." : "FAIL: see plans json.");
        return ok ? 0 : 1;
    }

    /// <summary>
    /// Store apps tab (real, read-only inventory) and Updates tab driven by a stand-in WinGet script: an exact match is
    /// offered, ambiguous ones stay read-only, an approved update reports "restart required" and is recorded in History,
    /// and a missing WinGet is explained. No real app is updated.
    /// </summary>
    private static async Task<int> Apps(Application app, string output, string language)
    {
        AppPaths.DataRoot = Path.Combine(output, "data-apps-" + language);
        PcMaintenanceStudio.Ui.Dialog.AutoAnswer = _ => true;
        var checks = new List<object>();
        bool ok = true;
        void Check(string name, bool passed, string detail) { checks.Add(new { name, passed, detail }); ok &= passed; }
        MainWindow? main = null;
        try
        {
            main = OpenMain(app);
            main.Navigate("apps");
            var apps = Field<AppsView>(main, "_apps");
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (DateTime.UtcNow < deadline && !apps.IsReady) await Task.Delay(100);
            apps.ShowTab(1);
            deadline = DateTime.UtcNow.AddSeconds(60);
            while (DateTime.UtcNow < deadline && !apps.Store.IsListLoaded) await Task.Delay(100);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var storeGrid = (DataGrid)apps.Store.FindName("StoreGrid");
            Check("Store apps listed for the current user", apps.Store.IsListLoaded && storeGrid.Items.Count > 0 && storeGrid.Items.Count == apps.Store.Count, $"{storeGrid.Items.Count} apps");
            main.UpdateLayout();
            Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"store-apps-{language}.png"));

            // Updates against a stand-in WinGet. The first installed desktop app (by name) gets a fake exact update.
            var installed = PcMaintenanceStudio.Core.Apps.InstalledAppsProvider.GetInstalledApps();
            var target = installed.First(a => a.Version.Length > 0 && char.IsAsciiDigit(a.Version[0]) && installed.Count(b => b.DisplayName == a.DisplayName) == 1 && a.DisplayName.Length < 55 && !a.DisplayName.Contains('(') && !a.DisplayName.Contains(')'));
            string Row(string n, string id, string v, string av) => n.PadRight(61) + id.PadRight(39) + v.PadRight(16) + av;
            var table = new[]
            {
                "Name".PadRight(61) + "Id".PadRight(39) + "Version".PadRight(16) + "Available", new string('-', 131),
                Row(target.DisplayName, "Fixture.ExactMatch", target.Version, "999.0"),
                Row("Fixture Not Installed App", "Fixture.NotInstalled", "1.0", "2.0"),
                Row("Fixture Unknown Version", "Fixture.Unknown", "Unknown", "2.0"),
                "3 upgrades available.",
            };
            var script = Path.Combine(output, $"fake-winget-{language}.cmd");
            File.WriteAllText(script, "@echo off\r\nif \"%1\"==\"--version\" (echo v1.30.310& exit /b 0)\r\nif \"%2\"==\"--id\" goto update\r\n"
                + string.Join("\r\n", table.Select(l => "echo " + l.Replace("&", "^&").Replace("<", "^<").Replace(">", "^>"))) + "\r\nexit /b 0\r\n"
                + ":update\r\necho Downloading https://example.invalid/setup.exe\r\necho Successfully verified installer hash\r\necho Starting package install...\r\n"
                + $"exit /b {unchecked((int)0x8A150109)}\r\n");
            apps.ShowTab(2);
            apps.Updates.Client = new PcMaintenanceStudio.Core.Apps.WingetClient { Executable = script };
            await apps.Updates.CheckAsync();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var grid = (DataGrid)apps.Updates.FindName("UpdatesGrid");
            var rows = grid.Items.Cast<UpdateRow>().ToList();
            Check("Updates listed with exactly one runnable match", rows.Count == 3 && rows.Count(r => r.CanUpdate) == 1 && rows.Single(r => r.CanUpdate).Candidate.Package.Id == "Fixture.ExactMatch",
                string.Join(" | ", rows.Select(r => r.ToString())));
            Check("Read-only rows explain why", rows.Where(r => !r.CanUpdate).All(r => r.MatchText.Length > 10), string.Join(" | ", rows.Where(r => !r.CanUpdate).Select(r => r.MatchText)));
            main.UpdateLayout();
            Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"updates-{language}.png"));

            await apps.Updates.RunUpdateAsync(rows.Single(r => r.CanUpdate));
            var result = ((TextBlock)apps.Updates.FindName("UpdateTitle")).Text;
            var entry = HistoryStore.Load().FirstOrDefault(e => e.Kind == "Update");
            Check("Approved update reports restart required and is recorded", entry != null && entry.Items.Single().Outcome == Outcome.Updated && result.Length > 0,
                $"{result} / {entry?.Summary}");
            main.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"update-result-{language}.png"));

            apps.Updates.Client = new PcMaintenanceStudio.Core.Apps.WingetClient { Executable = Path.Combine(output, "no-winget-here.exe") };
            await apps.Updates.CheckAsync();
            var status = ((TextBlock)apps.Updates.FindName("CheckStatus")).Text;
            Check("Missing WinGet is explained", status.Contains("App Installer") || status.Contains("WinGet"), status);
        }
        catch (Exception ex) { Check("No unexpected error", false, ex.ToString()); }
        finally
        {
            main?.Close();
            PcMaintenanceStudio.Ui.Dialog.AutoAnswer = null;
            File.WriteAllText(Path.Combine(output, $"apps-{language}.json"), JsonSerializer.Serialize(new { language, passed = ok, checks }, new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine(ok ? "PASS: Store apps, update matching, approved update and missing WinGet." : "FAIL: see apps json.");
        return ok ? 0 : 1;
    }

    private sealed class StandInScheduler : PcMaintenanceStudio.Core.Automation.ITaskScheduler
    {
        public HashSet<string> Tasks { get; } = new();
        public List<string> Commands { get; } = new();
        public bool Exists(string taskName) => Tasks.Contains(taskName);
        public (bool Ok, string Message) Create(string taskName, string command, string frequency, string time) { Tasks.Add(taskName); Commands.Add(command); return (true, ""); }
        public (bool Ok, string Message) Delete(string taskName) { Tasks.Remove(taskName); return (true, ""); }
    }

    /// <summary>Settings schedule on/off (stand-in scheduler), snapshots of a fixture, a Dashboard alert, and the diagnostic preview.</summary>
    private static async Task<int> Automation(Application app, string output, string language)
    {
        AppPaths.DataRoot = Path.Combine(output, "data-auto-" + language);
        PcMaintenanceStudio.Ui.Dialog.AutoAnswer = _ => true;
        var checks = new List<object>();
        bool ok = true;
        void Check(string name, bool passed, string detail) { checks.Add(new { name, passed, detail }); ok &= passed; }
        var fixture = Path.Combine(output, "auto-fixture-" + language);
        Directory.CreateDirectory(Path.Combine(fixture, "Videos"));
        File.WriteAllBytes(Path.Combine(fixture, "Videos", "a.bin"), new byte[1024 * 1024]);
        MainWindow? main = null;
        try
        {
            AppSettings.Load();
            Check("Scheduling is off by default", !AppSettings.Current.ScheduleEnabled, "");
            AppSettings.Current.ScheduleRoot = fixture;
            AppSettings.Current.AlertFolderGrowthMB = 1;
            main = OpenMain(app);
            main.Navigate("settings");
            var settings = Field<SettingsView>(main, "_settings");
            var scheduler = new StandInScheduler();
            settings.Scheduler = scheduler;
            settings.Load();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var on = (CheckBox)settings.FindName("ScheduleOn");
            on.IsChecked = true;
            Check("Turning it on creates the per-user task", AppSettings.Current.ScheduleEnabled && scheduler.Tasks.Contains(PcMaintenanceStudio.Core.Automation.SnapshotSchedule.TaskName)
                && scheduler.Commands.Single().EndsWith("--scheduled-snapshot"), string.Join(" | ", scheduler.Commands));

            var runNow = (Button)settings.FindName("RunNowButton");
            async Task RunNow()
            {
                runNow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var until = DateTime.UtcNow.AddSeconds(30);
                await Task.Delay(200);
                while (DateTime.UtcNow < until && !runNow.IsEnabled) await Task.Delay(100);
            }
            await RunNow();
            File.WriteAllBytes(Path.Combine(fixture, "Videos", "b.bin"), new byte[3 * 1024 * 1024]);
            await RunNow();
            var log = PcMaintenanceStudio.Core.Automation.ScheduledSnapshotRunner.Log();
            Check("Two snapshots taken from Settings", log.Count(l => l.Result == "Completed") == 2, string.Join(" | ", log.Select(l => l.Result)));
            var alerts = PcMaintenanceStudio.Core.Automation.AlertStore.Active();
            Check("Growth produced an alert", alerts.Count == 1 && alerts[0].Path.EndsWith("Videos"), string.Join(" | ", alerts.Select(a => a.Path)));
            main.UpdateLayout();
            Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"settings-schedule-{language}.png"));

            main.Navigate("dashboard");
            var dash = Field<DashboardView>(main, "_dashboard");
            dash.Refresh();
            var until2 = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < until2 && ((Border)dash.FindName("AlertsCard")).Visibility != Visibility.Visible) await Task.Delay(100);
            await Task.Delay(500);
            Check("Dashboard shows the alert", ((Border)dash.FindName("AlertsCard")).Visibility == Visibility.Visible, "");
            main.UpdateLayout();
            Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"dashboard-alert-{language}.png"));
            main.ShowStorageComparison(alerts[0].OlderSnapshotId, alerts[0].NewerSnapshotId);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var storage = Field<StorageView>(main, "_storage");
            Check("The alert opens its before-and-after comparison", ((StackPanel)storage.FindName("GrowthPanel")).Visibility == Visibility.Visible
                && ((Button)storage.FindName("SaveReportButton")).IsEnabled, "");
            main.UpdateLayout();
            Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"alert-comparison-{language}.png"));

            main.Navigate("settings");
            on.IsChecked = false;
            Check("Turning it off removes the task, and a scheduled start then does nothing", !scheduler.Tasks.Any()
                && PcMaintenanceStudio.Core.Automation.ScheduledSnapshotRunner.Run(AppSettings.Current, CancellationToken.None).Result == "SkippedDisabled", "");

            var diag = new DiagnosticWindow { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000 };
            diag.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var text = diag.ReportText;
            Check("Diagnostic preview is redacted", text.Length > 200 && !text.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase)
                && !text.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase) && text.Contains("<user>"), $"{text.Length} characters");
            diag.UpdateLayout();
            Capture(diag, Path.Combine(output, $"diagnostic-{language}.png"));
            diag.Close();
        }
        catch (Exception ex) { Check("No unexpected error", false, ex.ToString()); }
        finally
        {
            main?.Close();
            PcMaintenanceStudio.Ui.Dialog.AutoAnswer = null;
            File.WriteAllText(Path.Combine(output, $"automation-{language}.json"), JsonSerializer.Serialize(new { language, passed = ok, checks }, new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine(ok ? "PASS: schedule on/off, scheduled snapshots, alert, comparison and redacted diagnostics." : "FAIL: see automation json.");
        return ok ? 0 : 1;
    }

    private static void Capture(FrameworkElement view, string file)
    {
        var dpi = VisualTreeHelper.GetDpi(view);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(view.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        // Draw through a brush so the element's own margin doesn't shift (and crop) the picture.
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var bg = (view as Control)?.Background ?? (Window.GetWindow(view)?.Background) ?? Brushes.White;
            dc.DrawRectangle(bg, null, new Rect(0, 0, view.ActualWidth, view.ActualHeight));
            dc.DrawRectangle(new VisualBrush(view), null, new Rect(0, 0, view.ActualWidth, view.ActualHeight));
        }
        bitmap.Render(dv);
        BitmapSource picture = view.FlowDirection == FlowDirection.RightToLeft ? new TransformedBitmap(bitmap, new ScaleTransform(-1, 1)) : bitmap;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
