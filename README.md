# MacDock

Dock estilo macOS para o Windows 11, em C# WPF (.NET 8), só com APIs públicas do Win32/DWM
(sem serviço, driver ou injeção de DLL no Explorer). A barra de menu chega na rodada 2.

## Requisitos

- Windows 11 (testado na build Insider 26300)
- .NET 8 SDK

Nada é instalado globalmente. O único pacote NuGet é o xUnit, no projeto de testes.
O App usa o TFM `net8.0-windows10.0.22621.0` para ter acesso à Windows.UI.Composition
(a projeção do Windows SDK vem junto com o .NET SDK).

## Compilar, testar e rodar

```powershell
dotnet build MacDock.sln -c Release
dotnet test MacDock.sln -c Release
dotnet run --project src/MacDock.App -c Release
```

Para sair: ícone do MacDock na bandeja > **Sair do MacDock**.

## Estrutura

```
MacDock.sln
src/MacDock.Core/          biblioteca (net8.0-windows)
  Native/                  P/Invoke: user32, gdi32, kernel32, dwmapi, shell32, interfaces COM
  Windows/                 enumeração e filtro de janelas, AUMID, grupos, eventos (SetWinEventHook), ações
  Icons/                   ícones em 256 px (IShellItemImageFactory, shell:AppsFolder para apps da Store)
  Pinned/                  leitura dos fixados da barra (.lnk em ...\User Pinned\TaskBar)
  Shell/                   Lixeira (SHQueryRecycleBin) e abertura de apps
  Dock/                    lógica pura: curva de ampliação, layout, ordenação
  Settings/                settings.json
src/MacDock.App/           app WPF (ponto de entrada)
  Dock/                    janela do Dock, janela de fundo (vidro), itens, ícones, tema
  Tray/                    ícone na bandeja
  MenuBar/                 reservado para a rodada 2
tests/MacDock.Core.Tests/  xUnit da lógica pura
docs/ai/STATE.md           estado atual e pendências
```

`scripts/` (backup, restauração e esconder a barra nativa) é mantido por outro agente; ver `docs/scripts.md`.

## Como funciona

- **Ordem:** fixados | separador | abertos não fixados | separador | Lixeira.
- **Primeira execução:** importa os fixados atuais da barra de tarefas.
- **Ampliação:** curva de cosseno elevado (parecida com gaussiana), raio de 3 ícones, até 1,8x,
  animada a cada quadro (vsync do WPF). Os ícones crescem para cima sem mexer na base e o painel
  alarga para os dois lados, como no macOS.
- **Clique (igual à barra do Windows):** app fechado abre (o ícone pula até a janela aparecer, no
  máximo 5 s); app em segundo plano vem para frente (restaura se minimizado); app já ativo é
  minimizado. Clique do meio abre nova instância.
- **Botão direito:** janelas do app (✓ na ativa), Abrir nova janela, Mostrar no Explorer,
  Manter no Dock / Remover do Dock, Sair (WM_CLOSE em todas as janelas do app).
  Na Lixeira: Abrir e Esvaziar Lixeira.
- **Arrastar:** reordena os fixados; arrastar para cima, para fora do Dock, remove com efeito sumindo.
- **Foco:** as janelas do Dock são WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, então clicar não rouba o foco
  (é isso que permite saber se o app clicado era o ativo).
- **Vidro:** janela Win32 de fundo com Windows.UI.Composition (HostBackdropBrush + tinta, recorte
  arredondado de 18 px com antialiasing). O blur só existe com **Configurações > Personalização >
  Cores > Efeitos de transparência** ligado; desligado, o Dock usa vidro translúcido sem blur e troca
  sozinho quando a opção muda.
- **DPI:** PerMonitorV2 (app.manifest); posição calculada em pixels físicos do monitor principal.

## Configurações

`%APPDATA%\MacDock\settings.json` (criado na primeira execução):

| Campo | Padrão | O que faz |
|---|---|---|
| `IconSize` | 48 | tamanho base do ícone (24 a 128) |
| `Magnification` | true | ampliação ao passar o mouse (também na bandeja) |
| `MaxScale` | 1.8 | escala máxima da ampliação (1 a 3) |
| `AutoHide` | false | ocultar automaticamente (ainda não implementado) |
| `PinnedInitialized` | true | se false, reimporta os fixados da barra na próxima execução |
| `Pinned` | | lista de fixados (nome, caminho de abertura, exe, AUMID) |

Log de diagnóstico: `%APPDATA%\MacDock\macdock.log`.
Variáveis de ambiente para diagnóstico: `MACDOCK_DEBUG=1` (log do hover) e
`MACDOCK_BACKDROP=swca` (força o Acrylic antigo, com cantos quadrados nesta build).
