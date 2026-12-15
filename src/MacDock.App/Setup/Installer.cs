using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MacDock.Core.Native;
using MacDock.Core.Setup;
using MacDock.Core.Shell;
using Microsoft.Win32;

namespace MacDock.App.Setup;

/// <summary>
/// Instalador de dois cliques embutido no próprio MacDock.exe: fora da pasta de instalação, oferece
/// instalar (copia o exe, atalho no Menu Iniciar, entrada em Configurações > Apps, tudo em HKCU);
/// com --desinstalar, devolve a barra do Windows e remove tudo. Decisões puras em <see cref="InstallPlan"/>.
/// </summary>
internal static class Installer
{
    private const string Title = "MacDock";

    /// <summary>true quando a instalação/desinstalação cuidou da execução e o app deve encerrar.</summary>
    public static bool HandleStartup(string[] args)
    {
        string? exe = Environment.ProcessPath;
        bool silent = args.Any(a => a.Equals("--silencioso", StringComparison.OrdinalIgnoreCase));
        switch (InstallPlan.Decide(exe, args, InstallPlan.InstallFolder))
        {
            case StartupAction.OfferInstall:
                RunInstall(exe!, silent);
                return true;
            case StartupAction.Uninstall:
                RunUninstall(silent, args.Any(a => a.Equals("--apagar-dados", StringComparison.OrdinalIgnoreCase)));
                return true;
            default:
                return false;
        }
    }

