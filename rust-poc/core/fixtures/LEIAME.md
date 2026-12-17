# Fixtures do powercfg

As duas saídas foram **montadas**, não capturadas: neste PC de testes o `powercfg` não pode ser executado pela
ferramenta usada no estudo. A estrutura (GUID do plano, do subgrupo e da configuração, mínimo/máximo/incremento
das configurações de faixa, índices possíveis das enumeradas e os dois índices atuais AC/DC no fim do bloco) é a
mesma que o `FakeProcessRunner` dos testes C# gera e que o parser do app já lê em produção. Os GUIDs são os
públicos do Windows (SUB_PROCESSOR, PROCTHROTTLEMIN, PERFBOOSTMODE). Os nomes em pt-BR são aproximados; o
parser não depende deles.
