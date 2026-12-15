using MacDock.Core.Dock;
using MacDock.Core.Icons;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

public class RecycleBinStateTests
{
    private const string Full = @"%SystemRoot%\System32\imageres.dll,-54";
    private const string Empty = @"%SystemRoot%\System32\imageres.dll,-55";

    [Fact]
    public void IconeCheio_NaoVazia() => Assert.False(RecycleBinService.IsEmptyFromIcons(Full, Full));

    [Fact]
    public void IconeVazio_Vazia() => Assert.True(RecycleBinService.IsEmptyFromIcons(Empty, Full));

    [Fact]
    public void SemDados_Null() => Assert.Null(RecycleBinService.IsEmptyFromIcons(null, Full));
}
