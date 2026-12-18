using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.ViewModels;

/// <summary>Atalho para uma ferramenta nativa do Windows (lista fechada; nada é alterado).</summary>
public sealed record ClassicShortcut(string Title, string Target, string Description, string Glyph);

/// <summary>9.8: abre painéis clássicos do Windows. Só abre; não muda configuração nenhuma.</summary>
public sealed partial class ShortcutsViewModel(Logger logger) : ObservableObject
{
    public static readonly IReadOnlyList<ClassicShortcut> All =
    [
        new("Painel de Controle", "control.exe", "O Painel de Controle clássico.", ""),
        new("Gerenciador de Dispositivos", "devmgmt.msc", "Drivers e dispositivos do PC.", ""),
        new("Serviços", "services.msc", "Serviços do Windows e seus tipos de inicialização.", ""),
        new("Gerenciamento de Disco", "diskmgmt.msc", "Partições e volumes dos discos.", ""),
        new("Opções de Energia", "powercfg.cpl", "Planos de energia.", ""),
        new("Conexões de Rede", "ncpa.cpl", "Adaptadores de rede.", ""),
        new("Som", "mmsys.cpl", "Dispositivos de reprodução e gravação.", ""),
        new("Programas e Recursos", "appwiz.cpl", "Desinstalar programas clássicos.", ""),
        new("Propriedades do Sistema", "sysdm.cpl", "Nome do PC, memória virtual, efeitos visuais e Proteção do Sistema.", ""),
        new("Visualizador de Eventos", "eventvwr.msc", "Logs de erros e avisos do Windows.", ""),
        new("Mouse", "main.cpl", "Propriedades clássicas do mouse.", ""),
        new("Configurações do Windows", "ms-settings:", "O app Configurações.", ""),
        new("Gerenciamento do Computador", "compmgmt.msc", "Tarefas agendadas, logs, usuários, discos e serviços numa só janela.", "\uE7F4"),
        new("Impressoras", "ms-settings:printers", "Impressoras e scanners instalados.", "\uE749"),
        new("Região", "intl.cpl", "Formato de data, hora, números e moeda.", "\uE774"),
        new("Data e Hora", "timedate.cpl", "Fuso horário, relógios adicionais e sincronização da hora.", "\uE823"),
        new("Segurança e Manutenção", "wscui.cpl", "Mensagens de segurança, histórico de confiabilidade e manutenção automática.", "\uEA18"),
        new("Firewall do Windows", "firewall.cpl", "Ver o estado do firewall e liberar programas (o app nunca muda o firewall sozinho).", "\uE83D"),
        new("Contas de Usuário", "netplwiz", "Usuários do PC e opções avançadas de conta.", "\uE77B"),
        new("Restauração do Sistema", "rstrui.exe", "Voltar o Windows a um ponto de restauração.", "\uE777")
    ];

    public IReadOnlyList<ClassicShortcut> Items => All;

    [ObservableProperty] private string _status = string.Empty;

    [RelayCommand]
    private void Open(ClassicShortcut? s)
    {
        if (s is null || !All.Contains(s)) return;
        try
        {
            Process.Start(new ProcessStartInfo(s.Target) { UseShellExecute = true })?.Dispose();
            logger.Info($"Atalho aberto: {s.Title} ({s.Target}).");
            Status = string.Empty;
        }
        catch (Exception ex)
        {
            logger.Error($"Não foi possível abrir {s.Target}", ex);
            Status = $"Não foi possível abrir {s.Title}.";
        }
    }
}
