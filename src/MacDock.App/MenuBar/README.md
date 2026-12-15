# MenuBar

Barra de menu estilo macOS no topo do monitor principal (faixa de 26 DIPs), com o mesmo vidro (`BackdropWindow` / `Windows.UI.Composition`) e fallback sem transparência do Dock, seguindo o tema claro/escuro do sistema (`DockTheme`).

## Arquivos

- Lógica pura (`src/MacDock.Core/MenuBar/`):
  - `MenuBarClock.cs`: formatação pt-BR fixa (`"seg. 14 de dez. 10:42"`), dica longa e cálculo do atraso até a próxima virada de minuto.
  - `MenuBarLayout.cs`: altura em pixels físicos por escala (`HeightPx`), retângulo no topo (`BarBounds`), ordem dos itens à direita (`RightItems`) e limite de largura do nome do app (`AppNameMaxWidth`, `FitAppName`).
  - `ActiveAppChooser.cs`: classificação da janela em foco (`Keep` para janelas do próprio MacDock e janelas passageiras do shell; `Desktop` como `"Explorador de Arquivos"` para `Progman`/`WorkerW`), proteção contra `Ocultar`/`Encerrar` nessas janelas e escolha do nome exibido.
  - `StatusRules.cs`: classificação da rede (cabo > Wi-Fi > outro > sem rede, ignorando adaptadores virtuais/sem gateway), níveis de volume/mudo e degraus/textos da bateria.
- Interface e integração Win32/COM (`src/MacDock.App/MenuBar/`):
  - `MenuBarWindow.cs`: janela transparente dona dos cliques sobre `BackdropWindow`, posicionamento no monitor principal, ocultação automática em tela cheia (`FullscreenDetector` + `ABN_FULLSCREENAPP`) e troca de app ativo via `WindowEventWatcher` (`EVENT_SYSTEM_FOREGROUND`).
  - `MenuBarWindow.Menus.cs`: menu do logo (Sobre o MacDock, Configurações…, Bloquear, Suspender…, Reiniciar…, Desligar…) e menu do app ativo (Nova Janela, Ocultar, Encerrar, reutilizando as ações do Dock).
  - `MenuBarWindow.Status.cs`: itens da direita orientados a eventos (relógio agendado para a virada do minuto, `NetworkChange`, `VolumeMonitor`, `SystemEvents.PowerModeChanged` para bateria), abrindo Configurações rápidas (`Win+A`) e central de notificações (`Win+N`) via `SendInput`.
  - `MenuBarNative.cs`: `MenuBarAppBar` (`SHAppBarMessage` com `ABE_TOP`, separada de `Core/Shell/AppBar.cs`), `SendInput` e `LockWorkStation`.
  - `CoreAudio.cs`: `VolumeMonitor` com `IAudioEndpointVolume`, `IAudioEndpointVolumeCallback` e `IMMNotificationClient` (COM sem polling).
  - `MenuBarDialog.cs`: diálogo pequeno no estilo macOS para "Sobre o MacDock" e confirmação (padrão em Cancelar) de Suspender, Reiniciar e Desligar.

## Por que o menu do app não lê Arquivo / Editar de outros apps

O Windows não oferece uma API pública confiável para ler nem acionar menus internos (`Arquivo`, `Editar`, `Visualizar` etc.) de aplicativos modernos arbitrários (Win32 customizados, Chromium/Edge/Electron, UWP/WinUI, WPF e jogos desenham suas próprias barras ou sequer usam `HMENU` padrão). Por isso, o menu do aplicativo na barra de menu limita-se às ações confiáveis já usadas pelo Dock (`Nova Janela`, `Ocultar` e `Encerrar`), sem tentar inspecionar `HMENU` nem UI Automation de terceiros.

## Configuração e diagnóstico

- `DockSettings.ShowMenuBar` (padrão `false`): controlada pelo toggle **"Mostrar a barra de menu"** na bandeja. Liga e desliga imediatamente e libera a AppBar ao desligar, sair do app, encerrar sessão ou em erro fatal.
- `--teste-menubar`: exibe a barra por 8 s (ou `MACDOCK_MB_SECONDS`) sem reservar a AppBar (`reserveAppBar: false`). `MACDOCK_MB_DEMO=logo|app|confirmar` abre o menu do logo, o menu do app ou uma prévia da confirmação que se cancela sozinha sem executar ação de energia.
