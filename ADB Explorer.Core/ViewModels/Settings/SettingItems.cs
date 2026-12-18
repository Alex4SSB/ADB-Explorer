using System.Linq.Expressions;
using System.Reflection;

namespace ADB_Explorer.ViewModels;

/// <summary>A tinted settings card, for settings that need care.</summary>
public enum SettingCardAppearance
{
    Caution,
    Danger,
}

public enum SettingHeaderAlignment
{
    Left,
    Center,
}

public abstract class SettingsBase : ObservableObject
{
    public BaseAction[] Commands { get; protected set; } = [];
}

public abstract class AbstractGroup : SettingsBase
{
    public List<AbstractSetting> Children { get; set; } = [];
}

public class SettingsGroup : AbstractGroup
{
    public string Name { get; set; }

    /// <summary>The group's icon, in whatever form the UI draws (an AppIcon by default).</summary>
    public object? IconContent { get; set; }

    public SettingsGroup(string name, List<AbstractSetting> children, object? icon = null)
    {
        Name = name;
        Children = children;
        IconContent = icon;
    }
}

/// <summary>One settings card, bound to a property of <see cref="CoreData.Settings"/> by reflection.</summary>
public abstract class AbstractSetting : SettingsBase
{
    protected readonly PropertyInfo? valueProp;
    protected readonly PropertyInfo? visibleProp;
    protected PropertyInfo? enabledProp;

    protected static AppSettingsBase Settings => CoreData.Settings;

    public string Description { get; private set; }

    /// <summary>Whether the settings search finds this card: by its text, or by an option of its combo box.</summary>
    public bool Matches(string query)
        => Description.Contains(query, StringComparison.OrdinalIgnoreCase)
        || (this is IEnumSetting combo && combo.Options.Any(o => o.Name.Contains(query, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The card's icon, in whatever form the UI draws (an AppIcon by default).</summary>
    public object? IconContent { get; set; }

    public SettingHeaderAlignment HeaderAlignment { get; protected set; }

    public string? Info { get; init; }

    public SettingCardAppearance? CardAppearance { get; init; }

    /// <summary>
    /// When set, the settings card is enabled only while this boolean settings property is <see langword="true"/>.
    /// </summary>
    public PropertyInfo? EnableWhen
    {
        init => enabledProp = value;
    }

    /// <summary>Whether the card shows: its visibility property is true, non-zero or non-empty.</summary>
    public bool IsShown
    {
        get
        {
            if (visibleProp is null)
                return true;

            return visibleProp.GetValue(Settings) switch
            {
                bool boolValue => boolValue,
                Enum enumValue => Convert.ToInt32(enumValue) != 0,
                string text => !string.IsNullOrEmpty(text),
                _ => true,
            };
        }
    }

    public bool IsEnabled
    {
        get
        {
            if (enabledProp is null)
                return true;

            return enabledProp.GetValue(Settings) is true;
        }
    }

    protected AbstractSetting(PropertyInfo? valueProp, string description, PropertyInfo? visibleProp = null, object? icon = null, params BaseAction[] commands)
    {
        this.visibleProp = visibleProp;
        this.valueProp = valueProp;
        Description = description;
        Commands = commands;
        IconContent = icon;

        Settings.PropertyChanged += Settings_PropertyChanged;
    }

    protected virtual void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == visibleProp?.Name)
            OnPropertyChanged(nameof(IsShown));

        if (e.PropertyName == enabledProp?.Name)
            OnPropertyChanged(nameof(IsEnabled));
    }

    public static PropertyInfo ExtractPropertyInfo<T>(Expression<Func<T>> expr)
    {
        if (expr?.Body is MemberExpression { Member: PropertyInfo info })
            return info;

        throw new ArgumentException("The expression must select a property.", nameof(expr));
    }
}

/// <summary>A setting bound to a value property, which raises <c>Value</c> changes when it changes.</summary>
public abstract class ValueSetting : AbstractSetting
{
    protected ValueSetting(PropertyInfo valueProp, string description, PropertyInfo? visibleProp = null, object? icon = null, params BaseAction[] commands)
        : base(valueProp, description, visibleProp, icon, commands)
    { }

    protected virtual string ValuePropertyName => "Value";

    protected override void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        base.Settings_PropertyChanged(sender, e);

