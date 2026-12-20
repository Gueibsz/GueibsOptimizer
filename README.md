<div align="center">

<img src="docs/images/logo.png" width="96" alt="Logo do Gueibs Optimizer">

# Gueibs Optimizer

**Otimizador de PC gamer para Windows 10/11, com desfazer para cada ajuste e modo simulação.**

[![Release](https://img.shields.io/github/v/release/Gueibsz/GueibsOptimizer?label=vers%C3%A3o)](https://github.com/Gueibsz/GueibsOptimizer/releases/latest)
[![CI](https://github.com/Gueibsz/GueibsOptimizer/actions/workflows/ci.yml/badge.svg)](https://github.com/Gueibsz/GueibsOptimizer/actions/workflows/ci.yml)
[![Licença: MIT](https://img.shields.io/badge/licen%C3%A7a-MIT-blue.svg)](LICENSE)
[![Código aberto](https://img.shields.io/badge/c%C3%B3digo-aberto-brightgreen.svg)](#-código-aberto-licença-e-créditos)
![Windows 10/11 x64](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D6)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4)

[Download](#-download) · [Recursos](#-recursos) · [Capturas](#%EF%B8%8F-capturas-de-tela) · [Como o desfazer funciona](#%EF%B8%8F-como-o-desfazer-funciona) · [Compilar](#%EF%B8%8F-compilar-a-partir-do-código) · [English](#-english)

<img src="docs/images/painel.png" width="820" alt="Painel do Gueibs Optimizer com a pontuação de otimização e o Boost em 1 clique">

</div>

> [!WARNING]
> **Este programa altera o Windows**: registro, serviços, tarefas agendadas, plano de energia, apps instalados e configurações de rede. Todo ajuste guarda o valor anterior e pode ser desfeito, mas **o uso é por sua conta e risco**, sem garantia de nenhum tipo (veja a [LICENSE](LICENSE)). Antes de usar, crie um ponto de restauração (o app oferece isso) e, se quiser ver tudo sem mudar nada, abra com `--dry-run`.

## ✨ Por que este otimizador

- **Tudo é reversível.** Cada ajuste salva o valor original (com o tipo do registro) antes de mudar, e tem botão **Desfazer**.
- **Nada de promessas.** A pontuação é lida do estado real do sistema e os números mostrados são medidos. O ganho de FPS depende do seu hardware.
- **Seguro com anti-cheat.** Sem injeção de DLL, sem hooks gráficos e sem ler a memória de jogos. O FPS vem só de eventos ETW via PresentMon.
- **Sem desligar a sua proteção.** O Defender, o Firewall e o UAC nunca são desligados.
- **Transparente.** Cada ajuste mostra o que muda, o risco (Baixo, Médio ou Alto) e como desfazer, no botão **i** do cartão.
- **Sem telemetria própria** e sem downloads de fontes desconhecidas: só winget ou páginas oficiais.

## 📥 Download

1. Baixe o **`GueibsOptimizer-Setup-<versão>.exe`** na página de [Releases](https://github.com/Gueibsz/GueibsOptimizer/releases/latest).
2. Execute o instalador. Ele pede permissão de administrador, porque o app precisa dela para alterar o Windows.
3. Abra o **Gueibs Optimizer** pelo menu Iniciar.

### 🧩 Componentes instalados junto (obrigatórios)

Durante a instalação, o instalador **sempre baixa e instala, de forma nativa, os dois componentes que o app usa**. Não há opção para desmarcar, e eles aparecem listados na tela "Pronto para instalar":

| Componente | Para que serve | De onde vem |
|---|---|---|
| Driver **PawnIO** | Temperatura, clock e potência da CPU no Hardware Monitor | winget, pacote `namazso.PawnIO` (driver assinado) |
| **Intel PresentMon** | Contador de FPS do overlay (eventos ETW, sem injeção) | Release oficial da Intel no GitHub ([GameTechDev/PresentMon](https://github.com/GameTechDev/PresentMon)), com a assinatura digital da Intel verificada |

- Os arquivos **não vêm embutidos** no instalador: são baixados na hora, sempre da fonte oficial. Por isso a instalação precisa de internet.
- Os dois servem para **qualquer fabricante**. O PawnIO lê os sensores de processadores Intel e AMD Ryzen. O PresentMon, apesar de ser da Intel, mede o FPS com placas NVIDIA, AMD e Intel.
- Drivers de vídeo e de chipset (NVIDIA, AMD, Intel) **não** são instalados pelo app, porque não há pacote oficial deles no winget. O Check-up avisa quando o driver está antigo ou faltando e mostra a página oficial do fabricante.
- Se o download falhar (sem internet ou sem winget), o app é instalado mesmo assim e oferece o componente de novo na tela correspondente.
- **Na desinstalação, os dois saem junto.** O PresentMon baixado pelo app é apagado. O PawnIO é desinstalado **se foi o Gueibs Optimizer que o instalou**. Se ele já existia antes, porque o Fan Control ou o Libre Hardware Monitor o instalaram por exemplo, continua no PC para não quebrar esses programas.

### 🔄 Atualizar de uma versão antiga

**Pelo próprio app:** em **Configurações > Atualização do app**, o botão "Procurar e instalar atualização" consulta a última release deste repositório no GitHub. Se houver versão nova, ele pergunta antes de baixar e só roda o instalador se o SHA-256 bater com o `.sha256` do release (e com o digest informado pelo GitHub, quando existe). Depois o app fecha, o instalador atualiza sem perguntas e o app abre de novo. Com `--dry-run`, ele só diz o que faria. Esse botão chegou na 2.8, então funciona a partir da atualização 2.8 → 2.9; antes disso, use o instalador:

**Basta baixar e rodar o instalador da versão mais recente.** Não precisa desinstalar antes. O instalador reconhece a versão instalada, inclusive as antigas chamadas GameOptimizer. A tela "Pronto para instalar" mostra *"Atualização: a versão X instalada será atualizada para a Y"*. Ele então:

- fecha o app, se estiver aberto, e atualiza os arquivos na mesma pasta;
- **mantém** as configurações, os perfis, os jogos e o histórico da Restauração, com os valores originais para desfazer;
- migra o que versões antigas deixaram: nomes antigos de dados, tarefas e plano de energia, além do exe e dos atalhos antigos;
- instala os componentes que estiverem faltando.

Os ajustes já aplicados continuam aplicados e podem ser desfeitos normalmente pela versão nova.

**Requisitos:** Windows 10 (2004 ou mais novo) ou Windows 11, **x64**, conta de administrador. Para instalar programas pelo catálogo, o **winget** (Instalador de Aplicativo da Microsoft Store).

> [!NOTE]
> O instalador **não tem assinatura de código** (o certificado é pago). Na primeira execução, o SmartScreen mostra "O Windows protegeu o computador": clique em **Mais informações → Executar assim mesmo**. Alguns antivírus podem acusar um **falso positivo**, comum em otimizadores porque eles alteram registro e serviços. Para conferir o arquivo, compare o SHA-256 com o `.sha256` publicado no release:
>
> ```powershell
> Get-FileHash .\GueibsOptimizer-Setup-3.4.exe -Algorithm SHA256
> ```
>
> Se preferir, compile você mesmo (veja abaixo).

## 🚀 Recursos

| Área | O que tem |
|---|---|
| **Painel** | Pontuação de 0 a 100 lida do sistema, **Boost em 1 clique** com resumo "antes → depois" medido, níveis Baixo/Médio/Alto/Máximo e **Extremo** (opcional, só desempenho) com o progresso do nível em porcentagem (100% quando o nível está completo), cartões de RAM (com "Limpar lista de espera" manual, antes e depois medidos), CPU, limpeza e pontos de restauração, e **"O que seu PC precisa"**: diagnóstico rápido só de leitura (limite de desempenho da CPU, erros de hardware WHEA, saúde dos discos) |
| **Otimizações** | Plano de energia, Modo de Jogo, GPU (HAGS, Game DVR, otimizações para jogos em janela), mouse e teclado, privacidade e IA (telemetria, Copilot, Recall, Click to Do, IA do Paint, anúncios), preferências do Explorer e da barra de tarefas, políticas do Edge e do Brave, drivers fora do Windows Update, menu F8 de recuperação, correção de tela piscando (MPO), DNS, recursos opcionais e modos seguros do Windows Update |
| **Windows** | Limpeza com prévia do tamanho, inicialização limpa (desativa sem apagar; inclui tarefas de logon e serviços de outros fabricantes, que passam para Manual), manutenção (CHKDSK /scan com reparo, DISM, SFC, análise e limpeza do repositório de componentes sem /ResetBase, verificação do MRT só de detecção, armazenamento reservado com desfazer, backup automático do registro), diagnóstico de disco que aponta o processo culpado, serviços pouco usados com lista fechada e "Restaurar serviços originais", correções de rede, Windows Update, Store, cache de ícones, relógio e winget |
| **Por sua conta** | Itens que o app não recomenda, liberados por escolha de quem usa: desligar o Windows Update, remover o Edge, desligar o BitLocker, desligar o Teredo, servidor SSH, agrupar os serviços do svchost, entrada automática sem senha (senha só no cofre do LSA), O&O ShutUp10++ baixado do site oficial com a assinatura conferida e ISO do Windows 11 sem requisitos de TPM e Inicialização Segura. Risco Alto, confirmação dupla, fora do Boost, dos níveis e da pontuação. Defender, Firewall e UAC continuam fora do app |
| **Debloat** | Remoção dos apps da Store que você marcar, com lista de protegidos que nunca entram e predefinições Leve/Equilibrado/Agressivo |
| **Ferramentas** | Overlay de FPS e 1% low sem injeção, gravar e comparar o FPS antes e depois dos ajustes (só diz que melhorou quando a diferença passa da variação normal da medição), medidor de latência de DPC/ISR que aponta o driver que trava o processador (rastreamento de eventos do kernel, só leitura), ping e teste de velocidade, polling rate do mouse (Raw Input), teste do monitor (UFO, ghosting), Hardware Monitor com temperaturas comparadas ao limite do fabricante (só sob carga), Check-up (dual channel, XMP/EXPO, Resizable BAR, boost da CPU, PCIe, driver de vídeo e driver de chipset AMD, com guia da BIOS sem alterá-la), uso do app da NVIDIA, economia de energia do adaptador de rede com volta automática em 60 s e mouse identificado com link para o software oficial |
| **Intel, AMD e NVIDIA** | Reconhece processadores Intel (Core, Core Ultra) e AMD (Ryzen, Ryzen X3D, Ryzen AI, Ryzen Z de portáteis, Threadripper, Athlon), placas NVIDIA GeForce, AMD Radeon (RX, Vega, VII, Pro e integradas) e Intel Arc. Os sensores mostram a placa de vídeo dedicada mesmo com vídeo integrado, e o Check-up indica a página oficial de drivers de cada fabricante |
| **Meu PC** | Cards ao vivo de placa de vídeo, processador, memória, armazenamento, placa-mãe e monitor, com anéis de uso, temperatura, clock e consumo (traço quando o sensor não existe, nunca zero inventado), gráfico dos últimos 60 s, carrossel para várias GPUs, discos e monitores, e ilustrações próprias. Abaixo, abas de detalhes com copiar valor e copiar tudo, e "Exportar relatório…" em .txt, .html ou .json, sem identificadores por padrão e sem nome de usuário, nome do computador, MAC ou IP. Só lê: nada é alterado |
| **Meus Jogos** | Detecção de jogos da Steam, Epic e outros launchers, GPU de alto desempenho e prioridade por jogo, presets gráficos por nível do PC e o Modo Jogo automático, que também abaixa a prioridade de programas pesados em segundo plano durante o jogo |
| **Instalar Apps** | Catálogo de 264 programas com IDs do winget validados, instalação em fila, atualização em 1 clique e assistente para Windows recém-formatado, que também pode copiar os ajustes de usuário para as contas criadas depois |
| **Perfis e Restauração** | Perfis `.gopro` validados por schema, histórico de ajustes, desfazer um, desfazer tudo e atalho para o Restaurar Sistema |
| **Interface** | Português do Brasil, inglês e espanhol, temas escuro, claro e **Gamer** (bordas em degradê, brilho na cor de destaque e títulos em fonte técnica) e cor de destaque personalizável |

## 🖼️ Capturas de tela

<table>
  <tr>
    <td><img src="docs/images/otimizacoes.png" alt="Lista de ajustes com risco, pontos e botão Desfazer"></td>
    <td><img src="docs/images/instalar-apps.png" alt="Catálogo de programas com instalação em fila pelo winget"></td>
  </tr>
  <tr>
    <td align="center">Cada ajuste com o risco, os pontos e o botão Desfazer</td>
    <td align="center">Catálogo de programas instalados pelo winget</td>
  </tr>
  <tr>
    <td colspan="2"><img src="docs/images/dashboard-en-light.png" alt="Painel em inglês com o tema claro"></td>
  </tr>
  <tr>
    <td colspan="2" align="center">Tema claro e interface em inglês</td>
  </tr>
</table>

## ↩️ Como o desfazer funciona

1. **Antes de qualquer alteração**, o valor anterior vai para `%AppData%\GueibsOptimizer\backup.json`, com o tipo do registro (DWORD, String, Binário…), se o valor existia e qual chave foi criada pelo app. Reaplicar um ajuste nunca sobrescreve esse original.
2. Estados que não são de registro (plano de energia anterior, tipo de inicialização de serviços, tarefas, DNS, exclusão do Defender, itens de inicialização) ficam no mesmo arquivo.
3. **Desfazer** restaura em ordem inversa: valores que não existiam são apagados, chaves criadas pelo app são removidas se ficarem vazias e os valores voltam com o tipo original.
4. O Boost, os níveis, os perfis, o Debloat e o assistente de formatação podem criar um **ponto de restauração do Windows** antes de começar. Se o Windows recusar (Proteção do Sistema desligada ou limite de 1 ponto a cada 24 h), o app explica e pergunta se deve continuar.
5. O estado de cada ajuste é **lido do sistema**, então a tela mostra a realidade mesmo se algo for desfeito fora do app.
6. **Exceção:** remover apps da Store e desinstalar o OneDrive não são 100% reversíveis. O desfazer reinstala pelo winget ou pela Store quando há um ID confirmado.

## 🧾 Ajustes e riscos

Os ajustes que contam pontos somam 100. Os que não se aplicam à sua versão do Windows (ex.: Recall no Windows 10) saem do total. Ajustes de risco **Médio** ficam fora do Boost salvo indicação, e os de risco **Alto** pedem confirmação dupla.

<details>
<summary><b>Desempenho, jogos e entrada</b></summary>

| Ajuste | O que faz | Risco | Observação |
|---|---|---|---|
| Plano de energia de alto desempenho | Cria e ativa "Gueibs Optimizer Performance" (Desempenho Máximo ou Alto Desempenho), em camadas por nível | Baixo | Mais consumo e calor; em notebook, só na tomada |
| Modo de Jogo e prioridade multimídia | Liga o Modo de Jogo e prioriza a tarefa "Games" do MMCSS | Baixo | |
| HAGS | Agendamento de GPU acelerado por hardware (`HwSchMode=2`) | Médio | Requer reinício |
| Desativar Game DVR | Desliga a gravação em segundo plano da Xbox Game Bar | Baixo | |
| Otimizações para jogos em janela | Liga a opção do Windows 11 (22H2+) que faz jogos DirectX 10 e 11 em janela ou sem bordas mostrarem os quadros com menos atraso | Baixo | Opcional, fora do Boost. Troca só a parte SwapEffectUpgradeEnable do valor e preserva as outras opções de elementos gráficos (formato conferido vendo o próprio Windows gravar) |
| Desativar aceleração do mouse | `MouseSpeed`/`MouseThreshold1/2` = 0 | Baixo | Efeito completo após logoff |
| Repetição de teclado mais rápida | Atraso mínimo e repetição máxima | Baixo | Efeito após logoff |
| Atalhos de acessibilidade | Desliga os atalhos de Teclas de Aderência, Filtro e Alternância | Baixo | Efeito após logoff |
| Game Booster | Prioridade Alta para jogos da lista `games.json` (nunca Tempo Real) | Baixo | Restaura ao fechar o jogo |
| Modo Jogo automático | Ao abrir um jogo: plano de energia de desempenho (não troca na bateria), fecha com educação os programas que você escolheu e, se pedido, libera RAM | Baixo | Ao fechar o jogo, volta o plano anterior e reabre os programas. Nunca encerra à força e nunca toca em Windows, segurança, anti-cheat ou lançadores |
| Prioridade do segundo plano (Modo Jogo) | Durante o jogo, programa da sua sessão que use 10% ou mais de todo o processador por cerca de 10 s passa para a prioridade Abaixo do normal | Baixo | Volta para Normal quando se acalma ou quando o jogo fecha (e na próxima abertura do app, se ele cair no meio). Só mexe em prioridade Normal; nunca no jogo, em serviços, Windows, segurança, anti-cheat, lançadores ou na lista Nunca abaixar |
| Memória em espera (Modo Jogo) | Durante o jogo, se a memória livre cair abaixo de 1 GB e a memória em espera passar de 1 GB, esvazia a lista em espera (no máximo uma vez por minuto, critério do ISLC) | Baixo | Opcional, desligado por padrão. Nada fica alterado; na maioria dos PCs não muda o FPS, ajuda quando a memória livre fica perto de zero e o jogo engasga |
| Por jogo: GPU de alto desempenho e prioridade de CPU | `UserGpuPreferences` e `PerfOptions` (IFEO) | Baixo / Médio | Na tela Meus Jogos |
| Desativar ou manter a hibernação | `powercfg /hibernate` | Médio / Baixo | Fora do Boost |

</details>

<details>
<summary><b>Privacidade e IA</b></summary>

| Ajuste | Risco | Observação |
|---|---|---|
| Reduzir telemetria (`AllowTelemetry=0`, sem pedidos de feedback) | Baixo | No Home e no Pro o mínimo efetivo é "Obrigatório" |
| Serviços de telemetria (`DiagTrack`, `dmwappushservice`) | Médio | |
| Telemetria: tarefas agendadas (CEIP, Application Experience, Diagnosis; lista fechada em `Data/telemetry-tasks.json`) | Baixo | Só desativa, nunca exclui; guarda o estado de cada tarefa e mostra "Desviado" se o Windows reativar |
| Desativar o Copilot (política e botão da barra) | Baixo | Windows 11 22H2+ |
| Bloquear capturas do Recall (`DisableAIDataAnalysis`) | Baixo | Windows 11 24H2+ |
| Recurso opcional Recall | Médio | Requer reinício |
| Desligar a IA do Paint (Image Creator, Cocreator, preenchimento generativo) | Baixo | Windows 11 22H2+ atualizado; políticas do Policy CSP WindowsAI |
| Desligar o Click to Do (`DisableClickToDo`) | Baixo | Windows 11 24H2+; a Microsoft ainda lista a política como prévia |
| Sugestões, anúncios e ID de publicidade | Baixo | |
| Sugestões no Iniciar e na tela de bloqueio, Widgets, Bing na pesquisa | Baixo | Widgets só no Windows 11 |
| Histórico de atividades, recursos para consumidores, telemetria do PowerShell 7 | Baixo | |
| Rastreamento de localização, apps em segundo plano | Médio | Fora do Boost |
| Políticas do Edge (impulso de inicialização, segundo plano, sugestões, dados, barra lateral) | Baixo | Não desinstala o Edge |

Na tela **Defender e IA**, o interruptor **Telemetria** aplica ou desfaz juntos a política, os serviços e as tarefas agendadas, com ponto de restauração antes de aplicar. Ele fica vermelho (Ligada), amarelo (Parcial) ou verde (Desabilitada), e o detalhe mostra cada tarefa com o estado atual, o original guardado e o botão "Reativar esta tarefa". Isso reduz coleta e atividade em segundo plano, mas não zera a comunicação com a Microsoft: Windows Update, Defender e a Store continuam enviando dados próprios. Nas edições Home e Pro, o nível 0 da política vale como "Obrigatório" ([documentação da Microsoft](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-system#allowtelemetry)). Não espere ganho de FPS.

</details>

<details>
<summary><b>Windows, rede e aparência</b></summary>

| Ajuste | Risco | Observação |
|---|---|---|
| Serviços pouco usados em Manual (lista fechada em `Data/services-manual.json`) | Médio | Nunca Defender, Firewall, Windows Update, rede ou áudio |
| Sensor de Armazenamento desligado, "Finalizar tarefa" na barra | Baixo | |
| DNS por adaptador (Cloudflare, Google, Quad9, AdGuard ou personalizado) | Baixo | Desfazer volta ao DNS anterior |
| Preferir IPv4 / desativar IPv6 | Médio | Fora do Boost |
| Modos do Windows Update: Padrão, Somente segurança, Pausar até 35 dias | Baixo / Médio | Nesta tela não existe "desativar de vez" (só na página Por sua conta) |
| Recursos opcionais (.NET 3.5, Hyper-V, WSL, Sandbox…) | Médio | Hyper-V pode afetar jogos e anti-cheat |
| OneDrive: política de sincronização / desinstalar | Médio / Alto | Desinstalar pede confirmação dupla |
| Efeitos visuais para desempenho, menu de contexto clássico | Baixo | Preferência |
| Relógio do hardware em UTC (dual boot), desativar Intel LMS | Médio | Fora do Boost |
| Preferências do Explorer (extensões, ocultos, NumLock, tema escuro, Snap, barra de tarefas…) | Baixo | Não contam pontos |
| Debloat de apps da Store | Médio a Alto | Protegidos nunca são removidos; não é 100% reversível |
| Exclusão do Defender **só da pasta do app** | Baixo | Opcional, com confirmação |
| Edge e Brave por política (compras, Rewards, sugestões, atalho; extras do Brave) | Baixo | Fora do Boost |
| Drivers fora do Windows Update, WPBT, menu F8 (bcdedit), correção do MPO | Médio | Fora do Boost; o F8 mexe no BCD com desfazer exato |
| Armazenamento reservado (DISM) | Médio | Na Manutenção, com desfazer na Restauração |
| Página **Por sua conta**: Windows Update desligado, Edge removido, BitLocker desligado, Teredo desligado, servidor SSH, svchost agrupado | **Alto** | Só nessa página, com confirmação dupla e desfazer na Restauração. O desfazer do Edge (reinstala pelo winget) e do BitLocker (chave de recuperação nova) não é exato |
| Entrada automática sem senha, O&O ShutUp10++, ISO sem requisitos | **Alto** | Na mesma página. A senha fica só no cofre do LSA; o ShutUp10++ é de terceiros e fica fora do desfazer; o ISO original não muda |

</details>

<details>
<summary><b>Nível Extremo (risco Alto, só desempenho)</b></summary>

Escolhido no Painel em **Nível de desempenho > Extremo**. Fica fora do Boost em 1 clique e da pontuação, e pede **duas confirmações** que listam o que muda e o que se perde. Não mexe em Defender, Firewall, UAC, Windows Update nem nas proteções do processador.

| Ajuste | O que faz | Risco | O que você perde |
|---|---|---|---|
| Desligar a indexação da Pesquisa | Serviço WSearch desativado | Alto | Pesquisa do Windows lenta e sem conteúdo de arquivos |
| Desligar o SysMain | Serviço SysMain desativado | Alto | Programas abrem mais devagar em HDD |
| Otimização de Entrega sem compartilhamento | Política DODownloadMode = 0 | Alto | Cada PC da casa baixa as atualizações da internet |
| Desligar o Power Throttling | Política PowerThrottlingOff = 1 | Alto | Mais consumo e calor; bateria dura menos |
| Agendador multimídia todo para o jogo | MMCSS SystemResponsiveness = 10 e NetworkThrottlingIndex = 0xFFFFFFFF | Alto | Downloads e chamadas mais lentos durante o jogo |
| Desligar o Relatório de Erros | Política WER Disabled = 1 e serviço WerSvc desativado | Alto | Sem relatórios quando um jogo trava |
| Resolução do timer global (Windows 11) | GlobalTimerResolutionRequests = 1: o pedido de timer mais preciso de qualquer programa vale para todos, como antes do Windows 10 2004. Valor não documentado pela Microsoft; precisa reiniciar | Alto | Mais consumo de energia e bateria; a maioria dos jogos não muda (já pede a própria resolução) |

</details>

A chave exata de cada ajuste aparece no botão **i** de cada cartão e em [`Data/tweaks.json`](GameOptimizer/src/GueibsOptimizer/Data/tweaks.json).

## ⌨️ Opções de linha de comando

| Argumento | O que faz |
|---|---|
| *(nenhum)* | Abre o app normalmente. |
| `--dry-run` | **Modo simulação**: abre a interface, mas nada é alterado. Tudo o que seria feito aparece em *Atividade* e no log. |
| `--report` | Sem janela: grava em `%AppData%\GueibsOptimizer\logs\` o estado de cada ajuste e o que o Boost alteraria. |
| `--weekly` | Limpeza semanal silenciosa, usada pela tarefa agendada se você a ativar. |
| `--apply-profile <nome ou arquivo.gopro>` | Sem janela, como administrador: aplica um perfil (o mesmo plano da tela Perfis: aplica o que falta e desfaz o que não faz parte dele). Cria um ponto de restauração antes e para se ele falhar. Com `--dry-run`, só mostra o plano. Códigos de saída: 0 ok, 1 alguma falha, 2 perfil não encontrado ou arquivo recusado, 3 sem administrador, 4 ponto de restauração falhou. |
| `--apply-profile ... --no-restore-point` | Igual, sem criar o ponto de restauração. |
| `--screenshots <pasta>` | Em simulação, salva um PNG de cada página e fecha. |
| `--screenshots <pasta> --fullscreen` | Igual, mas no tamanho da tela inteira (mais informação em cada captura). |
| `--selftest --suite <nome> --report <arquivo.json>` | **Altera o sistema de verdade**: bateria de testes de desenvolvimento que aplica e reverte cada ajuste. Não use no seu PC principal. |

## 🛠️ Compilar a partir do código

Pré-requisito: **.NET SDK 8** (fixado em `GameOptimizer/global.json`).

```powershell
git clone https://github.com/Gueibsz/GueibsOptimizer.git
cd GueibsOptimizer/GameOptimizer
dotnet build GueibsOptimizer.sln -c Release
dotnet test GueibsOptimizer.sln -c Release
```

Testes que precisam de internet, jogos instalados ou hardware real ficam marcados com `[Trait("Category", "RequiresHardware")]`. O CI os exclui:

```powershell
dotnet test GueibsOptimizer.sln -c Release --filter "Category!=RequiresHardware&Category!=RequiresAdmin&Category!=RequiresHKLM"
```

Executável único, já com o runtime .NET:

```powershell
dotnet publish src/GueibsOptimizer -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

Instalador: instale o **Inno Setup 6 ou 7** (`winget install --id JRSoftware.InnoSetup -e`) e rode `tools\build-installer.ps1`. O resultado é `dist\GueibsOptimizer-Setup-<versão>.exe`.

Releases são automáticos: ao enviar uma tag `v*` (ex.: `v2.2`), o workflow [`release.yml`](.github/workflows/release.yml) roda os testes, gera o instalador e o `.sha256` dele e cria o release.

<details>
<summary><b>Estrutura do repositório</b></summary>

```
.
├── GameOptimizer/
│   ├── GueibsOptimizer.sln
│   ├── src/GueibsOptimizer/         app WPF (Core, Models, Services, ViewModels, Views, Resources, Data)
│   ├── tests/GueibsOptimizer.Tests/ testes xUnit
│   ├── installer/                   script do Inno Setup
│   ├── package/                     LEIA-ME e avisos de licença
│   └── tools/                       validação do catálogo, ícones e instalador
├── docs/images/                     capturas de tela do README
└── .github/                         CI, release e modelos de issue
```

</details>

## ⚠️ Limitações conhecidas

- **O FPS precisa do PresentMon de console**, que não vem no repositório. O instalador o baixa automaticamente. No `.zip`, ou se o download falhar, o botão "Baixar PresentMon oficial" busca a release de [GameTechDev/PresentMon](https://github.com/GameTechDev/PresentMon) e só aceita o arquivo com assinatura válida da Intel. Também dá para apontar um `.exe` manualmente.
- **O overlay não aparece sobre jogos em tela cheia exclusiva.** Use tela cheia sem bordas ou janela.
- **Temperatura, clock e potência da CPU** exigem o driver **PawnIO**: o instalador o instala pelo winget, e o app oferece de novo se tiver falhado. Sem ele, GPU, RAM e discos continuam funcionando.
- **Dual channel e XMP/EXPO são estimativas**, porque o Windows não informa o modo real.
- **O link PCIe cai em repouso** por economia de energia. Meça com um jogo aberto.
- **Polling de 4000/8000 Hz** pode ser medido abaixo do real em alguns sistemas.
- Mudanças de mouse, teclado e acessibilidade só valem por completo após **logoff**. HAGS, Recall e recursos opcionais, após **reinício**.
- **Não é testável no CI** e precisa de um PC real: overlay sobre um jogo, captura de FPS, polling do mouse, teste do monitor, sensores e ajustes que exigem reinício.

## 🔒 Segurança e privacidade

- Sem injeção de DLL, hooks gráficos ou leitura de memória de jogos.
- A única mudança no Defender é, opcionalmente, **adicionar a pasta do próprio app** como exclusão. Raiz de disco e pastas do sistema são recusadas.
- Arquivos `.gopro` importados são validados e só podem conter IDs de ajustes conhecidos. Nada do arquivo é executado.
- O teste de velocidade usa os endpoints públicos da Cloudflare e envia apenas bytes zerados.
- Para reportar uma vulnerabilidade, veja o [SECURITY.md](SECURITY.md).

## 🤝 Contribuindo

Sugestões e correções são bem-vindas. Leia o [CONTRIBUTING.md](CONTRIBUTING.md) e use os modelos de issue para bugs (informe a versão do Windows) e sugestões.

## 📄 Código aberto, licença e créditos

O Gueibs Optimizer é **software livre e de código aberto**, distribuído sob a [licença MIT](LICENSE). Na prática, você pode:

- **usar** o app de graça, em casa ou no trabalho;
- **estudar e modificar** o código-fonte;
- **redistribuir** cópias, originais ou modificadas, inclusive em projetos comerciais.

A única condição é manter o aviso de copyright e o texto da licença nas cópias. O software é fornecido **"como está", sem garantia de nenhum tipo**. Todo o código está neste repositório, sem partes fechadas e sem telemetria. Para relatar falhas de segurança, veja o [SECURITY.md](SECURITY.md). As licenças das bibliotecas usadas (CommunityToolkit.Mvvm, LibreHardwareMonitorLib, System.Management) estão em [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Nenhum binário de terceiros fica no repositório. O Intel PresentMon e o PawnIO são baixados pelo instalador, das fontes oficiais, no momento da instalação. O Inno Setup e os programas do catálogo são baixados pelo usuário, se quiser. Os ícones do app são originais, gerados por `tools/make-icon.ps1`. A lista de ajustes do [WinUtil](https://github.com/ChrisTitusTech/winutil) (MIT) serviu só de referência; o código é original.

---

## 🌎 English

**Gueibs Optimizer** is a gaming PC optimizer for Windows 10/11 x64, written in C# / .NET 8 / WPF. It is **free and open-source software** under the [MIT license](LICENSE): you can use, study, modify and redistribute it (including commercially) as long as the copyright notice and license text are kept. It comes **as is, without warranty**.

> [!WARNING]
> It changes Windows (registry, services, scheduled tasks, power plan, installed apps, network settings). Every tweak stores the previous value and can be undone, but **you use it at your own risk**, with no warranty. Try `--dry-run` first and keep a restore point.

- **Download:** get `GueibsOptimizer-Setup-<version>.exe` from [Releases](https://github.com/Gueibsz/GueibsOptimizer/releases/latest). The installer is **not code-signed**: SmartScreen and some antivirus products may flag it (false positive). Check the SHA-256 against the release `.sha256` file, or build it yourself.
- **Bundled components (mandatory):** during setup the installer always downloads and installs the **PawnIO** driver (winget `namazso.PawnIO`, CPU sensors) and **Intel PresentMon** (official Intel release, signature verified, FPS counter). They are not embedded in the installer and need internet; if a download fails, the app still installs and offers it again. Both are removed on uninstall (PawnIO only if Gueibs Optimizer installed it). Both work with any vendor: PawnIO reads Intel and AMD Ryzen sensors, and PresentMon measures FPS on NVIDIA, AMD and Intel graphics.
- **Intel, AMD and NVIDIA:** recognizes Intel Core/Core Ultra and AMD Ryzen (X3D, AI, Z handheld), Threadripper and Athlon CPUs, and NVIDIA GeForce, AMD Radeon (RX, Vega, VII, Pro, integrated) and Intel Arc graphics. Sensors follow the dedicated GPU even when an integrated one exists. The Check-up verifies the graphics driver (any vendor) and the AMD chipset driver, pointing to each vendor's official driver page (drivers are not downloaded by the app).
- **Updating:** just run the latest installer over the installed version, with no need to uninstall first. It detects the installed version, keeps settings, profiles and the restore history, and migrates items from older versions.
- **Features:** live 0–100 score read from the real system state, one-click Boost with measured before/after numbers, performance levels up to an optional **Extreme** level (High-risk, performance-only tweaks, double confirmation, never touching security), power, Game Mode, GPU and input tweaks, privacy and AI (telemetry, Copilot, Recall), cleanup, startup manager, DISM/SFC maintenance, Store app debloat with a protected list, DNS, optional features, safe Windows Update modes, FPS overlay without injection (PresentMon/ETW), network, mouse polling and monitor tests, hardware monitor with manufacturer temperature limits, a read-only quick diagnosis (CPU performance limit, WHEA errors, disk health), disk and component store (DISM) tools, reserved storage and registry backup, Edge and Brave policies, drivers kept out of Windows Update, the F8 recovery menu, an MPO flicker fix, an opt-in "At your own risk" page (turn off Windows Update, remove Edge, turn off BitLocker, Teredo, OpenSSH server, svchost grouping, automatic sign-in with the password kept in the LSA vault, O&O ShutUp10++ with signature check and a Windows 11 ISO without the TPM/Secure Boot checks; never Defender, Firewall or UAC), network adapter power saving with a 60 s auto-revert, profiles and a winget app installer (264 validated IDs). UI in Portuguese, English and Spanish.
- **Rollback:** previous values (with the registry type and "did not exist" state) are saved to `%AppData%\GueibsOptimizer\backup.json` and restored in reverse order. Removing Store apps is not fully reversible.
- **Requirements:** Windows 10 2004+ or 11 x64, administrator rights, winget for app installs, .NET 8 SDK to build.
- **Build:** `cd GameOptimizer`, then `dotnet build GueibsOptimizer.sln -c Release` and `dotnet test GueibsOptimizer.sln -c Release`.
- **Anti-cheat safe:** no DLL injection, no graphics hooks, no game memory access. Defender, Firewall and UAC are never turned off.
