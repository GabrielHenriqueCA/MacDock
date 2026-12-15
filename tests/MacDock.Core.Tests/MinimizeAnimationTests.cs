using MacDock.Core.Shell;

namespace MacDock.Core.Tests;

public class MinimizeAnimationTests
{
    [Theory]
    [InlineData(true, 1, true)]
    [InlineData(true, 0, false)]    // sistema já sem animação: nada a desligar
    [InlineData(false, 1, false)]   // gênio desligado: comportamento atual
    [InlineData(true, null, false)] // leitura falhou: não mexe
    public void DesligaAnimacaoDoSistema_SoComGenioLigadoEAnimacaoAtiva(bool genio, int? atual, bool esperado)
        => Assert.Equal(esperado, MinimizeAnimationPolicy.ShouldSuppress(genio, atual));

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(1, 1, null)]       // já está no original
    [InlineData(0, 0, null)]
    [InlineData(null, 0, null)]    // nada salvo
    [InlineData(7, 0, null)]       // salvo inválido (arquivo editado) não é aplicado
    [InlineData(-1, 0, null)]
    [InlineData(1, null, 1)]       // leitura atual falhou: devolve o salvo assim mesmo
    public void ValorDevolvido_EhOOriginalSalvoValidoEDiferenteDoAtual(int? salvo, int? atual, int? esperado)
        => Assert.Equal(esperado, MinimizeAnimationPolicy.ValueToRestore(salvo, atual));

    [Fact]
    public void Abertura_SemArquivo_NaoFazNada()
        => Assert.Equal(new StartupRecovery(false, null), MinimizeAnimationPolicy.OnStartup(false, 1, 0));

    [Fact]
    public void Abertura_DepoisDeCair_DevolveOOriginalEApaga()
        => Assert.Equal(new StartupRecovery(true, 1), MinimizeAnimationPolicy.OnStartup(true, 1, 0));

    [Fact]
    public void Abertura_ArquivoIlegivel_SoApaga()
        => Assert.Equal(new StartupRecovery(true, null), MinimizeAnimationPolicy.OnStartup(true, null, 0));
}
