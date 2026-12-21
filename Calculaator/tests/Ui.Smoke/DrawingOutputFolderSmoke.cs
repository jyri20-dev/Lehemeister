using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;

static class DrawingOutputFolderSmoke
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    public static void Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "cleaner output (test) & " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var windows = new List<Window>();
        try
        {
            string source = Path.Combine(root, "original.dxf");
            var doc = new netDxf.DxfDocument();
            doc.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
            doc.Entities.Add(new netDxf.Entities.Polyline2D(new[] {
                new netDxf.Vector2(0, 0), new netDxf.Vector2(100, 0),
                new netDxf.Vector2(100, 50), new netDxf.Vector2(0, 50) }, true));
            doc.Save(source);
            byte[] original = File.ReadAllBytes(source);

            var single = new DrawingPreparationWindow(source);
            var batch = new DrawingBatchPreparationWindow(new[] { source });
            windows.Add(single); windows.Add(batch);
            foreach (var window in windows.ToArray())
            {
                object? destination = window.GetType().GetField("outputFolder", Fields)?.GetValue(window);
                check(destination is FrameworkElement { Visibility: Visibility.Visible } && Descendants((DependencyObject)window.Content).Contains((DependencyObject)destination),
                    $"output folder: {window.GetType().Name} has a destination control attached to its visible content");
                if (destination == null) continue;
                check(GetFolder(destination) == "", "output folder: starts empty instead of silently choosing the source folder");
                var picker = destination.GetType().GetProperty("FolderPicker", Fields)!;
                int prompts = 0;
                picker.SetValue(destination, new Func<Window, string, string?>((_, _) => { prompts++; return null; }));

                // Both the user button and supplied-file Loaded use this boundary, before any analysis resets.
                InvokeTask(window, "StartAnalysis");
                check(prompts == 1 && GetFolder(destination) == "", "output folder: cancellation aborts the first clean without selecting a folder");
                if (window is DrawingBatchPreparationWindow)
                {
                    var rows = Field<ObservableCollection<BatchDrawingRow>>(window, "rows");
                    check(rows.Single().Drawing == null && !rows.Single().Reviewed && !Field<bool>(window, "busy"),
                        "output folder: cancel leaves the batch pending and idle");
                }
                else check(Field<object?>(window, "drawing") == null && !Field<bool>(window, "busy"),
                    "output folder: cancel leaves the single-file analysis untouched");
                window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                check(prompts == 2 && !Field<bool>(window, "busy"), "output folder: supplied-file automatic start also respects cancellation");

                string target = Path.Combine(root, window is DrawingBatchPreparationWindow ? "batch results" : "single results");
                Directory.CreateDirectory(target);
                picker.SetValue(destination, new Func<Window, string, string?>((_, _) => { prompts++; return target; }));
                InvokeTask(window, "StartAnalysis");
                check(GetFolder(destination) == target && prompts == 3, "output folder: selecting a destination permits the real DXF analysis");
                var prepared = window is DrawingBatchPreparationWindow
                    ? Field<ObservableCollection<BatchDrawingRow>>(window, "rows").Single().Drawing
                    : Field<PreparedDrawing?>(window, "drawing");
                check(prepared?.Contours.Any(c => c.Selected) == true, "output folder: the real analysis produced selected contours");
                check(((FrameworkElement)destination).ToolTip?.ToString() == target || Descendants((DependencyObject)destination).OfType<TextBox>().Any(t => t.Text == target && t.IsReadOnly),
                    "output folder: selected path is visible and can be copied");
                InvokeTask(window, "StartAnalysis");
                check(prompts == 3, "output folder: repeated cleaning reuses the selection without prompting");

                // A destination removed between runs must not destroy the previous result when the new picker is cancelled.
                var retained = window is DrawingBatchPreparationWindow
                    ? Field<ObservableCollection<BatchDrawingRow>>(window, "rows").Single().Drawing
                    : Field<PreparedDrawing?>(window, "drawing");
                if (window is DrawingBatchPreparationWindow)
                {
                    var retainedRow = Field<ObservableCollection<BatchDrawingRow>>(window, "rows").Single();
                    retainedRow.RealWidth = 100; retainedRow.Reviewed = true;
                }
                else { Field<TextBox>(window, "width").Text = "100"; Field<CheckBox>(window, "confirmed").IsChecked = true; }
                Directory.Delete(target);
                picker.SetValue(destination, new Func<Window, string, string?>((_, _) => { prompts++; return null; }));
                InvokeTask(window, "StartAnalysis");
                var afterCancel = window is DrawingBatchPreparationWindow
                    ? Field<ObservableCollection<BatchDrawingRow>>(window, "rows").Single().Drawing
                    : Field<PreparedDrawing?>(window, "drawing");
                check(prompts == 4 && retained != null && ReferenceEquals(retained, afterCancel) && GetFolder(destination) == target,
                    "output folder: cancelling a vanished destination preserves the existing analysis and path");
                check(window is DrawingBatchPreparationWindow
                    ? Field<ObservableCollection<BatchDrawingRow>>(window, "rows").Single().Reviewed
                    : Field<CheckBox>(window, "confirmed").IsChecked == true,
                    "output folder: cancelling also preserves the operator's confirmation");
                Directory.CreateDirectory(target);
                Capture(window);

                // The export uses the selected parent without another native folder/file dialog.
                if (window is DrawingBatchPreparationWindow)
                {
                    var row = Field<ObservableCollection<BatchDrawingRow>>(window, "rows").Single();
                    row.RealWidth = 100; row.Reviewed = true;
                    Invoke(window, "Export");
                    string[] folders = Directory.GetDirectories(target, "Puhastatud_*");
                    check(folders.Length == 1 && Directory.GetFiles(folders[0], "*.dxf").Length == 1 && File.Exists(Path.Combine(folders[0], "puhastuse-aruanne.json")),
                        "output folder: batch export uses the chosen parent and keeps its unique folder and report");
                    Invoke(window, "Export");
                    check(Directory.GetDirectories(target, "Puhastatud_*").Length == 2, "output folder: repeated batch exports do not overwrite the previous run");
                }
                else
                {
                    Field<TextBox>(window, "width").Text = "100";
                    Field<CheckBox>(window, "confirmed").IsChecked = true;
                    Invoke(window, "Export");
                    check(Directory.GetFiles(target, "*.dxf", SearchOption.AllDirectories).Length == 1,
                        "output folder: single-file export writes to the selected destination without another picker");
                    Invoke(window, "Export");
                    check(Directory.GetDirectories(target, "Puhastatud_*").Length == 2 && Directory.GetFiles(target, "*.dxf", SearchOption.AllDirectories).Length == 2,
                        "output folder: repeated single-file exports keep both results in separate folders");
                    var next = (DrawingBatchPreparationWindow)Invoke(window, "CreateBatchWindow")!;
                    windows.Add(next);
                    check(GetFolder(Field<object>(next, "outputFolder")) == target,
                        "output folder: opening the batch cleaner carries the destination forward");
                }
                check(prompts == 4 && File.ReadAllBytes(source).SequenceEqual(original),
                    "output folder: saving reuses the selection and preserves the source bytes");
            }
            check(UiLanguage.Translate("Salvestuskaust", "en") == "Output folder" && UiLanguage.Translate("Vali kaust…", "en") == "Choose folder…",
                "output folder: destination label and picker are translated");
        }
        finally
        {
            foreach (var window in windows) window.Close();
            // The resolved path is created above beneath the task's temporary directory.
            Directory.Delete(root, recursive: true);
        }
    }

    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Fields)!.GetValue(target)!;
    private static string GetFolder(object target) => (string)target.GetType().GetProperty("SelectedFolder")!.GetValue(target)!;
    private static object? Invoke(object target, string method) => target.GetType().GetMethod(method, Fields)!.Invoke(target, null);
    private static void InvokeTask(object target, string method)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var task = (Task)Invoke(target, method)!;
            var deadline = DateTime.UtcNow.AddSeconds(45);
            while (!task.IsCompleted)
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("Output-folder analysis did not complete within 45 seconds.");
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(5);
            }
            task.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(parent))
            if (child is DependencyObject node) { yield return node; foreach (var sub in Descendants(node)) yield return sub; }
    }

    private static void Capture(Window window)
    {
        string? directory = Environment.GetEnvironmentVariable("CALCULAATOR_OUTPUT_FOLDER_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        foreach (var (name, width, height) in new[] { ("normal", window.Width, window.Height), ("minimum", window.MinWidth, window.MinHeight) })
        {
            var content = (FrameworkElement)window.Content;
            content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(0, 0, width, height));
            }
            bitmap.Render(visual);
            bitmap.Render(content);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(directory, window.GetType().Name + "-" + name + ".png"));
            encoder.Save(output);
        }
    }
}
