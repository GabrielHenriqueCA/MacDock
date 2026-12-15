# Estado do MacDock

Atualizado em 2026-12-13 (rodada 3b: instalador de dois cliques).

## Feito

### Rodada 1
- Solução `MacDock.sln`: `src/MacDock.Core`, `src/MacDock.App`, `tests/MacDock.Core.Tests`.
- Enumeração e filtro de janelas, identidade por AUMID/exe, ícones 256 px, SetWinEventHook,
  leitura dos fixados, ampliação macOS, vidro via Windows.UI.Composition, menu, arrastar, bandeja.

### Rodada 2
- **Ícones uniformes** (`IconNormalizer` no Core, `IconTiles` no App): recorte da margem
  transparente; bloco quadrado vira squircle (superelipse n=5); demais ícones vão sobre placa.
- **Dock menor:** `IconSize` padrão 42 (settings v1 com 48 migra para 42).
- **Launchpad** (`LaunchpadWindow`, `AppsCatalog`): `shell:AppsFolder` via IEnumShellItems, filtro de
  desinstaladores/ajuda/links, ordenação pt-BR, páginas 7x5, busca, ícones em thread STA.
- **Seletor de janelas** (`WindowPicker`): miniaturas ao vivo com DwmRegisterThumbnail.
- **Menus estilo macOS** (`App.xaml`): fundo escuro arredondado, submenu Opções ›.
- **Sincronizar fixados:** FileSystemWatcher em `User Pinned\TaskBar` (cria/renomeia adiciona, apaga remove).
- **Barra nativa desativada** (`NativeTaskbar`): ABM_SETSTATE autohide + SW_HIDE em Shell_TrayWnd e
  Shell_SecondaryTrayWnd, re-esconde quando o Explorer mostra de novo; estado original em
  `%APPDATA%\MacDock\native-taskbar.json`, restaurado ao sair, em exceção não tratada e na próxima abertura.
- **AppBar** (`AppBar`): reserva a faixa do Dock na área de trabalho.
- **Tela cheia** (`FullscreenDetector` + ABN_FULLSCREENAPP): esconde Dock e vidro quando a janela da
  frente cobre o monitor principal (vídeo, jogo).
