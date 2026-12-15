using MacDock.Core.Dock;
using MacDock.Core.Icons;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

public class NativeTaskbarAndStartupTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 3)]
    [InlineData(3, 3)]
    public void EstadoEscondido_LigaAutohideEPreservaTopo(int original, int expected)
        => Assert.Equal(expected, NativeTaskbar.HiddenState(original));

    [Theory]
    [InlineData(@"C:\Perfil\AppData\Local\Programs\MacDock\MacDock.exe", true)]
    [InlineData(@"C:\proj\src\MacDock.App\bin\Release\net8.0-windows10.0.22621.0\MacDock.exe", false)]
    [InlineData("", false)]
    public void SoRegistraPastaInstalada(string path, bool expected)
        => Assert.Equal(expected, StartupRegistration.IsInstalledPath(path));

    [Fact]
    public void ComandoComAspas() => Assert.Equal("\"C:\\a b\\MacDock.exe\"", StartupRegistration.CommandFor(@"C:\a b\MacDock.exe"));
}
