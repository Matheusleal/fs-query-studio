# Proposta: Modularização Arquitetural e Desacoplamento de Componentes

## Contexto e Motivação
O **F# Query Studio** possui atualmente um alto acoplamento em dois projetos centrais:
1. `FSharpQueryStudio.Connectors`: Agrupa conectores de banco/arquivos, tradução LINQ para SQL (pushdown), dialetos relacionais, geradores de entidades (`EntityBackgroundGenerator`), geradores de dados de amostra sintéticos e engine de staging SQLite.
2. `FSharpQueryStudio.Worker`: O arquivo `Handlers.fs` possui mais de 1.600 linhas, concentrando rotas de execução, análise de código, gestão de conexões, paginação de resultados e operações de workspace.

Esta mudança inicia a execução do plano diretor de modularização arquivado em `docs/proposals/proposta-modularizacao-arquitetural-e-desacoplamento-de-componentes.md`, desacoplando o núcleo de consulta relacional para um projeto dedicado (`FSharpQueryStudio.QueryEngine`), modularizando os handlers do Worker e preparando a base para suporte a C# e execução poliglota sem duplicidade de código.

---

## Intent Block

```text
Intent Block:
Goal:        Modularizar a arquitetura do F# Query Studio, extraindo a engine de consulta relacional (QueryEngine) e decompondo os handlers do Worker em módulos de domínio coesos.
Expectation: O núcleo de tradução LINQ/FSQL para SQL e dialetos relacionais torna-se um componente isolado e independente de conectores de dados ou drivers externos, enquanto os handlers do Worker tornam-se modulares e de fácil manutenção, mantendo 100% de paridade funcional e cobertura de testes.
Action:      Criar FSharpQueryStudio.QueryEngine contendo SqlDialect, SqlPushdownPlan, RecordReaders, ExpressionPushdownTranslator, SqlPushdownQuery e SqlComputationExtensions; atualizar referências da solution; e decompor Handlers.fs em módulos especializados por domínio.
Result:      Redução substancial do acoplamento, tempo de compilação otimizado, 100.00% de cobertura de código preservada, Fantomas em conformidade e suporte arquitetural para execução C# / polyglot.
```