        if (e.PropertyName == valueProp?.Name)
            OnValueChanged();
    }

    protected virtual void OnValueChanged() => OnPropertyChanged(ValuePropertyName);
}

public class InfoSetting : AbstractSetting
{
    /// <summary>The header's font in the UI's own type, or <see langword="null"/> for the default.</summary>
    public object? FontFamily { get; set; }

    public int FontSize { get; set; }

    public string AltText { get; set; }

    public InfoSetting(string description, object? icon = null, object? fontFamily = null, int fontSize = 14, string? altText = null, SettingHeaderAlignment headerAlignment = SettingHeaderAlignment.Left)
        : base(null, description, icon: icon)
    {
        FontFamily = fontFamily;
        FontSize = fontSize;
        AltText = altText ?? "";
        HeaderAlignment = headerAlignment;
    }
}

public class LongDescriptionSetting(string description, string altText, object? icon = null)
    : AbstractSetting(null, description, null, icon)
{
    public string AltText { get; set; } = altText;
}

public class MultiLinkSetting(string description, List<LinkSetting> links, object? icon = null, LinkSetting? headerLink = null)
    : AbstractSetting(null, description, icon: icon)
{
    public List<LinkSetting> Links { get; set; } = links;

    /// <summary>A link shown in the card's header, such as the licence the listed links share.</summary>
    public LinkSetting? HeaderLink { get; } = headerLink;
}

public class LinkSetting : AbstractSetting
{
    private readonly Func<string>? _resolveFilePath;

    /// <summary>Opens a link; the UI can replace it (the Windows app honors a chosen browser).</summary>
    public static Action<LinkSetting> Opener { get; set; } = DefaultOpen;

    public Uri Url { get; set; }

    public string AltText { get; set; }

    /// <summary>The local path the link opens, if it's a file or folder link.</summary>
    public string? FilePath => _resolveFilePath?.Invoke() ?? (Url.IsFile ? Url.LocalPath : null);

    public BaseAction Command => new(() => true, () =>
    {
        try
        {
            Opener(this);
        }
        catch
        {
            // Broken shell association or missing path — never crash from a settings link.
        }
    });

    public string ToolTip => FilePath ?? Url.ToString();

    public LinkSetting(string description, Uri url, object? icon = null, string? altText = null, Func<string>? resolveFilePath = null)
        : base(null, description, icon: icon)
    {
        _resolveFilePath = resolveFilePath;
        Url = url;
        AltText = altText ?? "";
    }

    private static void DefaultOpen(LinkSetting link)
    {
        if (link.FilePath is { } path)
            PlatformServices.Shell.OpenFolder(path);
        else
            PlatformServices.Shell.OpenWithDefaultApp(link.Url.ToString());
    }
}

public class NumericSetting : ValueSetting
{
    public int Value
    {
        get => (int)(valueProp!.GetValue(Settings) ?? 0);
        set => valueProp!.SetValue(Settings, value);
    }

    public int MinValue { get; }

    public int MaxValue { get; }

    public string Unit { get; }

    public NumericSetting(Expression<Func<int>> propertyExpr,
                          string description,
                          int minValue = int.MinValue,
                          int maxValue = int.MaxValue,
                          string unit = "",
                          PropertyInfo? visibleProp = null,
                          object? icon = null,
                          params BaseAction[] commands)
        : base(ExtractPropertyInfo(propertyExpr), description, visibleProp, icon, commands)
    {
        Unit = unit;
        MinValue = minValue;
        MaxValue = maxValue;
    }
}

public class BoolSetting : ValueSetting
{
    public bool Value
    {
        get => (bool)(valueProp!.GetValue(Settings) ?? false);
        set
        {
            valueProp!.SetValue(Settings, value);
            OnPropertyChanged(nameof(Label));
        }
    }

    public string Label => Value ? Strings.Resources.S_SETTINGS_ACTIVE : Strings.Resources.S_SETTINGS_INACTIVE;

    public BoolSetting(Expression<Func<bool>> propertyExpr, string description, PropertyInfo? visibleProp = null, object? icon = null, params BaseAction[] commands)
        : base(ExtractPropertyInfo(propertyExpr), description, visibleProp, icon, commands)
    { }

    protected override void OnValueChanged()
    {
        base.OnValueChanged();
        OnPropertyChanged(nameof(Label));
    }
}

