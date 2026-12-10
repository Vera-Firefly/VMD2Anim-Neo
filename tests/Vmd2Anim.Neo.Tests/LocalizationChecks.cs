using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Vmd2Anim.Neo;

internal static class LocalizationChecks
{
    public static void Run(Action<bool, string> check)
    {
        var locales = L.Instance.AvailableLocales;
        var english = locales.Single(l => l.Id == "en-US");
        var chinese = locales.Single(l => l.Id == "zh-CN");
        var assembly = typeof(L).Assembly;
        foreach (var locale in locales)
        {
            using var stream = assembly.GetManifestResourceStream($"Vmd2Anim.Neo.Locales.{locale.Id}.json")!;
            using var document = JsonDocument.Parse(stream);
            var strings = document.RootElement.GetProperty("strings").EnumerateObject().ToArray();
            check(CultureInfo.GetCultureInfo(locale.Id).Name == locale.Id && !string.IsNullOrWhiteSpace(locale.Name) &&
                !string.IsNullOrWhiteSpace(locale.Readme) && Path.GetFileName(locale.Readme) == locale.Readme &&
                document.RootElement.GetProperty("id").GetString() == locale.Id,
                $"Locale metadata and embedded filename agree: {locale.Id}");
            check(strings.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() == strings.Length &&
                strings.All(p => Regex.IsMatch(p.Name, @"^[a-z][a-zA-Z0-9]*(\.[a-z][a-zA-Z0-9]*)+$") &&
                    !string.IsNullOrWhiteSpace(p.Value.GetString())) &&
                locale.Strings.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(english.Strings.Keys),
                $"Locale has unique stable String IDs, complete keys and nonempty text: {locale.Id}");
            foreach (var (id, value) in locale.Strings)
            {
                _ = CompositeFormat.Parse(value);
                var reference = CompositeFormat.Parse(english.Strings[id]);
                if (CompositeFormat.Parse(value).MinimumArgumentCount != reference.MinimumArgumentCount ||
                    !Placeholders(value).SequenceEqual(Placeholders(english.Strings[id])))
                    throw new Exception($"Incompatible format arguments: {locale.Id}/{id}");
            }
            check(true, $"Locale composite formats preserve argument indexes and specifiers: {locale.Id}");
            check(strings.All(p => !p.Value.GetString()!.Contains('\u00b7')),
                $"Locale text contains no middle-dot separators or decoration: {locale.Id}");
            var modes = locale.Strings.Where(p => p.Key.StartsWith("output.", StringComparison.Ordinal) && p.Key != "output.followGlobal").ToArray();
            check(modes.Length == 9 && modes.All(p => !p.Value.Contains('\u00b7') && p.Value.Contains(" (") && p.Value.EndsWith(')')),
                $"Animation output labels use parentheses: {locale.Id}");
        }

        var original = L.Instance.Preference;
        try
        {
            L.Instance.SetLanguage("EN-us");
            check(L.Instance.Preference == "en-US" && L.Instance.Readme == english.Readme, "Manual locale IDs are canonicalized and select the locale guide");
            L.Instance.SetLanguage("en");
            check(L.Instance.Preference == "en-US", "Legacy English preference migrates to en-US");
            L.Instance.SetLanguage("unsupported");
            check(L.Instance.Preference == "system" &&
                L.ResolveLanguage("system", CultureInfo.GetCultureInfo("en-GB")) == "en-US" &&
                L.ResolveLanguage("system", CultureInfo.GetCultureInfo("zh-TW")) == "zh-CN" &&
                L.ResolveLanguage("system", CultureInfo.GetCultureInfo("ja-JP")) == "en-US",
                "Unknown preferences follow system language with regional and English fallbacks");

            L.Instance.SetLanguage("zh-CN");
            const string fallbackId = "status.ready";
            var translated = chinese.Strings[fallbackId];
            try
            {
                chinese.Strings.Remove(fallbackId);
                check(L.T(fallbackId) == english.Strings[fallbackId], "Missing translation falls back to English by String ID");
            }
            finally { chinese.Strings[fallbackId] = translated; }
            var rejected = false;
            try { _ = L.T("missing.stringId"); }
            catch (KeyNotFoundException) { rejected = true; }
            check(rejected, "Unknown String IDs cannot silently become display text");

            var vm = new WorkspaceViewModel();
            var motion = new MotionJob(Path.Combine(Path.GetTempPath(), "localization.vmd"));
            vm.Jobs.Add(motion);
            vm.SetStatus("status.converting", "sample.vmd");
            vm.SetProgress("progress.converting", 2, 4, 1);
            vm.SetSettingsFeedback("settings.saved");
            motion.SetDetail("motion.resultDetail", 30, 8, 1.5);
            var before = new[] { vm.StatusText, vm.ProgressText, vm.SettingsFeedback, motion.Detail };
            var vmChanges = new HashSet<string?>();
            var motionChanges = new HashSet<string?>();
            vm.PropertyChanged += (_, e) => vmChanges.Add(e.PropertyName);
            motion.PropertyChanged += (_, e) => motionChanges.Add(e.PropertyName);
            L.Instance.SetLanguage("en-US");
            var after = new[] { vm.StatusText, vm.ProgressText, vm.SettingsFeedback, motion.Detail };
            check(before.Zip(after).All(pair => pair.First != pair.Second) &&
                vm.StatusText == L.F("status.converting", "sample.vmd") &&
                vm.ProgressText == L.F("progress.converting", 2, 4, 1) &&
                motion.Detail == L.F("motion.resultDetail", 30, 8, 1.5) &&
                vmChanges.IsSupersetOf([nameof(vm.StatusText), nameof(vm.ProgressText), nameof(vm.SettingsFeedback)]) &&
                motionChanges.Contains(nameof(motion.Detail)),
                "Stored status, progress, feedback and motion details translate live and notify bindings");
            check(locales.All(locale => vm.Languages.Single(choice => choice.Value == locale.Id).Label == locale.Name) &&
                vm.Languages.All(choice => choice.ToString() == choice.Label),
                "Language selector displays native names from locale metadata");
            vm.SetStatusMessage("External Core diagnostic"); vm.SetSettingsError("External file error");
            L.Instance.SetLanguage("zh-CN");
            check(vm.StatusText == "External Core diagnostic" && vm.SettingsFeedback == "External file error",
                "External diagnostics remain literal during language changes");
        }
        finally { L.Instance.SetLanguage(original); }

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !Directory.Exists(Path.Combine(root.FullName, "src", "Vmd2Anim.Neo"))) root = root.Parent;
        if (root == null) throw new DirectoryNotFoundException("Cannot locate repository for localization checks.");
        var owned = new[] { "src", "tests", "scripts", "docs", ".github" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root.FullName, folder), "*", SearchOption.AllDirectories))
            .Concat([Path.Combine(root.FullName, "README.md")])
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj") &&
                new[] { ".cs", ".xaml", ".csproj", ".json", ".md", ".ps1", ".yml", ".yaml", ".manifest" }.Contains(Path.GetExtension(path)))
            .ToArray();
        foreach (var path in owned)
        {
            var text = File.ReadAllText(path);
            var localized = path.EndsWith(".zh-CN.md", StringComparison.OrdinalIgnoreCase) ||
                Path.GetDirectoryName(path) == Path.Combine(root.FullName, "src", "Vmd2Anim.Neo", "Locales");
            if (!localized && Regex.IsMatch(text, @"\p{IsCJKUnifiedIdeographs}|\p{IsCJKUnifiedIdeographsExtensionA}"))
                throw new Exception($"Non-language file contains Chinese: {path}");
            if (Path.GetExtension(path) is not (".cs" or ".xaml") || !path.StartsWith(Path.Combine(root.FullName, "src"))) continue;
            var references = Regex.Matches(text, "(?:L\\.[TF]\\(|Set(?:Status|Progress|Detail|SettingsFeedback)\\()\"([^\"]+)\"|local:Loc '([^']+)'", RegexOptions.CultureInvariant)
                .Select(match => match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);
            foreach (var id in references.Where(id => id.Length != 0))
                if (!english.Strings.ContainsKey(id)) throw new Exception($"Unknown source String ID {id}: {path}");
        }
        check(true, "Source localization references resolve and non-language files contain no Chinese");
    }

    private static string[] Placeholders(string text) => Regex.Matches(text, @"(?<!\{)\{(\d+)(?:,[^}:]+)?(:[^}]+)?\}(?!\})")
        .Select(match => match.Groups[1].Value + match.Groups[2].Value).Distinct().Order(StringComparer.Ordinal).ToArray();
}
