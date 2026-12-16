using Frunner.Launcher.Platform;
using Frunner.Launcher.Settings;

namespace Frunner.Tests;

public sealed class ServiceInstallTests
{
    [Theory]
    [InlineData(null, true, true)]    // otomatik + kurulu: servis
    [InlineData(null, false, false)]  // otomatik + kurulu değil: seçili klasörler
    [InlineData(false, true, true)]   // hızlı servis seçili + kurulu
    [InlineData(false, false, false)] // hızlı servis seçili ama kurulu değil: servis yok, seçili klasörler
    [InlineData(true, true, false)]   // seçili klasörler seçili: servis denenmez
    [InlineData(true, false, false)]
    public void ShouldUseService_FollowsInstallAndChoice(bool? foldersOnly, bool installed, bool expected) =>
        Assert.Equal(expected, ServiceInstall.ShouldUseService(foldersOnly, installed));

    [Fact]
    public void IsInstalled_UnknownServiceIsNotInstalled() =>
        Assert.False(ServiceInstall.IsInstalled("FrunnerIndexYokBoyleBirServis" + Guid.NewGuid().ToString("N")));

    [Fact]
    public void FoldersOnly_DefaultsToAutomatic_AndNullIsNotWrittenAsAChoice()
    {
        Assert.Null(new AppSettings().FoldersOnly);
    }
}
