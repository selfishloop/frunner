namespace Frunner.Launcher.Native;

public static class FolderDefaults
{
    /// <summary>
    /// "Seçili klasörler" modunda varsayılan olarak içi taranmayan klasör ADLARI (her derinlikte). Yalnızca üretilen/önbellek klasörleri: aranan şey olmaz,
    /// ama yüz binlerce kayıt ekler (bir node_modules tek başına 50-100 bin dosya). Klasörün kendisi bulunur. Ayarlardan düzenlenir; MFT servisi kullanmaz.
    /// </summary>
    public static readonly IReadOnlyList<string> ExcludedNames =
        ["node_modules", ".git", ".svn", ".hg", "__pycache__", ".venv", "venv", ".idea", ".vs", ".gradle", ".next", ".nuget", "bower_components"];
}
