using System.Security.Principal;

namespace Frunner.Tests;

static class Elevation
{
    public static bool IsAdmin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
}

/// <summary>Yönetici olarak çalışmıyorsa atlanır (MFT okuma testleri).</summary>
public sealed class AdminFactAttribute : FactAttribute
{
    public AdminFactAttribute() { if (!Elevation.IsAdmin) Skip = "Yönetici yetkisi gerekiyor"; }
}

/// <summary>Yönetici olarak çalışıyorsa atlanır (yetkisiz davranış testleri).</summary>
public sealed class NonAdminFactAttribute : FactAttribute
{
    public NonAdminFactAttribute() { if (Elevation.IsAdmin) Skip = "Yönetici olmayan oturum gerekiyor"; }
}
