namespace MacDock.Core.MenuBar;

/// <summary>
/// Data e hora da barra de menu em pt-BR, no formato curto do macOS: "seg. 14 de dez. 10:42".
/// Nomes fixos (não dependem do ICU/NLS da máquina, que variam entre versões do Windows).
/// </summary>
public static class MenuBarClock
{
    private static readonly string[] ShortDays = { "dom.", "seg.", "ter.", "qua.", "qui.", "sex.", "sáb." };
    private static readonly string[] LongDays =
        { "domingo", "segunda-feira", "terça-feira", "quarta-feira", "quinta-feira", "sexta-feira", "sábado" };
    private static readonly string[] ShortMonths =
        { "jan.", "fev.", "mar.", "abr.", "mai.", "jun.", "jul.", "ago.", "set.", "out.", "nov.", "dez." };
    private static readonly string[] LongMonths =
    {
        "janeiro", "fevereiro", "março", "abril", "maio", "junho",
        "julho", "agosto", "setembro", "outubro", "novembro", "dezembro",
    };

    /// <summary>Texto da barra: dia da semana e mês abreviados, dia sem zero à esquerda, hora 24 h.</summary>
    public static string Format(DateTime t) =>
        $"{ShortDays[(int)t.DayOfWeek]} {t.Day} de {ShortMonths[t.Month - 1]} {t.Hour:00}:{t.Minute:00}";

    /// <summary>Dica do relógio: "segunda-feira, 14 de dezembro de 2026".</summary>
    public static string FormatLong(DateTime t) =>
        $"{LongDays[(int)t.DayOfWeek]}, {t.Day} de {LongMonths[t.Month - 1]} de {t.Year}";

    /// <summary>
    /// Tempo até a próxima virada de minuto (entre 0 exclusivo e 60 s inclusivo). O relógio agenda um
    /// único timer com esse intervalo, em vez de checar a hora a cada segundo.
    /// </summary>
    public static TimeSpan DelayToNextMinute(DateTime now)
    {
        long rest = now.Ticks % TimeSpan.TicksPerMinute;
        return TimeSpan.FromTicks(TimeSpan.TicksPerMinute - rest);
    }
}