    /// <summary>Abre o desinstalador num processo separado (usado pelo menu da bandeja).</summary>
    public static void LaunchUninstaller()
    {
        string exe = File.Exists(InstallPlan.InstalledExe) ? InstallPlan.InstalledExe : Environment.ProcessPath ?? InstallPlan.InstalledExe;
        Process.Start(new ProcessStartInfo(exe, InstallPlan.UninstallFlag) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }

    // ------------------------------------------------------------------ instalar

    private static void RunInstall(string sourceExe, bool silent)
    {
        bool update = File.Exists(InstallPlan.InstalledExe);
        if (!silent && !AskInstall(update)) return;
        try
        {
            CloseRunningInstances();
            string folder = InstallPlan.InstallFolder;
            string dest = InstallPlan.InstalledExe;
            Directory.CreateDirectory(folder);
            CopyWithRetry(sourceExe, dest);
            DeleteFileW(dest + ":Zone.Identifier"); // sem a marca de "baixado da internet" na cópia instalada
            RemoveLegacyLeftovers(folder);
            CreateShortcut(InstallPlan.ShortcutPath, dest, folder);
            RegisterUninstall(dest, folder);
            Log.Write($"[instalador] {(update ? "atualizado" : "instalado")} em {folder} (versão {Version})");
            Process.Start(new ProcessStartInfo(dest) { UseShellExecute = true, WorkingDirectory = folder });
        }
        catch (Exception ex)
        {
            Log.Write("[instalador] falha: " + ex);
            if (!silent)
                MessageBox.Show("Não foi possível instalar o MacDock:\n\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>--teste-instalador: mostra a janela de instalação e sai sem instalar nem mexer em nada.</summary>
    public static void PreviewAskInstall()
    {
        bool update = File.Exists(InstallPlan.InstalledExe);
        bool answer = AskInstall(update);
        Log.Write($"[teste-instalador] janela fechada (resposta={(answer ? "instalar" : "cancelar")}); nada foi instalado");
    }

    private static bool AskInstall(bool update)
    {
        var win = new Window
        {
            Title = "Instalar o MacDock",
            Icon = AppIcon.Frame(32),
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Topmost = true,
            ShowInTaskbar = true,
        };
        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 18), MaxWidth = 460 };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        var logo = new Image { Source = AppIcon.Frame(64), Width = 64, Height = 64, Margin = new Thickness(0, 0, 14, 0) };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        header.Children.Add(logo);
        header.Children.Add(new TextBlock
        {
            Text = update ? "Atualizar o MacDock?" : "Instalar o MacDock?",
            FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
        });
        stack.Children.Add(header);
        stack.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
            Text = (update ? "O MacDock já instalado será fechado e substituído por esta versão (" + Version + ").\n\n" : "") +
                   "Ele é instalado só para a sua conta, sem pedir administrador, com atalho no Menu Iniciar. " +
                   "Depois de instalar, o Dock abre sozinho.",
        });
        stack.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xCE)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0xC0, 0x60)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 16),
            Child = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "Atenção: o MacDock esconde a barra de tarefas do Windows enquanto estiver aberto. " +
                       "Para desfazer, use o ícone do MacDock na bandeja (Esconder a barra do Windows ou Sair do MacDock) " +
                       "ou desinstale em Configurações > Apps > MacDock.",
            },
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = update ? "Atualizar" : "Instalar", IsDefault = true, MinWidth = 96, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 96, Padding = new Thickness(12, 4, 12, 4) };
        ok.Click += (_, _) => win.DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        stack.Children.Add(buttons);
        win.Content = stack;
        win.Loaded += (_, _) => ok.Focus();
        return win.ShowDialog() == true;
    }

    private static void CopyWithRetry(string source, string dest)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                File.Copy(source, dest, overwrite: true);
                return;
            }
            catch (IOException) when (i < 20)
            {
                Thread.Sleep(300); // o exe antigo pode demorar a liberar o arquivo depois de sair
            }
        }
    }

    private static void RemoveLegacyLeftovers(string folder)
    {
        foreach (string f in Directory.EnumerateFiles(folder).Where(InstallPlan.IsLegacyLeftover))
        {
            try { File.Delete(f); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("[instalador] não apagou " + f + ": " + ex.Message); }
        }
    }

    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");

    private static void CreateShortcut(string lnkPath, string target, string workDir)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
        var link = (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(ClsidShellLink, throwOnError: true)!)!;
        try
        {
            link.SetPath(target);
            link.SetWorkingDirectory(workDir);
            link.SetDescription("MacDock, Dock estilo macOS");
            link.SetIconLocation(target, 0);
            int hr = ((IPersistFile)link).Save(lnkPath, true);
            if (hr != 0) Marshal.ThrowExceptionForHR(hr);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    private static void RegisterUninstall(string exe, string folder)
    {
        using var key = Registry.CurrentUser.CreateSubKey(InstallPlan.UninstallKeyPath);
        key.SetValue("DisplayName", "MacDock");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", InstallPlan.Publisher);
        key.SetValue("DisplayIcon", exe + ",0");
        key.SetValue("InstallLocation", folder);
        key.SetValue("UninstallString", InstallPlan.UninstallString(exe));
        key.SetValue("QuietUninstallString", InstallPlan.UninstallString(exe) + " --silencioso");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", InstallPlan.EstimatedSizeKb(new FileInfo(exe).Length), RegistryValueKind.DWord);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
    }

    internal static string Version
    {
        get
        {
            var asm = Assembly.GetEntryAssembly() ?? typeof(Installer).Assembly;
            return InstallPlan.DisplayVersion(
                asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
                asm.GetName().Version);
        }
    }

    // ------------------------------------------------------------------ desinstalar

    private static void RunUninstall(bool silent, bool deleteData)
    {
        if (!silent && MessageBox.Show(
                "Desinstalar o MacDock?\n\nA barra de tarefas do Windows volta ao normal.",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        var problems = new List<string>();
        void Try(string what, Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                problems.Add(what + ": " + ex.Message);
                Log.Write($"[desinstalar] {what}: {ex}");
            }
        }

        Try("fechar o MacDock", CloseRunningInstances);
        Try("devolver a barra do Windows", () => new NativeTaskbar(NativeTaskbar.DefaultStatePath).RestoreVisible());
        Try("iniciar com o Windows", StartupRegistration.Unregister);
        Try("atalho do Menu Iniciar", () => { if (File.Exists(InstallPlan.ShortcutPath)) File.Delete(InstallPlan.ShortcutPath); });
        Try("registro em Configurações > Apps", () => Registry.CurrentUser.DeleteSubKeyTree(InstallPlan.UninstallKeyPath, throwOnMissingSubKey: false));

        var data = InstallPlan.DataFolders.Where(Directory.Exists).ToList();
        if (data.Count > 0 && !silent)
            deleteData = MessageBox.Show(
                "Apagar também as configurações e o cache do MacDock?\n\n" + string.Join("\n", data),
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        if (deleteData)
            foreach (string d in data) Try("apagar " + d, () => Directory.Delete(d, recursive: true));
        else
            Log.Write($"[desinstalar] barra do Windows: ABM_GETSTATE={NativeTaskbar.GetState()}; configurações mantidas");

        if (!silent)
            MessageBox.Show(problems.Count == 0
                    ? "MacDock desinstalado. A barra do Windows está de volta."
                    : "MacDock desinstalado, com avisos:\n\n" + string.Join("\n", problems),
                Title, MessageBoxButton.OK, problems.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);

        ScheduleFolderRemoval();
    }

    /// <summary>A pasta tem o próprio exe em uso: um cmd separado espera este processo sair e apaga.</summary>
    private static void ScheduleFolderRemoval()
    {
        string folder = InstallPlan.InstallFolder;
        if (!Directory.Exists(folder) || !InstallPlan.IsSafeFolderToRemove(folder, InstallPlan.InstallFolder)) return;
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), InstallPlan.RemoveFolderCommand(folder, InstallPlan.InstallFolder))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        Process.Start(psi);
    }

    // ------------------------------------------------------------------ comum

    /// <summary>
    /// Pede para o MacDock em execução sair de forma limpa (evento nomeado; ele devolve a barra ao sair).
    /// Versões antigas sem o evento, ou que não respondem, são encerradas à força se forem a cópia
    /// instalada; a próxima abertura recupera o estado da barra pelo native-taskbar.json.
    /// </summary>
    private static void CloseRunningInstances()
    {
        int self = Environment.ProcessId;
        var others = Process.GetProcessesByName("MacDock").Where(p => p.Id != self).ToList();
        if (others.Count == 0) return;

        if (EventWaitHandle.TryOpenExisting(InstallPlan.QuitEventName, out var quit))
            using (quit) quit.Set();

        var deadline = DateTime.UtcNow.AddSeconds(8);
        foreach (var p in others)
        {
            int left = (int)Math.Max(0, (deadline - DateTime.UtcNow).TotalMilliseconds);
            if (p.WaitForExit(left)) continue;
            if (!IsInstalledCopy(p)) continue;
            Log.Write($"[instalador] MacDock {p.Id} não saiu; encerrando");
            try
            {
                p.Kill();
                p.WaitForExit(3000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private static bool IsInstalledCopy(Process p)
    {
        try
        {
            string? path = p.MainModule?.FileName;
            return path != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(InstallPlan.InstalledExe), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool DeleteFileW(string path);
}
