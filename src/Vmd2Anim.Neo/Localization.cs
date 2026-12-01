using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Markup;

namespace Vmd2Anim.Neo;

public sealed class LocaleDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Readme { get; init; }
    public required Dictionary<string, string> Strings { get; init; }
}

public sealed class LanguageChoice(string value, string? name = null) : INotifyPropertyChanged
{
    public string Value { get; } = value;
    public string Label => name ?? L.T("language.system");
    public override string ToString() => Label;
    public event PropertyChangedEventHandler? PropertyChanged;
    public void RefreshLanguage() => PropertyChanged?.Invoke(this, new(nameof(Label)));
}

// Store IDs and arguments until display time so status messages also change language.
public sealed class LocalizedText
{
    private readonly string? id;
    private readonly object?[] arguments;
    private readonly string? literal;

    public LocalizedText(string id, params object?[] arguments)
    {
        this.id = id;
        this.arguments = arguments;
    }

    private LocalizedText(string literal, bool _) { this.literal = literal; arguments = []; }
    public static LocalizedText Literal(string text) => new(text, true);
    public override string ToString() => id == null ? literal! : id.Length == 0 ? "" : L.F(id, arguments);
}

public sealed class L : INotifyPropertyChanged
{
    public const string DefaultLanguage = "en-US";
    public static L Instance { get; } = new();
    private readonly Dictionary<string, LocaleDefinition> locales = new(StringComparer.OrdinalIgnoreCase);
    private string preference = "system";
    private string language;

    private L()
    {
        const string prefix = "Vmd2Anim.Neo.Locales.";
        var assembly = typeof(L).Assembly;
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            var locale = JsonSerializer.Deserialize<LocaleDefinition>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new InvalidOperationException($"Empty locale resource: {resource}");
            if (resource != prefix + locale.Id + ".json" || CultureInfo.GetCultureInfo(locale.Id).Name != locale.Id ||
                string.IsNullOrWhiteSpace(locale.Name) || string.IsNullOrWhiteSpace(locale.Readme) ||
                System.IO.Path.GetFileName(locale.Readme) != locale.Readme)
                throw new InvalidOperationException($"Invalid locale metadata: {resource}");
            locales.Add(locale.Id, locale);
        }
        if (!locales.ContainsKey(DefaultLanguage)) throw new InvalidOperationException("Default locale is missing.");
        AvailableLocales = locales.Values.OrderBy(l => l.Id == DefaultLanguage ? 0 : 1).ThenBy(l => l.Id, StringComparer.Ordinal).ToArray();
        language = Resolve("system", CultureInfo.CurrentUICulture);
    }

    public IReadOnlyList<LocaleDefinition> AvailableLocales { get; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Preference => preference;
    public string Language => language;
    public string Readme => locales[language].Readme;
    public string this[string id] => id.Length == 0 ? "" : locales[language].Strings.GetValueOrDefault(id)
        ?? locales[DefaultLanguage].Strings.GetValueOrDefault(id)
        ?? throw new KeyNotFoundException($"Unknown localization string ID: {id}");
    public static string T(string id) => Instance[id];
    public static string F(string id, params object?[] arguments) => string.Format(CultureInfo.CurrentCulture, T(id), arguments);

    private string? CanonicalLanguage(string? value)
    {
        if (string.Equals(value, "en", StringComparison.OrdinalIgnoreCase)) value = DefaultLanguage;
        return value != null && locales.TryGetValue(value, out var locale) ? locale.Id : null;
    }

    public static string ResolveLanguage(string? preference, CultureInfo systemCulture) => Instance.Resolve(preference, systemCulture);
    private string Resolve(string? preference, CultureInfo systemCulture)
    {
        if (CanonicalLanguage(preference) is { } manual) return manual;
        if (CanonicalLanguage(systemCulture.Name) is { } exact) return exact;
        return AvailableLocales.FirstOrDefault(l =>
            CultureInfo.GetCultureInfo(l.Id).TwoLetterISOLanguageName == systemCulture.TwoLetterISOLanguageName)?.Id ?? DefaultLanguage;
    }

    public void SetLanguage(string? value)
    {
        preference = CanonicalLanguage(value) ?? "system";
        language = Resolve(preference, CultureInfo.CurrentUICulture);
        PropertyChanged?.Invoke(this, new("Item[]"));
    }
}

// Bind to the language source so open pages update without losing queue or focus.
public sealed class LocExtension(string id) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{id}]") { Source = L.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
