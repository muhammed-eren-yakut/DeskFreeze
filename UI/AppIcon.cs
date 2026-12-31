using System.Reflection;

namespace DeskFreeze.UI;

internal static class AppIcon
{
    private const string ResourceName = "DeskFreeze.Assets.deskfreeze.ico";
    private static readonly Lazy<Icon> CachedIcon = new(LoadIcon);

    public static Icon Get() => CachedIcon.Value;

    private static Icon LoadIcon()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream(ResourceName);
            if (stream is not null)
            {
                return new Icon(stream);
            }

            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                var extracted = Icon.ExtractAssociatedIcon(exePath);
                if (extracted is not null)
                {
                    return extracted;
                }
            }
        }
        catch (Exception ex)
        {
            Program.LogError("AppIcon.LoadIcon", ex);
        }

        return SystemIcons.Application;
    }
}
