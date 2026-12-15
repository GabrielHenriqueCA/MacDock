using System.Text.RegularExpressions;

namespace MacDock.Core.Notifications;

/// <summary>
/// Lê a contagem de não lidas do título da janela, de forma conservadora. Aceita só:
/// <list type="bullet">
/// <item>"(3) Nome": número entre parênteses no começo do título (WhatsApp Web, YouTube, Discord, Teams).</item>
/// <item>"Caixa de entrada (12)", "Inbox (12)": palavra de caixa de mensagens seguida do número.</item>
/// <item>"Nome (3)": só quando o trecho antes do número é o próprio nome do app (ex.: "Telegram (3)").</item>
/// </list>
/// Recusa o resto: "Windows 11 (64 bits)" (não é só número), "Arquivo (1).txt" (não termina no parêntese),
/// "Nova pasta (2)" no Explorer (não é o nome do app nem caixa de entrada), "(0) X" e números acima de 4 dígitos.
/// Nunca guarda o título: devolve só o número.
/// </summary>
public static class TitleBadgeParser
{
    private const int MaxDigits = 4;

    // "(3) Nome", "(99+) Nome". Exige texto depois (não aceita título que é só "(3)").
    private static readonly Regex Leading = new(@"^\s*[\(\[](\d{1,4})\+?[\)\]]\s+\S", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Palavra de caixa de mensagens + "(N)" fechando o trecho (fim do título ou antes de " - ", " | ", " – ", " — ", " · ").
    private static readonly Regex InboxWord = new(
        @"(?:^|[\s\-|·–—:])(?:caixa de entrada|entrada|inbox|mensagens|messages|notificações|notifications|não lidas|unread|chats?|conversas)\s*\((\d{1,4})\+?\)(?=\s*$|\s+[-|·–—:]\s)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Trecho que termina em "(N)", para comparar o prefixo com o nome do app.
    private static readonly Regex TrailingCount = new(@"^(.+?)\s*\((\d{1,4})\+?\)$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly string[] Separators = { " - ", " | ", " – ", " — ", " · " };

    /// <summary>Contagem achada no título (0 = nenhuma).</summary>
    /// <param name="title">Título da janela.</param>
    /// <param name="appName">Nome do app no Dock (habilita o padrão "Nome (3)"). Opcional.</param>
    public static int Parse(string? title, string? appName = null)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 512) return 0;

        var m = Leading.Match(title);
        if (m.Success) return ToCount(m.Groups[1].Value);

        m = InboxWord.Match(title);
        if (m.Success) return ToCount(m.Groups[1].Value);

        if (string.IsNullOrWhiteSpace(appName)) return 0;
        string name = appName.Trim();
        foreach (string segment in title.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var t = TrailingCount.Match(segment);
            if (t.Success && string.Equals(t.Groups[1].Value.Trim(), name, StringComparison.OrdinalIgnoreCase))
                return ToCount(t.Groups[2].Value);
        }
        return 0;
    }

    private static int ToCount(string digits) =>
        digits.Length <= MaxDigits && int.TryParse(digits, out int n) && n > 0 ? n : 0;
}
