# MonitorHub

Organiza as janelas do Windows em áreas e **reserva partes da tela para um só programa**. Também escurece cada
tela separadamente. Feito para monitores ultrawide e mesas com mais de uma tela.

*Windows window manager with exclusive zones: only the app you choose can stay in a reserved part of the screen.
The interface is in Brazilian Portuguese.*

![Áreas exclusivas](docs/imagens/exclusivas.png)

## O que faz

- **Áreas exclusivas:** só o programa escolhido entra ali; as outras janelas são afastadas. Uma faixa de ponta a
  ponta também sai da área útil do Windows, como a barra de tarefas: janelas maximizadas param na borda dela.
- **Áreas e encaixe:** divisões prontas ou desenhadas por você; arraste a janela segurando `Shift` para encaixar.
- **Apps fixos:** o programa abre sempre na área escolhida e volta para ela.
- **Ambientes:** um clique ou atalho abre vários programas e põe cada um no lugar.
- **Brilho por tela:** uma camada escura por cima da imagem, com tom noturno opcional e perfis.

Sem telemetria, sem acesso à rede, sem administrador e sem pacotes externos.

| Áreas | Ambientes |
|---|---|
| ![Áreas](docs/imagens/areas.png) | ![Ambientes](docs/imagens/ambientes.png) |

## Requisitos

- Windows 11. Pode funcionar no Windows 10, mas não foi testado nele.
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) para usar; .NET 10 SDK para compilar.

## Compilar e abrir

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

O programa sai em `dist\MonitorHub.exe`. Com `-Atalho`, também é criado um atalho no menu Iniciar.

O executável **não tem assinatura digital**: o Windows ou o antivírus pode avisar ou atrasar a primeira abertura.

Fechar a janela mantém o app no ícone perto do relógio. Um clique nele abre o painel rápido; o botão direito dá
acesso a tudo. Para encerrar, use **Sair**.

## Atalhos padrão

| Ação | Atalho |
|---|---|
| Janela ativa para a área 1 a 4 | `Ctrl+Alt+F1` a `F4` |
| Área anterior / próxima | `Ctrl+Alt+Win+←` / `→` |
| Pausar ou retomar apps fixos | `Ctrl+Alt+Shift+F` |
| Bloquear ou liberar áreas exclusivas | `Ctrl+Alt+Shift+X` |
| Ambientes (criados nesta ordem) | `Ctrl+Alt+Shift+F1`, `F2`… |
| Brilho da tela onde está o mouse | `Ctrl+Alt+↑` / `↓` |
| Perfis de brilho 1, 2 e 3 | `Ctrl+Alt+Shift+1`, `2`, `3` |

Todos podem ser trocados na aba **Atalhos**.

## Detalhes das áreas exclusivas

- Cada tela pode ter várias áreas, uma para cada programa. Sem programa escolhido, a área fica sempre vazia.
- O tamanho pode ser desenhado na miniatura ou digitado em pixels. O mínimo é 5% de cada lado da tela.
- O programa escolhido preenche a área e fica por cima. Painéis flutuantes dele ficam dentro da área, sem mudar
  de tamanho.
- Para tirar o próprio programa dali, arraste-o com `Shift` ou libere a área.
- Um ambiente pode guardar quais áreas exclusivas ficam bloqueadas.

## Limitações

- Programas abertos como administrador não podem ser movidos.
- Jogos e vídeos em tela cheia, diálogos, menus e notificações não são afastados das áreas exclusivas.
- Durante o arraste, a janela ainda passa por baixo do programa da área; ela sai ao ser solta.
- Alguns programas têm tamanho mínimo maior que a área.
- Os ambientes abrem os programas, mas não arquivos ou abas específicas.
- O brilho é por software: só diminui (até 20), não muda a luz do painel e escurece também as capturas de tela.
  Menu Iniciar e notificações podem aparecer por cima da camada por instantes.
- Se o app for aberto pelo terminal de um programa empacotado (MSIX), "Iniciar com o Windows" pode não valer.
  Abra pelo Explorador de Arquivos.

## Seus dados

Configuração e registro ficam em `%USERPROFILE%\.monitorhub`. Nada sai do computador.

## Combina com o SaudePC

O SaudePC, um monitor de saúde do computador, ocupa sozinho a área exclusiva reservada para ele.

## Desenvolvimento

| Pasta | Conteúdo |
|---|---|
| `src/MonitorHub.Core` | Regras das áreas e configuração |
| `src/MonitorHub.Desktop` | Janelas e telas do Windows |
| `src/MonitorHub.App` | Ícone, painel, atalhos e telas de ajuste (WPF) |
| `tests/MonitorHub.Tests` | Testes das regras e testes com janelas reais |

- `dotnet run --project tests/MonitorHub.Tests` roda tudo. Janelas de teste aparecem por alguns segundos; não mexa
  nelas. Com `-- sem-janelas`, esses testes são pulados; `-- so <texto>` roda só os que têm o texto no nome.
- `dotnet run --project tests/MonitorHub.Tests -- janelas` lista as janelas que o aplicativo enxerga.

## Licença

[MIT](LICENSE): uso, cópia e modificação livres, sem garantia.
