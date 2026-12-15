using MacDock.Core.Notifications;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

public class TitleBadgeParserTests
{
    [Theory]
    [InlineData("(3) WhatsApp", 3)]
    [InlineData("(12) Caixa de entrada - Gmail", 12)]
    [InlineData("  (7) YouTube - Google Chrome", 7)]
    [InlineData("[5] Discord", 5)]
    [InlineData("(99+) Teams", 99)]
    [InlineData("(150) Gmail", 150)]
    [InlineData("Caixa de entrada (12)", 12)]
    [InlineData("Caixa de entrada (12) - fulano@exemplo.com - Gmail", 12)]
    [InlineData("Inbox (4) - Outlook", 4)]
    [InlineData("Mensagens (2) | Web", 2)]
    public void Conta_padroes_comuns(string title, int expected) =>
        Assert.Equal(expected, TitleBadgeParser.Parse(title));

    [Theory]
    [InlineData("Telegram (3)", "Telegram", 3)]
    [InlineData("Slack (10) - Workspace", "Slack", 10)]
    [InlineData("Projeto - Slack (2)", "Slack", 2)]
    [InlineData("telegram (5)", "Telegram", 5)]
    public void Nome_do_app_seguido_de_numero(string title, string app, int expected) =>
        Assert.Equal(expected, TitleBadgeParser.Parse(title, app));

    [Theory]
    [InlineData("Windows 11 (64 bits)", null)]
    [InlineData("Arquivo (1).txt", null)]
    [InlineData("Arquivo (1).txt - Bloco de Notas", "Bloco de Notas")]
    [InlineData("Nova pasta (2)", "Explorador de Arquivos")]
    [InlineData("Documento (3) - Word", "Word")]
    [InlineData("Filme (2024)", null)]
    [InlineData("Relatório (2024) - Excel", "Excel")]
    [InlineData("(0) Gmail", null)]
    [InlineData("(3)", null)]
    [InlineData("(12345) Gmail", null)]
    [InlineData("Gmail", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("Telegram (3)", null)]             // sem o nome do app não aceita "Nome (N)"
    [InlineData("Telegrama (3)", "Telegram")]       // prefixo diferente do nome
    [InlineData("Entradas (3)", null)]              // palavra parecida não conta
    [InlineData("Página 2 de 10 (rascunho)", null)]
    public void Recusa_falsos_positivos(string? title, string? app) =>
        Assert.Equal(0, TitleBadgeParser.Parse(title, app));
}

public class BadgeStateTests
{
    [Theory]
    [InlineData(0, false, null, false, false)]
    [InlineData(0, true, null, true, true)]
    [InlineData(1, false, "1", false, true)]
    [InlineData(99, false, "99", false, true)]
    [InlineData(100, false, "99+", false, true)]
    [InlineData(5000, true, "99+", false, true)]
    public void Texto_ponto_e_99_mais(int count, bool attention, string? text, bool dot, bool visible)
    {
        var s = new BadgeState(count, attention);
        Assert.Equal(text, s.Text);
        Assert.Equal(dot, s.IsDot);
        Assert.Equal(visible, s.IsVisible);
    }

    [Fact]
    public void Chave_do_visual_agrupa_igual()
    {
        Assert.Equal("99+", new BadgeState(120, false).VisualKey);
        Assert.Equal("99+", new BadgeState(400, true).VisualKey);
        Assert.Equal("•", new BadgeState(0, true).VisualKey);
        Assert.Equal("", BadgeState.None.VisualKey);
    }

    [Fact]
    public void Combine_pega_maior_e_ou_da_atencao()
    {
        var c = BadgeState.Combine(new BadgeState(3, false), new BadgeState(1, true));
        Assert.Equal(new BadgeState(3, true), c);
    }
}

public class BadgeTrackerTests
{
    private static readonly IntPtr W1 = new(101), W2 = new(102), W3 = new(103);

    [Fact]
    public void Varias_janelas_do_mesmo_app_pegam_a_maior_contagem()
    {
        var t = new BadgeTracker();
        Assert.True(t.SetTitleCount(W1, "mail", 12));
        Assert.True(t.SetTitleCount(W2, "mail", 12));
        Assert.True(t.SetTitleCount(W3, "mail", 3));
        Assert.Equal(12, t.Get("mail").Count); // não soma 27
    }

    [Fact]
    public void Contagem_zerada_some()
    {
        var t = new BadgeTracker();
        t.SetTitleCount(W1, "mail", 4);
        Assert.True(t.SetTitleCount(W1, "mail", 0));
        Assert.False(t.Get("mail").IsVisible);
        Assert.Equal(0, t.WindowCount);
        Assert.False(t.SetTitleCount(W1, "mail", 0)); // nada mudou
    }

    [Fact]
    public void Atencao_vira_ponto_e_some_ao_focar()
    {
        var t = new BadgeTracker();
        Assert.True(t.SetAttention(W1, "chat", true));
        Assert.True(t.Get("chat").IsDot);
        Assert.True(t.Focus("chat"));
        Assert.False(t.Get("chat").IsVisible);
        Assert.False(t.Focus("chat"));
    }

    [Fact]
    public void Focar_um_app_nao_limpa_outro()
    {
        var t = new BadgeTracker();
        t.SetAttention(W1, "chat", true);
        t.SetAttention(W2, "mail", true);
        t.Focus("chat");
        Assert.False(t.Get("chat").IsVisible);
        Assert.True(t.Get("mail").IsDot);
    }

    [Fact]
    public void Focar_nao_apaga_contagem_do_titulo()
    {
        var t = new BadgeTracker();
        t.SetTitleCount(W1, "mail", 5);
        t.SetAttention(W1, "mail", true);
        t.Focus("mail");
        var s = t.Get("mail");
        Assert.Equal(5, s.Count);
        Assert.False(s.Attention);
    }

