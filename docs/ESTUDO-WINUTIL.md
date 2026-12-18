# Estudo: funções do WinUtil (Chris Titus Tech) para o Gueibs Optimizer

Data: 2026-12-17. Situação: implementado na Fase 16, exceto três preferências (página Início das Configurações, Recomendados do Iniciar e tela de bloqueio), deixadas de fora porque não teriam efeito garantido no Home/Pro ou exigiriam mesclar um valor compartilhado.

## 1. Fontes e limites

| Fonte | O que deu para ler |
|---|---|
| Página `christitus.com/windows-tool` | Lida. É o artigo de apresentação do WinUtil. |
| Documentação `winutil.christitus.com` | Guias de Tweaks, Features, Updates e Applications. |
| Repositório `ChrisTitusTech/winutil` (branch main) | `config/tweaks.json` (69 itens), `config/feature.json` (33 itens), `config/preset.json` e a licença. |
| Vídeo do YouTube indicado | Só o título: "Windows Utility in 2026 - Everything You Need to Know". A página não entregou descrição, capítulos nem transcrição. O estudo parte da premissa de que o vídeo apresenta o mesmo WinUtil; se ele mostrar algo diferente, este estudo precisa de uma revisão. |

**Licença do WinUtil: MIT** (CT Tech Group LLC).

- O que este estudo propõe é reimplementar as ideias em C#, com as regras do app: backup do estado exato, `IsApplied()` lendo o estado real e textos nos 3 idiomas.
- Nenhum script do WinUtil é copiado.
- Se algum trecho for aproveitado literalmente no futuro, a licença MIT exige manter o aviso de copyright.

**Funções do WinUtil que não foram lidas:**
- o código das funções `Invoke-WPF*` e `Set-WinUtil*` (o JSON só cita o nome delas);
- as páginas de referência de cada ajuste.

Onde o comportamento depende desse código, a tabela diz "não verificado".

## 2. Resumo

O WinUtil tem 5 abas: Instalar, Ajustes, Configuração (recursos, correções e painéis antigos), Atualizações e Win11 Creator (gera um ISO modificado).

Comparado item a item com o app:

| Situação | Quantidade | Observação |
|---|---|---|
| **Já existe no app** | cerca de 60% | Muitas vezes com mais proteção: backup do valor anterior, estado real, níveis de risco. |
| **Novo e compatível com as regras** | 24 itens | Propostos na Fase 16 abaixo. |
| **Recusado** | 13 itens | Fere uma regra do projeto, enfraquece a segurança, baixa código de terceiros ou não tem ganho que dê para medir. |

O WinUtil tem uma fraqueza que o app já resolve. Pela própria documentação:
- "tem desfazer" quer dizer "existe uma ação de desfazer", não "volta ao estado exato";
- vários itens não têm desfazer nenhum: Widgets, Limpeza de disco com `/ResetBase`, Windows AI.

No app, desfazer sempre devolve o valor anterior com o tipo e apaga o que não existia (BUG-013). Isso continua valendo para tudo que entrar da lista abaixo.

## 3. O que o app já tem (sem ação necessária)

