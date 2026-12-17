namespace GueibsOptimizer.Core;

/// <summary>
/// BUG-057: um erro que se repete a cada atualização da tela abria um aviso dentro do outro (cada MessageBox roda o seu
/// laço de mensagens, que dispara o mesmo erro de novo) até estourar a pilha. Só um aviso por vez; os outros vão só para o log.
/// </summary>
public sealed class UiErrorGate
{
    private bool _showing;

    /// <summary>Mostra o aviso se nenhum outro estiver aberto. Devolve true se mostrou.</summary>
    public bool TryShow(Action show)
    {
        if (_showing) return false;
        _showing = true;
        try { show(); }
        finally { _showing = false; }
        return true;
    }
}
