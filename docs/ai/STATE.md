# Estado do MacDock

Atualizado em 2026-12-12 (rodada 1: Dock).

## Feito

- Solução `MacDock.sln`: `src/MacDock.Core`, `src/MacDock.App`, `tests/MacDock.Core.Tests`.
- Core
  - Enumeração de janelas (EnumWindows) com filtro da barra: visível, não cloaked (DWMWA_CLOAKED),
    título, WS_EX_TOOLWINDOW, owner, WS_EX_NOACTIVATE, WS_EX_APPWINDOW, classes do shell, próprio processo.
  - Identidade do app por AUMID (propriedade da janela, GetApplicationUserModelId do processo,
    CoreWindow filha para UWP no ApplicationFrameHost) e caminho do exe; agrupamento por app.
  - Ícones 256 px via IShellItemImageFactory (exe, lnk, `shell:AppsFolder\AUMID`), SHGetFileInfo como
    alternativa, Lixeira cheia/vazia via SHGetStockIconInfo + SHDefExtractIcon.
  - Eventos via SetWinEventHook (foreground, create/destroy/show/hide, namechange, minimize, cloak),
    com debounce de 120 ms no App e varredura de segurança a cada 3 s.
  - Leitura dos fixados (.lnk) da barra com IShellLinkW/IPropertyStore, nome localizado.
  - Lógica pura testada: curva de ampliação, layout, ordenação, ordem estável, settings.
- App (WPF)
  - Janela de conteúdo layered, topmost, WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, largura total do monitor
    principal, embaixo, PerMonitorV2.
  - Janela de fundo Win32 + Windows.UI.Composition (HostBackdropBrush + tinta, recorte arredondado 18 px).
  - Ampliação macOS, balão com nome, bolinha de execução, separadores, Lixeira, pulo ao abrir.
  - Clique abre/foca/minimiza, clique do meio nova instância, menu de contexto, arrastar para reordenar
    e para fora para remover, settings.json, ícone na bandeja (Configurações placeholder, Ampliação, Sair).
- 51 testes xUnit passando.

## Verificado na máquina do Gabs

- Dock aparece centralizado embaixo com os fixados (Explorador de Arquivos, Microsoft Edge), apps abertos
  com bolinha e a Lixeira (prints em tela).
- Ampliação ao passar o mouse e balão com nome (prints).
- Clique no Explorador fechado abriu a janela e ela ficou em primeiro plano.
- settings.json criado em `%APPDATA%\MacDock`.

## Decisões e descobertas

- **Blur com cantos arredondados:** nesta build (26300), DWMWA_SYSTEMBACKDROP_TYPE e
  SetWindowCompositionAttribute ignoram SetWindowRgn (cantos quadrados, inclusive em janela Win32 pura).
  Solução: Windows.UI.Composition com clip geométrico arredondado (`BackdropWindow.cs`). Por isso o App
  usa TFM `net8.0-windows10.0.22621.0`.
- **Efeitos de transparência estão desligados** no Windows do Gabs (`EnableTransparency = 0`): o
  Windows não fornece blur. O Dock detecta isso e usa vidro translúcido sem blur; liga o blur sozinho
  quando a opção for ativada (UserPreferenceChanged).
- Clique em app ativo minimiza (padrão do Windows, não do macOS).
- Rodar o build Release enquanto o MacDock está aberto falha por arquivo em uso: feche pela bandeja antes.

## Falta

- **Rodada 2: barra de menu** em `src/MacDock.App/MenuBar/` (menu do app ativo, relógio, status).
- Ocultar automaticamente (`AutoHide`): só o campo existe.
- Reservar espaço na tela (AppBar, SHAppBarMessage) para janelas maximizadas não ficarem atrás do Dock.
- Tela de Configurações (hoje é placeholder na bandeja).
- Ordem dos fixados importados segue o nome do arquivo, não a ordem real da barra (blob binário em
  `Taskband\Favorites` no registro).
- Apps fixados da Store que não são .lnk (ficam no registro Taskband) não são importados.
- Sincronizar quando o usuário fixa algo pelo menu Iniciar (observar a pasta `User Pinned\TaskBar`).
- Arrastar app aberto não fixado para a área de fixados (fixar arrastando).
- Miniaturas de janelas, badges de notificação, minimizar para dentro do Dock (efeito gênio).
- Vários monitores: hoje só o principal.
- Esconder a barra nativa: responsabilidade de `scripts/` (outro agente).
