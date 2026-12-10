using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Vmd2Anim.Neo;

public partial class MainWindow : Window
{
    private readonly WorkspaceViewModel vm = new();
    private readonly PageTransition pageTransition;
    private CancellationTokenSource? cancellation;
    private CancellationTokenSource? ikReading;

    public MainWindow()
    {
        vm.LoadSettings();
        InitializeComponent();
        pageTransition = new PageTransition(WorkspacePage, PreferencesPage, AboutPage);
        DataContext = vm;
        PreviewMouseDown += (_, _) => FocusCue.SetKeyboardMode(this, false);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Tab or Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown)
                FocusCue.SetKeyboardMode(this, true);
        };
        SourceInitialized += (_, _) => WindowMaterial.Apply(this);
        if (SystemParameters.HighContrast)
        {
            Resources["Ink"] = Brushes.Black;
            Resources["Muted"] = Brushes.Black;
            Resources["Accent"] = new SolidColorBrush(Color.FromRgb(0, 55, 155));
            Resources["Field"] = Brushes.White;
            Resources["Line"] = Brushes.Black;
        }
        // File association / Explorer "Open with" inputs use the same validation as drag-and-drop.
        Loaded += async (_, _) => { AddPaths(Environment.GetCommandLineArgs().Skip(1)); await RefreshIkAsync(); };
    }

    private void AddVmd_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = L.T("dialog.addMotions"), Filter = L.T("filter.vmd"), Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) AddPaths(dialog.FileNames);
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        if (vm.IsRunning) return;
        var rejected = new List<string>();
        foreach (var raw in paths)
        {
            try
            {
                var path = Path.GetFullPath(raw);
                if (!File.Exists(path)) { rejected.Add(Path.GetFileName(raw)); continue; }
                var extension = Path.GetExtension(path);
                if (extension.Equals(".pmx", StringComparison.OrdinalIgnoreCase)) { vm.PmxPath = path; vm.Changed(nameof(vm.PmxPath)); }
                else if (extension.Equals(".vmd", StringComparison.OrdinalIgnoreCase))
                {
                    vm.AddMotion(path);
                }
                else rejected.Add(Path.GetFileName(path));
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { rejected.Add(raw); }
        }
        if (rejected.Count > 0) ShowError(L.T("error.unsupportedDrops"), string.Join(Environment.NewLine, rejected));
        else if (vm.Jobs.Count > 0) { vm.SetStatus("status.motionsAdded"); vm.SetProgress("queue.pending", vm.Jobs.Count); }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name }) return;
        string filter = name switch
        {
            "PmxPath" => L.T("filter.pmx"),
            "TargetPath" when vm.TargetIndex == 1 => L.T("filter.fbx"),
            "TargetPath" or "MorphMapPath" => L.T("filter.json"),
            "CorePath" => L.T("filter.core"),
            _ => L.T("filter.vmd")
        };
        var dialog = new OpenFileDialog { Title = L.T("action.chooseFile"), Filter = filter, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        typeof(WorkspaceViewModel).GetProperty(name)!.SetValue(vm, dialog.FileName);
        vm.Changed(name);
    }

    private void OutputBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L.T("dialog.outputDirectory"), Multiselect = false };
        if (Directory.Exists(vm.OutputDirectory)) dialog.InitialDirectory = vm.OutputDirectory;
        if (dialog.ShowDialog(this) == true) { vm.OutputDirectory = dialog.FolderName; vm.Changed(nameof(vm.OutputDirectory)); }
    }

    private void FacialBrowse_Click(object sender, RoutedEventArgs e)
    {
        if (!vm.IsIdle || sender is not Button { DataContext: MotionJob job }) return;
        var dialog = new OpenFileDialog { Title = L.F("dialog.facial", job.Name), Filter = L.T("filter.facial"), CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) job.ExpressionPath = dialog.FileName;
    }
    private void FacialClear_Click(object sender, RoutedEventArgs e)
    {
        if (vm.IsIdle && sender is Button { DataContext: MotionJob job }) job.ExpressionPath = "";
    }
    private void Facial_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!vm.IsIdle || sender is not FrameworkElement { DataContext: MotionJob job } ||
            e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        if (files.Length != 1 || !File.Exists(files[0]) || !Path.GetExtension(files[0]).Equals(".vmd", StringComparison.OrdinalIgnoreCase))
        { ShowError(L.T("error.invalidFacialDrop")); return; }
        job.ExpressionPath = Path.GetFullPath(files[0]);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = vm.IsIdle && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private void OnDrop(object sender, DragEventArgs e)
    {
        if (vm.IsIdle && e.Data.GetData(DataFormats.FileDrop) is string[] files) AddPaths(files);
        e.Handled = true;
    }
    private void Remove_Click(object sender, RoutedEventArgs e) => RemoveSelected();
    private void RemoveSelected()
    {
        if (!vm.IsIdle) return;
        foreach (var item in QueueList.SelectedItems.Cast<MotionJob>().ToArray()) vm.Jobs.Remove(item);
    }
    private void Queue_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && e.OriginalSource is not TextBoxBase && e.OriginalSource is not ComboBox)
        { RemoveSelected(); e.Handled = true; }
    }
    private void Navigate(string page)
    {
        pageTransition.Show(page switch { "settings" => 1, "about" => 2, _ => 0 },
            SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast);
        vm.SetPage(page);
    }
    private void Workspace_Click(object sender, RoutedEventArgs e) { Navigate("workspace"); QueueList.Focus(); }
    private void Settings_Click(object sender, RoutedEventArgs e) => Navigate("settings");
    private void About_Click(object sender, RoutedEventArgs e) => Navigate("about");
    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        try { vm.SaveSettings(); vm.SetSettingsFeedback("settings.saved"); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { vm.SetSettingsError(ex.Message); }
    }
    private void OpenDocument(string path)
    {
        try
        {
            if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            else
            {
                var start = new ProcessStartInfo("notepad.exe") { UseShellExecute = false };
                start.ArgumentList.Add(path);
                Process.Start(start);
            }
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { ShowError(ex.Message); }
    }
    private void Link_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string url }) OpenDocument(url); }
    private void Readme_Click(object sender, RoutedEventArgs e) => OpenDocument(Path.Combine(AppContext.BaseDirectory, L.Instance.Readme));
    private void License_Click(object sender, RoutedEventArgs e) => OpenDocument(Path.Combine(AppContext.BaseDirectory, "LICENSE"));
    private async void ReadIk_Click(object sender, RoutedEventArgs e) => await RefreshIkAsync();
    private async void PmxPath_LostFocus(object sender, RoutedEventArgs e)
    {
        if (vm.IsIdle && !vm.LoadedIkPmx.Equals(vm.PmxPath.Trim(), StringComparison.OrdinalIgnoreCase)) await RefreshIkAsync();
    }
    private void PmxPath_Changed(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded && vm.LoadedIkPmx.Length > 0 && !vm.LoadedIkPmx.Equals(vm.PmxPath.Trim(), StringComparison.OrdinalIgnoreCase)) vm.InvalidateIk();
    }
    private async Task RefreshIkAsync()
    {
        if (!vm.IsIdle) return;
        var pmx = vm.PmxPath.Trim();
        if (!File.Exists(pmx) || !File.Exists(vm.CorePath)) { vm.IkInfo = "ik.selectInputs"; return; }
        ikReading?.Cancel();
        using var reading = new CancellationTokenSource(); ikReading = reading;
        vm.IkInfo = "ik.reading";
        try
        {
            var bones = await CoreRunner.ReadSourceIkAsync(vm.CorePath, pmx, reading.Token);
            if (vm.IsIdle && vm.PmxPath.Trim().Equals(pmx, StringComparison.OrdinalIgnoreCase)) vm.ApplyIkBones(pmx, bones);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or ArgumentException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception or InvalidOperationException)
        { vm.IkInfo = "error.ikRead"; vm.AppendLog(ex.Message); vm.ShowLog = true; }
        finally { if (ikReading == reading) ikReading = null; }
    }
    private void OpenOutput_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Directory.Exists(vm.OutputDirectory)) throw new IOException(L.T("error.outputMissing"));
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            start.ArgumentList.Add(Path.GetFullPath(vm.OutputDirectory)); Process.Start(start);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or System.ComponentModel.Win32Exception) { ShowError(ex.Message); }
    }
    private void CopyCommand_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var options = vm.Snapshot();
            if (vm.Jobs.Count == 0) throw new ArgumentException(L.T("error.noMotions"));
            var job = QueueList.SelectedItem as MotionJob ?? vm.Jobs[0];
            options = job.WithOptions(options);
            options.Validate([job.InputPath]);
            var example = Path.Combine(Path.GetFullPath(options.OutputDirectory), Path.GetFileNameWithoutExtension(job.InputPath) + ".anim");
            Clipboard.SetText(ConversionOptions.DisplayCommand(options.BuildStartInfo(job.InputPath, example)));
            vm.SetStatus("status.commandCopied");
            vm.SetProgress("progress.commandWarning");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or System.Runtime.InteropServices.COMException) { ShowError(ex.Message); }
    }

    private async void Convert_Click(object sender, RoutedEventArgs e)
    {
        if (!vm.CanConvert) return;
        if (!vm.LoadedIkPmx.Equals(vm.PmxPath.Trim(), StringComparison.OrdinalIgnoreCase)) await RefreshIkAsync();
        if (!vm.CanConvert) return;
        if (!vm.LoadedIkPmx.Equals(vm.PmxPath.Trim(), StringComparison.OrdinalIgnoreCase))
        { ShowError(L.T("error.readIkFirst")); return; }
        ConversionOptions options;
        MotionJob[] batch = vm.Jobs.ToArray();
        Dictionary<MotionJob, ConversionOptions> jobOptions;
        try
        {
            options = vm.Snapshot();
            jobOptions = batch.ToDictionary(job => job, job => job.WithOptions(options));
            foreach (var job in batch)
            {
                try { jobOptions[job].Validate([job.InputPath]); }
                catch (ArgumentException ex) { throw new ArgumentException(L.F("log.validationFailed", job.Name, ex.Message), ex); }
            }
            Directory.CreateDirectory(options.OutputDirectory);
            vm.SaveSettings();
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        { ShowError(ex.Message); return; }

        using var source = new CancellationTokenSource();
        cancellation = source;
        vm.IsRunning = true; vm.ProgressValue = 0;
        int completed = 0, failed = 0;
        foreach (var job in batch) { job.Status = "motion.queued"; job.OutputPath = ""; }
        vm.AppendLog(L.F("log.batchStarted", DateTime.Now, batch.Length));
        try
        {
            foreach (var job in batch)
            {
                source.Token.ThrowIfCancellationRequested();
                string? reserved = null;
                string? staging = null;
                bool success = false;
                job.Status = "motion.converting";
                vm.SetStatus("status.converting", job.Name);
                vm.SetProgress("progress.converting", completed, batch.Length, failed);
                try
                {
                    reserved = OutputPaths.Reserve(options.OutputDirectory, job.InputPath);
                    // The CLI only sees a unique staging path, so cancellation cannot replace an existing result.
                    var stagingDirectory = Path.Combine(options.OutputDirectory, ".neo-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(stagingDirectory);
                    staging = Path.Combine(stagingDirectory, Path.GetFileName(reserved));
                    var perJob = jobOptions[job];
                    vm.AppendLog(ConversionOptions.DisplayCommand(perJob.BuildStartInfo(job.InputPath, staging)));
                    var result = await CoreRunner.RunAsync(perJob, job.InputPath, staging, line => Dispatcher.BeginInvoke(() => vm.AppendLog(line)), source.Token);
                    source.Token.ThrowIfCancellationRequested();
                    File.Move(staging, reserved, true);
                    job.OutputPath = reserved;
                    success = true; completed++;
                    job.Status = "motion.completed";
                    job.SetDetail("motion.resultDetail", result.Samples, result.Bytes / 1024d, result.ElapsedMs / 1000d);
                    vm.AppendLog(L.F("log.motionCompleted", job.Name, job.Detail, reserved));
                    vm.CompleteMotion(job);
                }
                catch (OperationCanceledException) { job.Status = "motion.cancelled"; job.SetDetail("motion.stopped"); throw; }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    failed++; job.Status = "motion.failed"; job.SetDetail("motion.checkLog");
                    vm.AppendLog(L.F("log.motionFailed", job.Name, ex.Message)); vm.ShowLog = true;
                }
                finally
                {
                    // Delete only this run's reserved file and exact, unique staging paths.
                    if (!success && reserved != null) TryDelete(reserved);
                    if (staging != null)
                    {
                        TryDelete(staging); TryDelete(staging + ".partial");
                        try { Directory.Delete(Path.GetDirectoryName(staging)!); }
                        catch (IOException) { } catch (UnauthorizedAccessException) { }
                    }
                }
                vm.ProgressValue = (completed + failed) * 100d / batch.Length;
            }
            if (failed == 0) vm.SetStatus("status.completed"); else vm.SetStatus("status.batchNeedsAttention", failed);
            vm.SetProgress("progress.completed", completed, batch.Length, failed);
        }
        catch (OperationCanceledException)
        {
            vm.SetStatus("status.cancelled");
            vm.SetProgress("progress.cancelled", completed);
            vm.AppendLog(L.T("log.batchCancelled"));
        }
        finally { cancellation = null; vm.IsRunning = false; }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        cancellation?.Cancel(); vm.SetStatus("status.stopping");
    }
    private void ShowError(string message, string? details = null)
    {
        vm.SetStatusMessage(message.Split('\n')[0]);
        vm.SetProgress("progress.checkInputs");
        vm.AppendLog(message + (details == null ? "" : Environment.NewLine + details));
        vm.ShowLog = true;
    }
    private void Log_TextChanged(object sender, TextChangedEventArgs e) { if (sender is TextBox box) box.ScrollToEnd(); }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        ikReading?.Cancel();
        if (vm.IsRunning)
        {
            // Keep the window alive until the cancelled process and temporary files have been drained.
            e.Cancel = true; cancellation?.Cancel();
            vm.SetStatus("status.stoppingBeforeClose");
            return;
        }
        try { vm.SaveSettings(); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { /* Invalid draft settings do not prevent closing. */ }
    }
    private void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { vm.AppendLog(L.F("error.temporaryCleanup", path, ex.Message)); }
    }
}