| WinUtil | No Gueibs Optimizer |
|---|---|
| Activity History, ConsumerFeatures, Location, Telemetry (+ serviços DiagTrack/WerSvc), PowerShell telemetry | `privacy.*`, "Reduzir telemetria", "Desativar serviços de telemetria", `extreme.error-reporting-off` |
| Delivery Optimization | `extreme.delivery-optimization-p2p-off` (só o compartilhamento P2P, por política) |
| Hibernation, Storage Sense, Background Apps, End Task no botão direito | `power.hibernate-off`, `windows.storage-sense-off`, `privacy.background-apps-off`, `windows.taskbar-end-task` |
| Widgets, Bing na pesquisa, menu de contexto clássico | ajustes "Desativar Widgets", "Desativar Bing", "Restaurar o menu de contexto clássico" (por política ou chave, sem remover pacote) |
| Visual Effects, Mouse Acceleration, Sticky Keys, Game Mode | `windows.visual-effects-performance`, "Desativar aceleração do mouse", "Teclas de Aderência", "Modo de Jogo" |
| IPv4 preferido, IPv6 desligado, relógio em UTC | `net.prefer-ipv4`, `net.disable-ipv6`, `windows.rtc-utc` |
| Windows Search Indexing | `extreme.search-indexing-off` (só no Extremo) |
| Services - Set to Manual | `services-manual.json` + 13.2 (lista fechada e "Restaurar serviços originais") |
| Windows AI (Copilot, Recall, Paint, Click to Do) | "Desativar Copilot", "Bloquear capturas do Recall", `privacy.paint-ai-off`, `privacy.click-to-do-off`; Recall na tela Recursos |
| Edge Debloat (parcial) | `edge.*` (5 políticas: impulso, segundo plano, sugestões, dados, barra lateral) |
| OneDrive | `debloat.onedrive-sync-off` (sincronização desligada por política) |
| Dark theme, file extensions, hidden files, verbose logon, BSoD detalhada, NumLock, snap, barra à esquerda, pesquisa e Visão de Tarefas ocultas | `pref.*` |
| Temporary Files, Disk Cleanup | Limpeza com a regra das 24 h (BUG-039), cleanmgr e WinSxS (13.9, **sem** `/ResetBase`) |
| Restore Point | Ponto de restauração antes do Boost, dos níveis e dos perfis |
| DNS (provedores + "Fastest") | Tela DNS com medição de latência e destaque do mais rápido |
| Ultimate Performance | Plano de energia de alto desempenho e Desempenho Máximo |
| Windows Features (Hyper-V, WSL, Sandbox, WMP legado, Recall) | Tela Recursos do Windows (com desfazer) |
| Fixes (SFC/DISM, Network Reset, Windows Update Reset) | Tela Correções (SFC, DISM, CHKDSK, rede, Windows Update, Store, ícones, áudio, Bluetooth, Explorer, vídeo, MRT) |
| Legacy Windows Panels (14) | Tela Atalhos (12 itens: control, devmgmt, services, diskmgmt, powercfg, ncpa, mmsys, appwiz, sysdm, eventvwr, main.cpl, Configurações) |
| Updates: Default / Recommended / Disable | Tela Windows Update: pausar 1 a 365 dias e "somente segurança" com adiamento. Desligar de vez é proibido pelas regras. |
| Install (winget): instalar, atualizar todos, desinstalar, mostrar instalados | Instalar Apps: catálogo de 264 apps, fila, atualizar em 1 clique, assistente de formatação |
| AppX Removal + preset AppxDefault | Debloat: 65 pacotes, com os protegidos marcados (Store, Segurança, runtimes) |
| Presets Standard / Minimal / Advanced | Níveis Baixo, Médio, Alto, Máximo e Extremo |
| "Select Installed Tweaks" | O app sempre lê o estado real (`IsApplied`) |
| Exportar/importar configuração e automação por linha de comando | Perfis `.gopro` (schema fechado) e `--apply-profile` |

## 4. Itens novos compatíveis com as regras (propostos)

Risco segue a regra do app: Alto só no Extremo (BUG-055). Nenhum item pode ter como alvo o padrão do Windows (BUG-054).

### 4.1 Ajustes de privacidade e sistema

| # | Item | Como fazer | Risco | Observação |
|---|---|---|---|---|
| 1 | **Bloquear apps de fabricante baixados pelo Windows** (Prevent Device Companion Apps) | Política `HKLM\SOFTWARE\Policies\Microsoft\Windows\Device Metadata` `PreventDeviceMetadataFromNetwork=1` | Baixo | Política documentada. |
| 2 | **Desligar a execução do WPBT** (programa que o firmware injeta no boot) | `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager` `DisableWpbtExecution=1` | Médio | Impede que o fabricante reinstale utilitários pela BIOS. A Microsoft documenta o WPBT, mas este valor não tem documentação pública: o texto do app diz isso. |
| 3 | **Edge: mais políticas oficiais** (compras, Rewards, coleções, carteira, sugestões de busca, criar atalho na área de trabalho) | Políticas documentadas do Edge em `HKLM\SOFTWARE\Policies\Microsoft\Edge` e `EdgeUpdate` | Baixo | Estende os `edge.*`. **Sem** a lista de bloqueio de extensões do WinUtil. |
| 4 | **Brave: desligar Rewards, Wallet, VPN, News, Talk, IA e métricas** | Políticas oficiais do Brave em `HKLM\SOFTWARE\Policies\BraveSoftware\Brave` | Baixo | "Não aplicável" quando o Brave não está instalado. |
| 5 | **Desligar notificações e o calendário da bandeja** | `HKCU\...\PushNotifications` `ToastEnabled=0` + política `DisableNotificationCenter` | Baixo | Opcional. O texto avisa que alarmes e lembretes também somem. |
| 6 | **Não receber drivers pelo Windows Update** | Política oficial `ExcludeWUDriversInQualityUpdate=1` | Médio | Útil para quem instala o driver de vídeo pelo fabricante. Entra na tela Windows Update como opção, não como ajuste do Boost. |
| 7 | **Ativar caminhos longos (> 260 caracteres)** | `HKLM\SYSTEM\CurrentControlSet\Control\FileSystem` `LongPathsEnabled=1` | Baixo | Documentado. Windows 10 1607+. |
| 8 | **Backup automático do registro** (cópia diária feita pelo próprio Windows) | `EnablePeriodicBackup=1` (documentado pela Microsoft) + gatilho na tarefa `RegIdleBackup` que já existe | Baixo | Desfazer apaga o valor e a tarefa criada. Pede uma regra de teste para a tarefa agendada. |
| 9 | **Menu de recuperação F8 no boot** | `bcdedit /set {current} bootmenupolicy legacy`; desfazer volta ao valor lido antes (`standard`) | Médio | Mexe no BCD. Guarda o valor anterior e conta com o `--selftest` com foto do estado. |
| 10 | **Liberar o armazenamento reservado** (cerca de 7 GB) | `DISM /Online /Set-ReservedStorageState /State:Disabled`; desfazer `Enabled` | Médio | Fica na Manutenção. A ajuda explica que o espaço volta a ser usado pelas atualizações. |
| 11 | **Ponto de restauração sem o limite de 24 h** | Só durante a criação: `SystemRestorePointCreationFrequency=0`, depois volta ao valor anterior | Baixo | Resolve uma pendência antiga: o ponto era recusado quando já havia um nas últimas 24 h. |