public class TextboxSetting : ValueSetting
{
    public string Value
    {
        get => (string)valueProp!.GetValue(Settings)!;
        set => valueProp!.SetValue(Settings, value);
    }

    public TextboxSetting(Expression<Func<string>> propertyExpr, string description, PropertyInfo? visibleProp = null, object? icon = null, params BaseAction[] commands)
        : base(ExtractPropertyInfo(propertyExpr), description, visibleProp, icon, commands)
    { }
}

/// <summary>A setting picked from a fixed list of enum values.</summary>
public interface IEnumSetting
{
    string Description { get; }

    object? IconContent { get; }

    IEnumerable<EnumComboboxItem> Options { get; }

    /// <summary>The selected option, as the combo box binds it.</summary>
    EnumComboboxItem? SelectedOption { get; set; }
}

public class SimpleComboSetting<T> : ValueSetting, IEnumSetting
{
    public T Value
    {
        get => (T)valueProp!.GetValue(Settings)!;
        set => valueProp!.SetValue(Settings, value);
    }

    public IEnumerable<EnumComboboxItem> Options { get; } = [];

    public EnumComboboxItem? SelectedOption
    {
        get => Options.FirstOrDefault(o => Equals(o.Key, Value));
        set
        {
            if (value?.Key is T key)
                Value = key;
        }
    }

    public SimpleComboSetting(Expression<Func<T>> propertyExpr, string description, IEnumerable<EnumComboboxItem> options, PropertyInfo? visibleProp = null, object? icon = null, params BaseAction[] commands)
        : base(ExtractPropertyInfo(propertyExpr), description, visibleProp, icon, commands)
    {
        Options = options;
    }

    protected override void OnValueChanged()
    {
        base.OnValueChanged();
        OnPropertyChanged(nameof(SelectedOption));
    }
}

/// <summary>A setting picked from a list of values of any type, such as the UI language.</summary>
public interface IComboSetting
{
    string Description { get; }

    object? IconContent { get; }

    BaseAction[] Commands { get; }

    IEnumerable<object?> ItemsSource { get; }

    object? SelectedItem { get; set; }

    string? AltLabel { get; }
}

public class ComboSetting<T> : ValueSetting, IComboSetting
{
    public T Value
    {
        get => (T)valueProp!.GetValue(Settings)!;
        set => valueProp!.SetValue(Settings, value);
    }

    public IEnumerable<T> Options { get; } = [];

    public ObservableProperty<string>? ObservableAltLabel { get; }

    public string? AltLabel { get; private set; }

    public IEnumerable<object?> ItemsSource => Options.Cast<object?>();

    public object? SelectedItem
    {
        get => Value;
        set
        {
            if (value is T item)
                Value = item;
        }
    }

    protected override void OnValueChanged()
    {
        base.OnValueChanged();
        OnPropertyChanged(nameof(SelectedItem));
    }

    public ComboSetting(Expression<Func<T>> propertyExpr, string description, IEnumerable<T> options, ObservableProperty<string>? altLabel = null, object? icon = null, params BaseAction[] commands)
        : base(ExtractPropertyInfo(propertyExpr), description, null, icon, commands)
    {
        Options = options;
        ObservableAltLabel = altLabel;

        if (ObservableAltLabel is null)
            return;

        ObservableAltLabel.PropertyChanged += (_, e) =>
        {
            AltLabel = e.NewValue;
            OnPropertyChanged(nameof(AltLabel));
        };

        AltLabel = ObservableAltLabel.Value;
    }
}

public class EnumComboboxItem : ObservableObject
{
    private readonly PropertyInfo? _visibleProp;

    public Enum Key { get; set; }

    public string Name { get; set; }

    public bool IsEnabled
    {
        get
        {
            if (_visibleProp == null)
                return true;

            return _visibleProp.GetValue(CoreData.Settings) switch
            {
                bool value => value,
                string text => !string.IsNullOrEmpty(text),
                _ => true,
            };
        }
    }

    public EnumComboboxItem(Enum key, string name, PropertyInfo? visibleProp = null)
    {
        Key = key;
        Name = name;
        _visibleProp = visibleProp;

        CoreData.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == _visibleProp?.Name)
                OnPropertyChanged(nameof(IsEnabled));
        };
    }

    public override string ToString() => Name;
}
