#if DEBUG
using System.ComponentModel;
using System.Reflection;

namespace ADB_Explorer.Services;

/// <summary>Both apps' debug pipe "setting" command: reads or sets any app setting by its property name.</summary>
public static class DebugSettings
{
    /// <summary>"Name value" sets the setting and answers its previous value; "Name" alone answers its value.</summary>
    public static string Run(string arg)
    {
        var parts = arg.Split(' ', 2, StringSplitOptions.TrimEntries);
        var property = CoreData.Settings.GetType().GetProperty(parts[0], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (property is null || !property.CanWrite)
            return $"error: no setting {parts[0]}";

        var previous = $"{property.GetValue(CoreData.Settings)}";
        if (parts.Length < 2)
            return previous;

        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        var converter = TypeDescriptor.GetConverter(type);
        if (!converter.CanConvertFrom(typeof(string)))
            return $"error: {type.Name} can't be set from text";

        property.SetValue(CoreData.Settings, converter.ConvertFromInvariantString(parts[1]));

        return previous;
    }
}
#endif