- **Iniciar com o Windows** (`StartupRegistration`): HKCU Run `MacDock`, só fora de `bin\`/`obj\`.
  Instalação em `%LOCALAPPDATA%\Programs\MacDock` (publish ReadyToRun).
- **Otimização:** estado da Lixeira lido do registro (SHQueryRecycleBin custava ~140 ms por varredura),
  GC não concorrente, TieredPGO, só recursos pt-BR/en.
- 91 testes xUnit passando.

### Rodada 2b (pedido: "sem a divisão do Windows" e Launchpad só com apps instalados)
- Settings v3: `ReserveScreenSpace=false`, `AutoHide=true` (migração de v2). Área de trabalho = tela inteira.
- Ocultar automático (`DockWindow.AutoHide.cs` + `DockOverlap` no Core): a cada 120 ms checa se a janela
  da frente (retângulo visível do DWM) cobre o painel; desce em 0,18 s após 350 ms; borda de baixo traz
  de volta. Toggle na bandeja.
- Launchpad: filtro de apps instalados (sem ::{CLSID}, .msc, cmd/python/node, ferramentas da pasta do
  Windows exceto Gerenciador de Tarefas, atualizadores, atalhos com alvo inexistente). 156 → 111 itens.
  Fundo com papel de parede desfocado (SPI_GETDESKWALLPAPER, 640 px, BlurEffect 48).
- Verificado: work area 0,0,1920,1080; janela maximizada de teste escondeu o Dock e ele voltou ao fechar
  (prints); `--teste-launchpad` mostra a grade com fundo desfocado; 108 testes passando.

### Rodada 2c (fluidez e otimização), medido com --teste-fluidez
- Monitor de teste é 360 Hz. Janela layered do WPF limita a ~186 fps; custo é o pipeline do WPF
  (~3 ms de CPU por quadro), não a cópia da janela (teste com janela opaca: 350 fps, mesma CPU/quadro).
- Dock: janela só do tamanho do Dock (704 DIPs em vez de 1920), ícones posicionados por MatrixTransform
  (sem layout por quadro), geometrias da sombra reaproveitadas, ícones novos extraídos em thread STA de
  fundo (extração custava 15 a 70 ms na UI), esconder automático no vsync (antes timer de 15 ms).
  Resultado: 0 travadas >25 ms (antes 1 por varredura), CPU na ampliação ~57% de um núcleo (antes ~63%).
- Launchpad: janela opaca (antes layered 1920x1080) com fade sobre foto da tela (BitBlt), cloak até o 1º
  quadro, sem DropShadow por rótulo (~140 efeitos), desfoque do papel de parede
  feito uma vez em 480 px. Troca de página: 83 → 167 fps, travadas 29 → 4.
- `MaxFps` em settings (0 = sem limite). Ocioso: 0,5% de um núcleo, 68 MB privados.

### Rodada 2d (correções pedidas)
- Edge maximizado escondia o Dock: (1) sem faixa reservada, maximizada cobre o monitor e o
  FullscreenDetector achava que era tela cheia; agora maximizada com WS_CAPTION não conta; (2) ocultar
  automático desligado por padrão (settings v4). Verificado: janela maximizada de teste mantém o Dock;
  janela sem borda em tela cheia esconde e ele volta.
- Launchpad mostrava só a página 1: BitmapCache do WPF só guarda a parte dentro da janela; removido.
  Host das páginas virou Canvas. Verificado páginas 2 e 4 (111 apps = 4 páginas, sem página vazia).
  Troca de página: ~300 fps.

### Rodada 2e (ícones rápidos, volta do vídeo, início com o Windows)
- Ícones do Launchpad: cache em disco (`%LOCALAPPDATA%\MacDock\icones\launchpad\*.png`, nome muda com a
  data do .exe e o tema), 2 a 4 threads STA, ordem das páginas, carga antecipada 1,5 s depois do Dock
  abrir. Medido: 111 ícones em 1153 ms sem cache e 37 ms com cache. PNGs de apps desinstalados são apagados.
- Volta do vídeo: evento EVENT_OBJECT_LOCATIONCHANGE da janela da frente + timer de 150 ms enquanto escondido
  (antes 700 ms em prioridade Background) + reforço de topmost ao voltar. Medido: 1 ms depois de sair da tela cheia.
- Início com o Windows: ao desligar/reiniciar, a barra nativa fica em autohide (não restaura) e na abertura
  não restaura antes de esconder; assim o login já começa sem a barra e sem piscar. Sair pela bandeja devolve.
  Aberto pelo comando do Run: pronto em 1,2 s. O backup do outro agente (2026-12-12 22:25) já mostra a barra
  em autohide, coerente com o AbmState=1 salvo.

### Rodada 3: distribuição (sem commit/push)
- csproj: Version 1.0.0, Company/Authors "MacDock contributors", Description; com `PublishSingleFile=true`
  liga compressão do exe e ReadyToRun (235 MB -> ~90 MB; zip ~80 MB). TFM não precisou mudar.
- `installer/Install-MacDock.ps1` (copia para `%LOCALAPPDATA%\Programs\MacDock`, atalho no Menu Iniciar, abre)
  e `Uninstall-MacDock.ps1` (fecha, ABM_SETSTATE sem autohide + SW_SHOW nas bandejas, remove Run `MacDock`,
  atalho, pasta; `-RemoverDados` ou pergunta). Salvos com BOM UTF-8 (PowerShell 5.1 lê acentos certo).
- `build/Package.ps1` gera `dist/MacDock-1.0.0-win-x64.zip` (dist/ no .gitignore).
- `.github/workflows/ci.yml` (build+test em push/PR) e `release.yml` (tag `v*`: test, Package.ps1, Release). LICENSE MIT.
- README reescrito para o público geral (resumo em inglês, instalação, SmartScreen, desinstalar).
- Verificado: 117 testes passando; zip extraído roda `--listar-apps` (111 apps em apps.txt) sem depender do SDK;
  YAML dos workflows carrega; scripts sem erro de sintaxe.
- NÃO verificado: Install/Uninstall de ponta a ponta (a máquina de desenvolvimento tem o MacDock real instalado e rodando; o
  teste o fecharia e apagaria). Rodar numa VM/conta limpa antes de publicar. Print do Dock em `docs/img/macdock-screenshot-macos-dock-windows-11-taskbar.png`.
- A política de execução padrão bloqueia `powershell -File x.ps1`; o README manda usar `-ExecutionPolicy Bypass`.

### Rodada 3a: auditoria de segurança e privacidade
- Relatório completo em `docs/SECURITY-AUDIT.md`. Sem segredos nos arquivos nem no histórico.
- Removidos dados pessoais (nome, caminhos absolutos) de docs e scripts; scripts usam `$PSScriptRoot`.
- `.gitignore`: `scripts/backup/`, logs, `apps.txt`, `settings.json` de usuário, `.peba-worktrees/`, certificados, `.env*`.
- `Restore-Taskbar.ps1` só importa os 4 `.reg` conhecidos e só chaves da barra em HKCU; destino dos fixados fixo.
- `Backup-Taskbar.ps1` não grava mais nome do computador nem do usuário.
- `NativeTaskbar` e `DockSettings` endurecidos contra estado salvo inválido (testes em `Round2Tests`).

### Rodada 3b: instalador de dois cliques
- O próprio `MacDock.exe` (single-file autocontido) se instala: fora de `%LOCALAPPDATA%\Programs\MacDock` e fora
  de `bin\`/`obj\` ele mostra "Instalar o MacDock?" (ou "Atualizar") com aviso sobre a barra do Windows.
  Lógica pura em `src/MacDock.Core/Setup/InstallPlan.cs` (testes em `InstallPlanTests`), UI e efeitos em
  `src/MacDock.App/Setup/Installer.cs`, chamado no início de `App.OnStartup`. Flags `--teste-*` e `--listar-apps`
  não instalam.
- Instalar: pede para a instância aberta sair pelo evento `Local\MacDock.Quit` (versões antigas sem o evento são
  encerradas após 8 s se forem a cópia instalada), copia o exe, tira o `Zone.Identifier`, apaga dlls de
  instalações antigas, cria `MacDock.lnk` no Menu Iniciar (IShellLinkW), registra
  `HKCU\...\Uninstall\MacDock` e abre a cópia instalada. Tudo em HKCU.
- `--desinstalar` (Configurações > Apps ou bandeja > Desinstalar o MacDock): confirma, fecha o Dock, devolve a
  barra e desliga o autohide (`NativeTaskbar.RestoreVisible`), remove Run, atalho e chave Uninstall, pergunta
  sobre os dados e agenda `rmdir` só da pasta de instalação validada. `--silencioso` e `--apagar-dados` para
  uso sem perguntas.
- `build/Package.ps1` gera também `dist/MacDock-Setup-<versao>-win-x64.exe`; `release.yml` anexa Setup e zip.
  `ci.yml` disparava só em `main` (a branch é `master`): corrigido.
- Verificado nesta máquina: Setup a partir de `dist/` atualizou a instalação antiga (multi-dll) e depois
  instalou do zero: pasta só com `MacDock.exe`, atalho, chave Uninstall (aparece em `Get-Package -ProviderName
  Programs`), Run, Dock aberto (print). `--desinstalar`: tudo removido, ABM_GETSTATE=0, Shell_TrayWnd visível,
  configurações mantidas ao responder Não. Reinstalado no fim. 157 testes.
- Incidente no teste: na primeira desinstalação os cliques automáticos falharam (botões de MessageBox Win32
  aparecem como Pane sem padrão Invoke no UIA) e as perguntas foram respondidas "Sim" na tela; as
  configurações de `%APPDATA%\MacDock` foram apagadas e recriadas com os padrões (os 2 fixados foram
  reimportados). Para clicar em MessageBox nos testes, usar BM_CLICK no HWND do botão.

### Rodada 3c: identidade visual
- Logo original em `assets/brand/`: `macdock-icon.svg` (mestre 512, placa squircle escura, barra de vidro e cinco
  blocos na curva de ampliação), `macdock-icon-small.svg` (16 a 32 px: placa sem margem, três blocos),
  `macdock-logo.svg` (ícone + nome em Geist, OFL, convertido em path), `macdock-mono.svg` e `banner.svg`.
- `build/Make-Icons.ps1` rasteriza com o Edge headless (fundo transparente, cada tamanho desenhado no tamanho
  final): `assets/brand/png/macdock-*.png`, `src/MacDock.App/Assets/MacDock.ico` (16 a 64 em BMP 32 bits, 256
  em PNG, cabeçalho ICO escrito à mão), `docs/img/macdock-logo-macos-dock-windows-11.svg` e `docs/img/macdock-banner-macos-dock-windows-11.png` (1280x640, prévia social).
- App: `ApplicationIcon` e Resource no csproj; `AppIcon` lê o .ico embutido. Janela do instalador com ícone e
  logo de 64 px ao lado do título; bandeja usa o .ico em `SystemInformation.SmallIconSize` (o `CreateIcon`
  desenhado à mão saiu).
- `--teste-instalador`: mostra a janela de instalação e sai sem instalar (é `--teste-*`, então `InstallPlan`
  devolve RunDock; teste em `InstallPlanTests`). 158 testes.

### Rodada 3d: README em inglês
- `README.md` reescrito em inglês: selos, recursos, instalação com alertas, configurações, diagnóstico,
  desempenho, segurança, diagrama mermaid, roadmap, FAQ e aviso de marca.
- Imagens de `docs/img` renomeadas com nomes em inglês (logo, banner 1280x640 e print do Dock).
- Rótulos da interface em português aparecem citados com a tradução entre parênteses.
- Tabela de diagnóstico ganhou `--teste-instalador`.

### Rodada 4a: várias telas (Dock segue o mouse)
- Lógica pura no Core: `Windows/MonitorLayout.cs` (`ScreenInfo` em pixels físicos com DPI e nome do dispositivo,
  borda de baixo exposta por coluna, `BottomCenter` com o DPI da própria tela, `Enumerate` via EnumDisplayMonitors)
  e `Windows/DockScreenSelector.cs` (começa no principal; borda exposta de outra tela por 300 ms troca; tela
  sumida volta ao principal; `Tick` sem alocação). 17 testes em `MultiMonitorTests` (lado a lado, X negativo,
  empilhadas, alturas desalinhadas, 100% + 150%, mouse sai antes, tela removida, uma tela).
- App: `Dock/DockWindow.Screens.cs` (timer de 80 ms só com 2+ telas e a opção ligada; com 1 tela nenhum timer novo;
  troca com descida e subida de 0,18 s usando o slide do ocultar automático). `PositionOnDockScreen` substitui
  `PositionOnPrimaryMonitor`; app bar libera a tela anterior; `FullscreenDetector` recebe o monitor do Dock.
  `CurrentMonitor` e o evento `ScreenChanged` ficam para badges e efeito gênio.
- Launchpad e seletor posicionados por SetWindowPos em pixels físicos da tela do Dock (antes Left/Top em DIPs do
  principal). Menus de contexto já seguem o ícone (PlacementTarget).
- `FollowMouseAcrossScreens` (padrão true) sem mudar a versão das settings; toggle na bandeja; `--teste-monitores`.
- Verificado (1 tela): 175 testes; `--teste-monitores` loga DISPLAY1 0,0,1920,1080 96 dpi; `--teste-fluidez`
  178 a 193 fps com 0 a 1 travada (igual às medições anteriores); prints do Launchpad e do seletor no lugar certo.
- NÃO verificado: troca real entre telas, DPI misto de verdade e app bar em outra tela (a máquina tem um monitor).

### Rodada 4b: fixados da Store (Taskband)
- Core: `Pinned/TaskbandFavorites.cs` (parser do blob `Taskband\Favorites`, classificação .lnk / AUMID / arquivo,
  `Diff` e `ApplyDiff` sem duplicar), `Pinned/TaskbandWatcher.cs` (RegNotifyChangeKeyValue, sem polling),
  `Native/Shell32Pidl.cs`. Primeira execução importa na ordem real da barra; migração v5 acrescenta uma vez só,
  no fim, os apps da Store que faltavam.
- App: `Dock/DockWindow.Taskband.cs`. Estava solto: `StartTaskbandWatcher`/`StopTaskbandWatcher` nunca eram
  chamados; agora sobem junto do observador da pasta (respeitando `SyncTaskbarPins`) e param no `Shutdown`.
  Pasta e Taskband mudando juntos não duplicam (mesmo LaunchPath ou identidade; os dois debounces rodam no
  Dispatcher, um depois do outro). Teste novo em `TaskbandFavoritesTests`. Flag `--teste-fixados`.
- Verificado: `--teste-fixados` leu 2 fixados (.lnk) na ordem da barra.
- NÃO verificado: fixar e desafixar um app da Store pela barra com o Dock aberto (a máquina não tem app da Store
  fixado).

### Rodada 4c: barra de menu
- Core `MenuBar/` (relógio pt-BR, layout, app ativo, regras de rede/volume/bateria) e App `MenuBar/` (vidro,
  AppBar no topo, itens por evento, diálogos). Detalhes em `src/MacDock.App/MenuBar/README.md`.
- Estava solto: nada criava a `MenuBarWindow`. Agora: `ShowMenuBar` (padrão false, sem mudar a versão 5),
  toggle "Mostrar a barra de menu" na bandeja (cria ou fecha na hora), abre na inicialização se ligada, libera a
  AppBar em `ExitApp`, `OnExit`, `SessionEnding` e erro fatal; erro dentro da barra fecha só a barra.
  `--teste-menubar` mostra a barra sem reservar a faixa. Esconde em tela cheia (`FullscreenDetector` e
  `ABN_FULLSCREENAPP`). "Configurações…" do logo chama `TrayIcon.ShowSettings`, a mesma ação da bandeja.
- Consertos de build da rodada: `FollowMouseAcrossScreens` tinha sumido de `DockSettings` e o toggle da bandeja
  e `--teste-monitores` tinham sumido do `App.xaml.cs`; `--teste-seletor` usava a assinatura antiga do seletor.
- Verificado (2026-12-14): build Release sem avisos; 259 testes; `--teste-menubar` com print (barra e menu do
  logo); `--teste-fluidez` 213 fps, 1 travada; Dock real com a barra: área de trabalho 0,26,1920,1080, janela
  maximizada começando abaixo da barra; depois do Quit a área voltou a Y=0 e, reaberto o instalado, a barra do
  Windows ficou como antes (oculta, ABM_GETSTATE=1).
- NÃO verificado: cliques reais nos menus e nas ações de energia, ligar e desligar pela bandeja com o mouse,
  barra com DPI acima de 100%, notebook com bateria.

## Verificado na máquina de desenvolvimento (2026-12-13)

- Build Release sem avisos; `dotnet test`: 91/91.
- Versão instalada: barra nativa visível=False, ABM_GETSTATE=1, área de trabalho 0,0,1920,1020.
- Print: ícones uniformes (Explorador e Edge em placa, ícone quadrado recortado), Launchpad em 2º, Dock menor.
- `--teste-seletor`: seletor com as 2 janelas do Terminal e miniaturas ao vivo (print).
- `--listar-apps`: 156 apps em 577 ms, nomes em português.
- Ocioso: 125 ms de CPU em 20 s (~0,6% de um núcleo), 72 MB privados.

## Não verificado interativamente

Para não mexer no mouse do dono da máquina: visual do Launchpad aberto, menus e submenu, vídeo real em tela
cheia, fixar pelo menu Iniciar, arrastar com o Launchpad entre fixados, início após reiniciar.

## Decisões e descobertas

- Nesta build (26300) o blur do DWM ignora SetWindowRgn: daí a janela de fundo com Composition.
- `EnableTransparency = 0` no Windows de teste: sem blur, vidro translúcido; troca sozinho.
- Esconder a barra é feito pelo app (pedido da rodada 2), sem tocar em `scripts/`.
- Matar o processo com taskkill /F pula a restauração; a próxima abertura recupera pelo json.
- Nunca enviar WM_CLOSE para janela achada por "foreground" em scripts de teste (incidente com o Edge).

## Falta

- Tela de Configurações.
- Badges de notificação, efeito gênio, fixar arrastando.
