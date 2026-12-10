namespace Vmd2Anim.Neo;

public sealed record SourceIkBone(int Index, string Name, string EnglishName)
{
    public string Key => string.IsNullOrWhiteSpace(Name) ? EnglishName : Name;
    public string Label => string.IsNullOrWhiteSpace(EnglishName) || EnglishName == Name ? Key : $"{Key} ({EnglishName})";
}

// Keep selector identity stable as bindings subscribe and unsubscribe.
public sealed class IkMode(string value, string stringId) : System.ComponentModel.INotifyPropertyChanged
{
    public string Value { get; } = value;
    public string StringId { get; } = stringId;
    public string Label => L.T(StringId);
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public void RefreshLanguage() => PropertyChanged?.Invoke(this, new(null));
    public override string ToString() => Label;
    public static IReadOnlyList<IkMode> All { get; } = [new("vmd", "ik.followVmd"), new("on", "ik.forceOn"), new("off", "ik.forceOff")];
}

public sealed class SourceIkSwitch(SourceIkBone bone) : Observable
{
    public SourceIkBone Bone { get; } = bone;
    public string Label => Bone.Label;
    private IkMode mode = IkMode.All[0];
    public IkMode Mode { get => mode; set { mode = value; Notify(); } }
}
