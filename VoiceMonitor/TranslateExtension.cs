using System.Globalization;
using System.Resources;
using System.Windows.Markup;

namespace VoiceMonitor;

[MarkupExtensionReturnType(typeof(string))]
public sealed class TranslateExtension(string key) : MarkupExtension
{
    private static readonly ResourceManager Resources = new("VoiceMonitor.Strings", typeof(TranslateExtension).Assembly);

    internal static string Get(string key) =>
        Resources.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException($"Missing UI string: {key}");

    public override object ProvideValue(IServiceProvider serviceProvider) => Get(key);
}
