# Fixtures do DISM /AnalyzeComponentStore

- `analyze-en-US.txt`: saída de exemplo oficial da Microsoft ("Determine the actual size of the WinSxS folder", learn.microsoft.com).
- `analyze-pt-BR.txt`: **montada**, não capturada. Os rótulos são os nomes dos campos da página pt-BR da mesma documentação
  (a página deixa o exemplo do console em inglês) e os números usam vírgula decimal. O parser procura palavras-chave
  ("Tamanho real", "Compartilhado com", "Backups", "Cache", "recuperáveis", "Limpeza ... recomendada"), não a frase exata,
  justamente porque a saída real em pt-BR não foi conferida num Windows em português.