### 4.2 Preferências (aba Preferências, todas Baixo e opcionais)

| # | Item | Valor | Observação |
|---|---|---|---|
| 12 | Porcentagem da bateria na bandeja | `IsBatteryPercentageEnabled=1` | Só notebook (não aplicável sem bateria) e Windows 11 recente: declara o requisito. |
| 13 | Barras de rolagem sempre visíveis | `Control Panel\Accessibility` `DynamicScrollbars=0` | |
| 14 | Explorador abre em "Este Computador" e sem Início/Galeria | `LaunchTo=1` + `System.IsPinnedToNameSpaceTree=0` nos dois CLSID | Só Windows 11. |
| 15 | Tela de entrada sem desfoque | Política `DisableAcrylicBackgroundOnLogon=1` | |
| 16 | Ocultar a página Início das Configurações | Política `SettingsPageVisibility=hide:home` | Grava junto com outras páginas: precisa ler e mesclar o valor existente. |
| 17 | Ocultar "Recomendados" do Iniciar | Política oficial `HideRecommendedSection` | O WinUtil também força `IsEducationEnvironment`, que finge ser uma escola; o app **não** faz isso. Onde o Windows ignora a política, o ajuste vira "não aplicável". |
| 18 | Desligar a tela de bloqueio | Política `NoLockScreen=1` | A Microsoft documenta como válida só no Enterprise/Education; nas outras edições o texto diz que pode não ter efeito. A tela de senha continua. |

### 4.3 Correções e diagnóstico

| # | Item | Como fazer | Observação |
|---|---|---|---|
| 19 | **Corrigir tela piscando (Multiplane Overlay)** | `HKLM\SOFTWARE\Microsoft\Windows\Dwm` `OverlayTestMode=5` | Recomendado pela NVIDIA para cintilação. Fica nas Correções, não no Boost: é correção de problema, não ganho de FPS. |
| 20 | **Sincronizar o relógio agora** | `w32tm /resync` | Só sincroniza; não troca o servidor de hora. |
| 21 | **Reparar o winget** | `winget source reset --force`; se o winget faltar, abre a página oficial do Instalador de Aplicativo na Microsoft Store | Nunca baixa de fora da allowlist. |

### 4.4 Atalhos, recursos e debloat

| # | Item | Observação |
|---|---|---|
| 22 | **Atalhos novos** | Gerenciamento do Computador (`compmgmt.msc`), Impressoras, Região (`intl.cpl`), Data e Hora (`timedate.cpl`), Segurança e Manutenção (`wscui.cpl`), Firewall (`firewall.cpl`), Contas de Usuário (`netplwiz`), Restauração do Sistema (`rstrui.exe`). Só abrem a tela, nunca com o administrador do app (BUG-044). |
| 23 | **Recursos do Windows novos** | DirectPlay e Componentes Herdados (jogos antigos precisam deles), .NET Framework 3.5 e Cliente NFS. Mesmo esquema de desfazer da tela Recursos. |
| 24 | **Debloat: conferir os pacotes do preset AppxDefault do WinUtil** | Comparar com os 65 pacotes que o app já tem e acrescentar os que faltarem, mantendo a lista de protegidos. |

## 5. Recusados (e por quê)