    [Fact]
    public void Contagem_tem_prioridade_sobre_o_ponto()
    {
        var t = new BadgeTracker();
        t.SetAttention(W1, "mail", true);
        t.SetTitleCount(W2, "mail", 2);
        var s = t.Get("mail");
        Assert.Equal("2", s.Text);
        Assert.False(s.IsDot);
    }

    [Fact]
    public void Notificacoes_somem_ao_focar_e_voltam_com_nova()
    {
        var t = new BadgeTracker();
        Assert.True(t.SetNotificationCounts(new Dictionary<string, int> { ["chat"] = 2 }));
        Assert.Equal(2, t.Get("chat").Count);
        Assert.True(t.Focus("chat"));
        Assert.Equal(0, t.Get("chat").Count);
        t.SetNotificationCounts(new Dictionary<string, int> { ["chat"] = 3 });
        Assert.Equal(1, t.Get("chat").Count); // só a nova
    }

    [Fact]
    public void Notificacao_dispensada_ajusta_o_visto()
    {
        var t = new BadgeTracker();
        t.SetNotificationCounts(new Dictionary<string, int> { ["chat"] = 3 });
        t.Focus("chat");
        t.SetNotificationCounts(new Dictionary<string, int> { ["chat"] = 1 }); // usuário limpou 2 na Central
        t.SetNotificationCounts(new Dictionary<string, int> { ["chat"] = 2 }); // chegou 1 nova
        Assert.Equal(1, t.Get("chat").Count);
    }

    [Fact]
    public void Notificacoes_ausentes_zeram()
    {
        var t = new BadgeTracker();
        t.SetNotificationCounts(new Dictionary<string, int> { ["chat"] = 2, ["mail"] = 1 });
        Assert.True(t.SetNotificationCounts(new Dictionary<string, int> { ["mail"] = 1 }));
        Assert.False(t.Get("chat").IsVisible);
        Assert.Equal(1, t.Get("mail").Count);
        Assert.False(t.SetNotificationCounts(new Dictionary<string, int> { ["mail"] = 1 }));
    }

    [Fact]
    public void Fontes_diferentes_nao_somam()
    {
        var t = new BadgeTracker();
        t.SetTitleCount(W1, "mail", 4);
        t.SetNotificationCounts(new Dictionary<string, int> { ["mail"] = 2 });
        Assert.Equal(4, t.Get("mail").Count);
        Assert.Equal(4, t.CountFrom(BadgeSource.Title, "mail"));
        Assert.Equal(2, t.CountFrom(BadgeSource.Notifications, "mail"));
    }

    [Fact]
    public void Janelas_fechadas_saem()
    {
        var t = new BadgeTracker();
        t.SetTitleCount(W1, "mail", 4);
        t.SetAttention(W2, "chat", true);
        Assert.True(t.RetainWindows(new HashSet<IntPtr> { W2 }));
        Assert.False(t.Get("mail").IsVisible);
        Assert.True(t.Get("chat").IsDot);
        Assert.True(t.RemoveWindow(W2));
        Assert.False(t.Get("chat").IsVisible);
    }

    [Fact]
    public void Icone_com_varios_apps_junta_os_badges()
    {
        var t = new BadgeTracker();
        t.SetTitleCount(W1, "aumid:a", 3);
        t.SetAttention(W2, "exe:b", true);
        Assert.Equal(new BadgeState(3, true), t.Get(new[] { "aumid:a", "exe:b", "nada" }));
    }

    [Fact]
    public void Chave_ignora_maiusculas()
    {
        var t = new BadgeTracker();
        t.SetTitleCount(W1, "EXE:C:\\App.exe", 2);
        Assert.Equal(2, t.Get("exe:c:\\app.exe").Count);
        t.SetAttention(W1, "exe:c:\\app.exe", true);
        Assert.True(t.Focus("Exe:C:\\APP.EXE"));
    }
}

public class NotificationAppMatcherTests
{
    [Fact]
    public void Casa_por_aumid()
    {
        var app = new AppIdentity("Claude_pzs8sxrjxfjjc!Claude", null);
        Assert.True(NotificationAppMatcher.Matches("claude_pzs8sxrjxfjjc!claude", "Outro nome", app, "Claude"));
    }

    [Fact]
    public void Casa_aumid_de_caminho_pelo_exe()
    {
        var app = new AppIdentity(null, @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe");
        Assert.True(NotificationAppMatcher.Matches(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe", null, app, null));
    }

    [Fact]
    public void Nao_casa_exe_hospedeiro()
    {
        var app = new AppIdentity(null, @"C:\Windows\System32\ApplicationFrameHost.exe");
        Assert.False(NotificationAppMatcher.Matches(@"{X}\ApplicationFrameHost.exe", null, app, null));
    }

    [Fact]
    public void Casa_por_nome_quando_nao_ha_aumid()
    {
        var app = new AppIdentity(null, @"C:\Apps\Slack\slack.exe");
        Assert.True(NotificationAppMatcher.Matches("com.squirrel.slack.slack", "Slack", app, "slack"));
        Assert.False(NotificationAppMatcher.Matches("Windows.SystemToast.LowDisk", "Configurações de armazenamento", app, "Slack"));
    }

    [Theory]
    [InlineData("Windows.SystemToast.LowDisk", null)]
    [InlineData(@"{GUID}\pasta\app.exe", "app.exe")]
    [InlineData("app.exe", null)]
    public void Exe_do_aumid_de_caminho(string aumid, string? exe) =>
        Assert.Equal(exe, NotificationAppMatcher.ExeFromPathAumid(aumid));
}
