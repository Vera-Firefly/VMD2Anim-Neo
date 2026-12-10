using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Media;

namespace Vmd2Anim.Neo;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

public sealed class MotionJob(string input) : Observable
{
    private static readonly OutputMode FollowDefault = new("", "output.followGlobal");
    public ObservableCollection<OutputMode> AvailableModes { get; } = [FollowDefault];
    private OutputMode selectedOutputMode = FollowDefault;
    public OutputMode SelectedOutputMode
    {
        get => selectedOutputMode;
        set { if (value == null) return; selectedOutputMode = value; Notify(); Notify(nameof(OutputModeSummary)); }
    }
    public string OutputModeSummary => L.F("motion.outputSummary", SelectedOutputMode.Label);
    public void SetOutputModes(IEnumerable<OutputMode> modes)
    {
        var value = SelectedOutputMode.Value;
        AvailableModes.Clear(); AvailableModes.Add(FollowDefault);
        foreach (var mode in modes) AvailableModes.Add(mode);
        SelectedOutputMode = AvailableModes.FirstOrDefault(m => m.Value == value) ?? FollowDefault;
    }
    public void RefreshLanguage()
    {
        foreach (var mode in AvailableModes) mode.RefreshLanguage();
        Notify(nameof(OutputModeSummary));
        Notify(nameof(ExpressionSummary)); Notify(nameof(IkSummary)); Notify(nameof(Status)); Notify(nameof(Detail));
    }
    private string expressionPath = "";
    public string ExpressionPath
    {
        get => expressionPath;
        set { expressionPath = value; Notify(); Notify(nameof(HasExpression)); Notify(nameof(ExpressionSummary)); }
    }
    public bool HasExpression => !string.IsNullOrWhiteSpace(ExpressionPath);
    public string ExpressionSummary => HasExpression ? L.F("motion.facialSummary", Path.GetFileName(ExpressionPath.Trim())) : L.T("motion.facialDefault");
    public ObservableCollection<SourceIkSwitch> IkSwitches { get; } = [];
    private int ikDefaultIndex;
    public IReadOnlyList<IkMode> IkModes => IkMode.All;
    public int IkDefaultIndex
    {
        get => ikDefaultIndex;
        set { ikDefaultIndex = Math.Clamp(value, 0, 2); foreach (var item in IkSwitches) item.Mode = IkMode.All[ikDefaultIndex]; Notify(); Notify(nameof(IkSummary)); }
    }
    public string IkSummary => IkSwitches.Count == 0 ? L.T("motion.ikPending") : L.F("motion.ikSummary", IkSwitches.Count(s => s.Mode.Value != "vmd"));
    public void SetIkBones(IEnumerable<SourceIkBone> bones, bool preserve)
    {
        var previous = preserve ? IkSwitches.ToDictionary(s => s.Bone.Key, s => s.Mode, StringComparer.Ordinal) : [];
        IkSwitches.Clear();
        foreach (var bone in bones)
        {
            var item = new SourceIkSwitch(bone) { Mode = previous.GetValueOrDefault(bone.Key) ?? IkMode.All[preserve ? ikDefaultIndex : 0] };
            item.PropertyChanged += (_, _) => Notify(nameof(IkSummary));
            IkSwitches.Add(item);
        }
        if (!preserve) { ikDefaultIndex = 0; Notify(nameof(IkDefaultIndex)); }
        Notify(nameof(IkSummary));
    }
    public ConversionOptions WithOptions(ConversionOptions options) => options with
    {
        OutputKind = SelectedOutputMode.Value == "" ? options.OutputKind : SelectedOutputMode.Value,
        ExpressionPath = HasExpression ? ExpressionPath.Trim() : options.ExpressionPath,
        SourceIk = IkSwitches.Where(s => s.Mode.Value != "vmd").ToDictionary(s => s.Bone.Key, s => s.Mode.Value, StringComparer.Ordinal)
    };
    public string InputPath { get; } = Path.GetFullPath(input);
    public string Name => Path.GetFileName(InputPath);
    public string OutputPath { get; set; } = "";
    private string status = "motion.queued";
    private LocalizedText? detail;
    public string Status { get => L.T(status); set { status = value; Notify(); Notify(nameof(StatusBrush)); } }
    public string Detail => detail?.ToString() ?? L.F("motion.fileDetail", new FileInfo(InputPath).Length / 1024d);
    public void SetDetail(string id, params object?[] arguments) { detail = new(id, arguments); Notify(nameof(Detail)); }
    public Brush StatusBrush => new SolidColorBrush(status switch { "motion.completed" => Color.FromRgb(33, 117, 86), "motion.failed" => Color.FromRgb(174, 54, 61), "motion.converting" => Color.FromRgb(40, 94, 211), _ => Color.FromRgb(83, 101, 124) });
}

