namespace Frunner.Core;

/// <summary>
/// Where Frunner keeps its own data (settings, indexes, usage history). FRUNNER_DATA_DIR redirects it, so a clean
/// instance can run next to the real one (README screenshots, experiments); unset = %LOCALAPPDATA%.
/// </summary>
public static class FrunnerPaths
{
    public static string LocalAppData
    {
        get
        {
            var o = Environment.GetEnvironmentVariable("FRUNNER_DATA_DIR");
            return string.IsNullOrWhiteSpace(o) ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : o;
        }
    }
}
