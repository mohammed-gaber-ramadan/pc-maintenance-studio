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

    private static void Capture(FrameworkElement view, string file)
    {
        var dpi = VisualTreeHelper.GetDpi(view);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(view.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(view);
        BitmapSource picture = view.FlowDirection == FlowDirection.RightToLeft ? new TransformedBitmap(bitmap, new ScaleTransform(-1, 1)) : bitmap;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