public sealed class WorkspaceViewModel : Observable
{
    public ObservableCollection<MotionJob> Jobs { get; } = [];
    public OutputMode[] TargetKinds { get; } = [new("0", "target.sourcePmx"), new("1", "target.fbx"), new("2", "target.hpsRig"), new("3", "target.descriptor")];
    public int[] SampleRates { get; } = [24, 30, 60, 120];
    public OutputMode[] Coordinates { get; } = [new("0", "coordinate.flipZ"), new("1", "coordinate.flipX"), new("2", "coordinate.rotateYDefault"), new("3", "coordinate.none")];
    public ObservableCollection<OutputMode> OutputModes { get; } =
    [
        new("humanoid-ik", "output.humanoid.sourceIk"),
        new("target-humanoid", "output.humanoid.normal"),
        new("target-humanoid-leg", "output.humanoid.legs"),
        new("target-humanoid-arm", "output.humanoid.arms"),
        new("target-humanoid-all", "output.humanoid.fullBody"),
        new("target-fk", "output.fk.normal"),
        new("target-fk-leg", "output.fk.legs"),
        new("target-fk-arm", "output.fk.arms"),
        new("target-fk-all", "output.fk.fullBody")
    ];
    private string corePath = FindCore();
    public string CorePath { get => corePath; set { corePath = value; Notify(); Notify(nameof(CoreStatus)); Notify(nameof(CoreStatusBrush)); } }
    public static string BundledPmxPath => Path.Combine(AppContext.BaseDirectory, "Models", "_model.pmx");
    public string PmxPath { get; set; } = BundledPmxPath;
    public SourceIkBone[] SourceIkBones { get; private set; } = [];
    public string LoadedIkPmx { get; private set; } = "";
    private string ikInfo = "";
    public string IkInfo { get => ikInfo == "ik-loaded" ? (SourceIkBones.Length == 0 ? L.T("ik.none") : "") : L.T(ikInfo); set { ikInfo = value; Notify(); } }
    public void ApplyIkBones(string pmx, SourceIkBone[] bones)
    {
        bool preserve = LoadedIkPmx.Equals(pmx, StringComparison.OrdinalIgnoreCase);
        SourceIkBones = bones; LoadedIkPmx = pmx;
        foreach (var job in Jobs) job.SetIkBones(bones, preserve);
        IkInfo = "ik-loaded";
    }
    public void InvalidateIk()
    {
        SourceIkBones = []; LoadedIkPmx = "";
        foreach (var job in Jobs) job.SetIkBones([], false);
        IkInfo = "ik.sourceChanged";
    }
    public void AddMotion(string path)
    {
        if (Jobs.Any(j => j.InputPath.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
        var job = new MotionJob(path); job.SetIkBones(SourceIkBones, false); job.SetOutputModes(CompatibleModes); Jobs.Add(job);
    }
    public void CompleteMotion(MotionJob job) => Jobs.Remove(job);
    public string TargetPath { get; set; } = "";
    public string OutputDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VMD2Anim Neo", "Animations");
    private int targetIndex;
    public int TargetIndex
    {
        get => targetIndex;
        set
        {
            if (value is < 0 or > 3 || targetIndex == value) return;
            targetIndex = value; TargetPath = ""; Notify(); Notify(nameof(TargetPath)); Notify(nameof(HasTarget));
            SelectedMode = OutputModes[value == 0 ? 0 : 1];
            foreach (var job in Jobs) job.SetOutputModes(CompatibleModes);
        }
    }
    private IEnumerable<OutputMode> CompatibleModes => OutputModes.Where(m => HasTarget || m.Value == "humanoid-ik");
    public bool HasTarget => TargetIndex != 0;
    private OutputMode? selectedMode;
    public OutputMode SelectedMode { get => selectedMode ?? OutputModes[0]; set { if (value == null) return; selectedMode = value; Notify(); } }
    public int SampleRate { get; set; } = 30;
    public string PositionScale { get; set; } = "0.08";
    public int CoordinateIndex { get; set; } = 2;
    public string Passes { get; set; } = "3";
    public string Threads { get; set; } = Math.Clamp(Environment.ProcessorCount - 1, 1, 256).ToString(CultureInfo.InvariantCulture);
    public string MemoryMb { get; set; } = "256";
    public string Duration { get; set; } = "";
    public string UpperTangentError { get; set; } = "0";
    public bool BakeMorphs { get; set; } = true;
    public bool FkContinuity { get; set; } = true;
    public string ExpressionPath { get; set; } = "";
    public string MorphMapPath { get; set; } = "";
    private bool isRunning;
    public bool IsRunning { get => isRunning; set { isRunning = value; Notify(); Notify(nameof(IsIdle)); Notify(nameof(CanConvert)); Notify(nameof(ConvertButtonText)); } }
    public bool IsIdle => !IsRunning;
    public bool CanConvert => IsIdle && Jobs.Count > 0;
    public bool IsQueueEmpty => Jobs.Count == 0;
    public string QueueCountText => L.F("queue.fileCount", Jobs.Count);
    public string PendingText => L.F("queue.pending", Jobs.Count);
    public string ConvertButtonText => IsRunning ? L.T("action.converting") : L.T("action.convert");
    public string CoreStatus => HasCoreRuntime ? L.T("core.ready") : L.T("core.configure");
    public bool HasCoreRuntime => File.Exists(CorePath) && new[] { "VmdConverterCore.Shared.dll", "VmdConverterCore.Hps.dll", "UnityHps.Core.dll", "UnityHps.Fbx.dll" }.All(n => File.Exists(Path.Combine(Path.GetDirectoryName(CorePath) ?? "", n)));
    public Brush CoreStatusBrush => new SolidColorBrush(HasCoreRuntime ? Color.FromRgb(33, 117, 86) : Color.FromRgb(155, 102, 33));
    private LocalizedText statusText = new("status.ready");
    public string StatusText => statusText.ToString();
    public void SetStatus(string id, params object?[] arguments) { statusText = new(id, arguments); Notify(nameof(StatusText)); }
    public void SetStatusMessage(string message) { statusText = LocalizedText.Literal(message); Notify(nameof(StatusText)); }
    private LocalizedText progressText = new("");
    public string ProgressText => progressText.ToString();
    public void SetProgress(string id, params object?[] arguments) { progressText = new(id, arguments); Notify(nameof(ProgressText)); }
    private double progressValue;
    public double ProgressValue { get => progressValue; set { progressValue = value; Notify(); } }
    private string logText = "";
    public string LogText { get => logText; set { logText = value; Notify(); } }
    private bool showLog;
    public bool ShowLog { get => showLog; set { showLog = value; Notify(); } }
    public LanguageChoice[] Languages { get; } = [new("system"), .. L.Instance.AvailableLocales.Select(locale => new LanguageChoice(locale.Id, locale.Name))];
    public int LanguageIndex
    {
        get => Math.Max(0, Array.FindIndex(Languages, item => item.Value == L.Instance.Preference));
        set { if (value < 0 || value >= Languages.Length || value == LanguageIndex) return; L.Instance.SetLanguage(Languages[value].Value); }
    }
    private string page = "workspace";
    public bool IsWorkspacePage => page == "workspace";
    public bool IsSettingsPage => page == "settings";
    public bool IsAboutPage => page == "about";
    public string PageTitle => L.T(page switch { "settings" => "nav.settings", "about" => "nav.about", _ => "app.name" });
    public void SetPage(string value)
    {
        page = value; Notify(nameof(PageTitle));
        Notify(nameof(IsWorkspacePage)); Notify(nameof(IsSettingsPage)); Notify(nameof(IsAboutPage));
    }
    public string AppVersion => L.F("about.version", typeof(WorkspaceViewModel).Assembly.GetName().Version?.ToString(3) ?? "1.0.2");
    public string CoreBuild
    {
        get
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "build-manifest.json")));
                return L.F("about.coreRevision", doc.RootElement.GetProperty("coreRevision").GetString());
            }
            catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or UnauthorizedAccessException) { return "VMD-Converter-Core"; }
        }
    }
    private LocalizedText settingsFeedback = new("");
    public string SettingsFeedback => settingsFeedback.ToString();
    public void SetSettingsFeedback(string id) { settingsFeedback = new(id); Notify(nameof(SettingsFeedback)); }
    public void SetSettingsError(string message) { settingsFeedback = LocalizedText.Literal(message); Notify(nameof(SettingsFeedback)); }
    public WorkspaceViewModel()
    {
        L.Instance.PropertyChanged += (_, _) =>
        {
            foreach (var mode in OutputModes.Concat(TargetKinds).Concat(Coordinates)) mode.RefreshLanguage();
            foreach (var language in Languages) language.RefreshLanguage();
            foreach (var mode in IkMode.All) mode.RefreshLanguage();
            foreach (var job in Jobs) job.RefreshLanguage();
            // Refresh translated views only. Rebinding selectors can invoke setters with side effects,
            // such as applying the motion-wide IK default over individual bone overrides.
            foreach (var property in new[] { nameof(LanguageIndex), nameof(IkInfo), nameof(QueueCountText),
                nameof(PendingText), nameof(ConvertButtonText), nameof(CoreStatus), nameof(StatusText), nameof(ProgressText),
                nameof(PageTitle), nameof(SettingsFeedback), nameof(AppVersion), nameof(CoreBuild) }) Notify(property);
        };
        Jobs.CollectionChanged += (_, _) =>
        {
        Notify(nameof(IsQueueEmpty)); Notify(nameof(QueueCountText)); Notify(nameof(PendingText)); Notify(nameof(CanConvert));
        if (IsIdle) { SetStatus(Jobs.Count == 0 ? "status.queueCleared" : "status.motionsAdded"); SetProgress("queue.pending", Jobs.Count); }
        };
    }

    public void Changed(string name) => Notify(name);
    public void AppendLog(string line)
    {
        var next = LogText + line + Environment.NewLine;
        LogText = next.Length > 80000 ? next[^60000..] : next;
    }

    public ConversionOptions Snapshot()
    {
        static double Number(string text, string label)
        {
            if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return value;
            throw new ArgumentException(L.F("error.invalidNumber", label));
        }
        static int Integer(string text, string label)
        {
            if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) return value;
            throw new ArgumentException(L.F("error.integerRequired", label));
        }
        return new()
        {
            Language = L.Instance.Preference, CorePath = CorePath.Trim(), PmxPath = PmxPath.Trim(), TargetIndex = TargetIndex, TargetPath = TargetPath.Trim(),
            OutputKind = SelectedMode.Value, OutputDirectory = OutputDirectory.Trim(), SampleRate = SampleRate,
            PositionScale = Number(PositionScale, L.T("field.positionScale")), Coordinate = CoordinateIndex,
            Passes = Integer(Passes, L.T("field.solverPasses")), Threads = Integer(Threads, L.T("field.threadCount")), MemoryMb = Integer(MemoryMb, L.T("field.cacheBudget")),
            Duration = string.IsNullOrWhiteSpace(Duration) ? null : Number(Duration, L.T("field.duration")), UpperTangentError = Number(UpperTangentError, L.T("field.upperTangentError")),
            BakeMorphs = BakeMorphs, FkContinuity = FkContinuity,
            ExpressionPath = ExpressionPath.Trim(), MorphMapPath = MorphMapPath.Trim()
        };
    }

    private static string FindCore()
    {
        var packaged = Path.Combine(AppContext.BaseDirectory, "Core", "VmdConverterCore.exe");
        if (File.Exists(packaged)) return packaged;
        for (var parent = new DirectoryInfo(AppContext.BaseDirectory); parent != null; parent = parent.Parent)
        {
            var path = Path.Combine(parent.FullName, "artifacts", "desktop", "Core", "VmdConverterCore.exe");
            if (File.Exists(path)) return path;
        }
        return packaged;
    }

    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VMD2Anim-Neo", "settings.json");
    public void SaveSettings(string? path = null)
    {
        var options = Snapshot();
        // Keep the bundled model portable when the app folder moves or is upgraded.
        if (options.PmxPath.Equals(BundledPmxPath, StringComparison.OrdinalIgnoreCase)) options = options with { PmxPath = "" };
        path = Path.GetFullPath(path ?? SettingsPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(options, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, true);
    }
    public void LoadSettings(string? path = null)
    {
        path ??= SettingsPath;
        if (!File.Exists(path)) return;
        try
        {
            var o = JsonSerializer.Deserialize<ConversionOptions>(File.ReadAllText(path));
            if (o == null) return;
            L.Instance.SetLanguage(o.Language);
            if (File.Exists(o.CorePath)) CorePath = o.CorePath;
            PmxPath = string.IsNullOrWhiteSpace(o.PmxPath) ? BundledPmxPath : o.PmxPath;
            TargetIndex = Math.Clamp(o.TargetIndex, 0, 3); TargetPath = o.TargetPath;
            SelectedMode = OutputModes.FirstOrDefault(m => m.Value == o.OutputKind && (TargetIndex != 0 || m.Value == "humanoid-ik")) ?? OutputModes[0];
            OutputDirectory = o.OutputDirectory; SampleRate = SampleRates.Contains(o.SampleRate) ? o.SampleRate : 30;
            PositionScale = o.PositionScale.ToString(CultureInfo.InvariantCulture); CoordinateIndex = Math.Clamp(o.Coordinate, 0, 3);
            Passes = o.Passes.ToString(CultureInfo.InvariantCulture); Threads = o.Threads.ToString(CultureInfo.InvariantCulture);
            MemoryMb = o.MemoryMb.ToString(CultureInfo.InvariantCulture); Duration = o.Duration?.ToString(CultureInfo.InvariantCulture) ?? "";
            UpperTangentError = o.UpperTangentError.ToString(CultureInfo.InvariantCulture); BakeMorphs = o.BakeMorphs;
            FkContinuity = o.FkContinuity; ExpressionPath = o.ExpressionPath; MorphMapPath = o.MorphMapPath;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { AppendLog(L.F("error.settingsLoad", e.Message)); }
    }
}
