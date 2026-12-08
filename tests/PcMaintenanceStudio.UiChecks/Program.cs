using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PcMaintenanceStudio;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;
using PcMaintenanceStudio.Views;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/PCMaintenanceStudio;component/Themes/Styles.xaml")
        });
        var language = args.ElementAtOrDefault(1) ?? "en";
        Loc.SetLanguage(language);
        App.ApplyTheme(language == "ar" ? "Dark" : "Light");
        var output = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(output);
        int exitCode = 1;
        var scenario = args.ElementAtOrDefault(2) ?? "cleanup-guidance";
        if (scenario != "cleanup-guidance")
        {
            app.Dispatcher.InvokeAsync(async () =>
            {
                try { exitCode = await Scenarios.Run(app, scenario, output, language, args.Skip(3).ToArray()); }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                finally { app.Shutdown(exitCode); }
            });
            app.Run();
            return exitCode;
        }
        app.Dispatcher.InvokeAsync(async () =>
        {
            MainWindow? main = null;
            CleanupHelpWindow? help = null;
            var fixture = Path.Combine(output, "guidance-fixture.tmp");
            try
            {
                File.WriteAllText(fixture, "UI verification only. Never cleaned.");
                using var handle = new FileStream(fixture, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                main = new MainWindow(null) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000 };
                app.MainWindow = main;
                main.Show();
                main.Navigate("cleanup");
                var cleanup = (CleanupView)typeof(MainWindow).GetField("_cleanup", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
                var report = new OperationReport();
                report.Add(ItemResult.Skip(fixture, "In use by another program; close it and try again.", 64));
                report.Add(ItemResult.Skip(Path.Combine(output, "read-only.tmp"), "Read-only file; left alone.", 128));
                report.Add(ItemResult.Fail(Path.Combine(output, "permission.tmp"), "Permission denied.", 256));
                report.Add(ItemResult.Skip(Path.Combine(output, "changed.tmp"), "Changed since the scan; scan again to include it.", 512));
                report.Add(ItemResult.Skip(Path.Combine(output, "protected.tmp"), "System file; left alone.", 1024));
                report.Add(new ItemResult { Location = "removed.tmp", Outcome = Outcome.Recycled });
                typeof(CleanupView).GetMethod("ShowReport", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cleanup, new object[] { report });
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var grid = (DataGrid)cleanup.FindName("ResultsGrid");
                var rows = grid.Items.Cast<CleanupResultRow>().ToList();
                if (rows.Count != 5 || rows.Any(r => !r.CanShowAdvice || r.AdviceText.Length == 0)) throw new Exception("Blocked row filtering/advice failed.");
                ((CheckBox)cleanup.FindName("ShowAllResults")).IsChecked = true;
                rows = grid.Items.Cast<CleanupResultRow>().ToList();
                if (rows.Count != 6 || rows.Last().CanShowAdvice) throw new Exception("Removed row visibility failed.");
                ((CheckBox)cleanup.FindName("ShowAllResults")).IsChecked = false;
                main.UpdateLayout();
                Capture((FrameworkElement)main.FindName("Root"), Path.Combine(output, $"cleanup-guidance-{language}.png"));

                // Verify the actual per-row action opens a modal guide.
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var button = Descendants<Button>(grid).First(b => b.Content as string == Loc.T("How to remove…"));
                var inspection = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                int ticks = 0;
                Exception? dialogError = null;
                inspection.Tick += (_, _) =>
                {
                    try
                    {
                        help = app.Windows.OfType<CleanupHelpWindow>().FirstOrDefault();
                        if (help == null && ticks++ < 100) return;
                        if (help == null) throw new Exception("Guide did not open.");
                        if (!((Button)help.FindName("CheckLocksButton")).IsEnabled && ticks++ < 100) return;
                        if (((TextBox)help.FindName("FilePath")).Text != fixture) throw new Exception("Guide opened for the wrong file.");
                        var locks = ((TextBox)help.FindName("LockDetails")).Text;
                        if (locks.Length == 0) throw new Exception("Missing lock query result.");
                        File.WriteAllText(Path.Combine(output, $"lock-query-{language}.txt"), locks);
                        help.UpdateLayout();
                        Capture((FrameworkElement)help.Content, Path.Combine(output, $"removal-help-{language}.png"));
                        if (!handle.CanRead || !File.Exists(fixture)) throw new Exception("Inspection modified the locked file.");
                        Console.WriteLine("PASS: results filter, row action, modal guide, lock/error display, fixture preserved.");
                    }
                    catch (Exception ex) { dialogError = ex; }
                    inspection.Stop();
                    help?.Close();
                };
                inspection.Start();
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                inspection.Stop();
                if (dialogError != null) throw dialogError;
                if (help == null) throw new Exception("No modal guide was inspected.");
                exitCode = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally
            {
                help?.Close();
                main?.Close();
                if (File.Exists(fixture)) File.Delete(fixture);
                app.Shutdown(exitCode);
            }
        });
        app.Run();
        return exitCode;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void Capture(FrameworkElement view, string file)
    {
        var dpi = VisualTreeHelper.GetDpi(view);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(view.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(view);
        BitmapSource picture = view.FlowDirection == FlowDirection.RightToLeft
            ? new TransformedBitmap(bitmap, new ScaleTransform(-1, 1)) : bitmap;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