| WinUtil | Motivo |
|---|---|
| Microsoft Edge - Remove | Regra do projeto: nunca remover o Edge. |
| Updates - Disable | Regra do projeto: nunca desativar o Windows Update de vez. |
| BitLocker - Disable | Tira a criptografia do disco (segurança) e leva horas para descriptografar. |
| RDP Unsigned File Warnings - Disable | Tira um aviso de segurança contra arquivos RDP maliciosos. |
| OpenSSH Server - Enable | Abre acesso remoto ao PC; fora do propósito de um otimizador para jogos. |
| AutoLogon | Guarda a senha para entrar sem digitar; enfraquece a segurança. O máximo seria um link para a ferramenta Autologon da Sysinternals pela allowlist. |
| Adobe URL Block List | Baixa uma lista de terceiros e grava no arquivo hosts; serve para bloquear a verificação de licença. |
| O&O ShutUp10++ | Baixa e executa um programa de terceiros (cerca de 82 MB) a cada clique. Regra: nada de baixar e rodar de fonte não verificada. |
| Microsoft Store Recommended Search Results | Bloqueia arquivos por ACL dentro da pasta da Store; efeito colateral imprevisível e desfazer frágil. |
| Razer/Logitech Auto-Install - Disable | Mexe na ordem de busca de drivers de **todos** os dispositivos e nega gravação a pastas por ACL. O item 1 (política oficial) cobre o objetivo com menos risco. |
| svchost.exe Splitting | Reduz a contagem de processos, mas não há ganho mensurável em jogos e pode quebrar serviços do Xbox. "Nada falso": não entra como otimização. |
| Teredo - Disable | Quebra o chat de grupo e o NAT do Xbox, justamente para quem joga. O aviso de IPv6 do app já cita isso. |
| File Explorer Automatic Folder Discovery | Apaga as visualizações de pasta salvas pelo usuário; o ganho é pequeno e o desfazer depende de reimportar arquivos .reg. |
| Win11 Creator (ISO modificado) | Contorna TPM e Secure Boot, desliga o BitLocker e o Windows Update no OOBE, e exige 10 a 15 GB. É um produto à parte; fora do escopo. |
| Disk Cleanup com `/ResetBase` | Impede desinstalar atualizações; o app recusa `/ResetBase` (13.9). |
| Chocolatey como alternativa ao winget | Mais um gerenciador com fontes da comunidade; o app usa só winget com IDs validados. |
| CTT PowerShell Profile, New Outlook, S0/S3 Sleep | Fora do tema (perfil de terminal, Office) ou mexe em modo de energia não documentado (`PlatformAoAcOverride`). |

## 6. Proposta de fases

Cada sub-fase segue as regras do projeto:
- commit próprio;
- textos em pt-BR, en e es;
- desfazer com o valor exato;
- testes xUnit em subchave de HKCU ou com fakes;
- `ContratoAjustesTests` passando a cada sub-fase.

### Fase 16: funções inspiradas no WinUtil

| Sub-fase | Itens | Tamanho |
|---|---|---|
| 16.1 Privacidade | 1 e 2 (metadados de dispositivo, WPBT) | pequeno |
| 16.2 Navegadores | 3 e 4 (Edge mais políticas, Brave) | médio |
| 16.3 Preferências | 5, 7, 12 a 18 | médio |
| 16.4 Windows Update | 6 (drivers fora das atualizações de qualidade) | pequeno |
| 16.5 Manutenção | 8, 10, 11 (backup do registro, armazenamento reservado, ponto sem limite de 24 h) | médio |
| 16.6 Boot | 9 (menu F8), com `--selftest` dedicado | médio, exige autorização para o teste real |
| 16.7 Correções | 19, 20, 21 (MPO, relógio, winget) | pequeno |
| 16.8 Atalhos e recursos | 22, 23 | pequeno |
| 16.9 Debloat | 24 (conferir a lista de pacotes) | pequeno |
| 16.10 Fechamento | README, capturas nos 3 idiomas e 3 temas, PROGRESSO/DECISOES, `dotnet test` completo | — |

**Prioridade sugerida**

1. 16.5: o ponto de restauração sem o limite de 24 h corrige uma falha real.
2. 16.7: a correção de tela piscando é muito procurada por quem joga.
3. 16.1, 16.3 e 16.8.
4. 16.2, 16.4 e 16.9.
5. 16.6: mexe no boot e pede o autoteste real com autorização.

**Tamanho estimado:** cerca de 20 ajustes ou ações novos, com algo entre 120 e 180 testes xUnit.

**Teste real:** só pelo `--selftest`, com foto do estado e autorização na hora. Precisam dele: o menu F8, o armazenamento reservado e o backup do registro.
