using System.Globalization;
using System.Text.Json;

namespace Marshal.Plugins.Bundles;

/// <summary>Reads the text of a setting as its declared type.</summary>
internal static class PluginSettingValue
{
    /// <summary>The typed value, or null when <paramref name="text"/> does not have the type.</summary>
    public static JsonElement? Parse(PluginSettingType type, string? text) => type switch
    {
        PluginSettingType.Text when text is not null => JsonSerializer.SerializeToElement(text),
        PluginSettingType.Number when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number) => JsonSerializer.SerializeToElement(number),
        PluginSettingType.WholeNumber when long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer) => JsonSerializer.SerializeToElement(integer),
        PluginSettingType.Flag when text is "true" or "false" => JsonSerializer.SerializeToElement(text == "true"),
        _ => null,
    };

    /// <summary>The type in an error message.</summary>
    public static string Describe(PluginSettingType type) => type switch
    {
        PluginSettingType.Text => "text",
        PluginSettingType.Number => "a number",
        PluginSettingType.WholeNumber => "a whole number",
        _ => "true or false",
    };
}
