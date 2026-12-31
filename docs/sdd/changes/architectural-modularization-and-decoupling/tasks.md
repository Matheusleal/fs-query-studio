# Tasks: Modularização Arquitetural e Desacoplamento de Componentes

## Ledger de Tarefas

| Tarefa | Status | Requisito / Critério de Aceite |
|---|---|---|
| **TASK-MOD-001** | `Done` | Extrair o projeto `FSharpQueryStudio.QueryEngine.fsproj` contendo `SqlDialect.fs`, `SqlPushdownPlan.fs`, `RecordReaders.fs`, `ExpressionPushdownTranslator.fs`, `SqlPushdownQuery.fs` e `SqlComputationExtensions.fs`. Adicionar à solution e referenciar em `FSharpQueryStudio.Connectors.fsproj`. |
| **TASK-MOD-002** | `Done` | Criar suíte de testes dedicada `tests/FSharpQueryStudio.QueryEngine.Tests/` cobrindo dialetos, pushdown e translation com 100.00% de cobertura e mínimo de 2 testes por cenário. |
| **TASK-MOD-003** | `Done` | Modularizar os handlers do Worker decompondo `Handlers.fs` em submódulos coesos por domínio (`ExecutionHandlers`, `AnalysisHandlers`, `ConnectionHandlers`, `ResultsHandlers`, `WorkspaceHandlers`, `WorkerDispatcher`). |
| **TASK-MOD-004** | `Done` | Validar conformidade de formatação com Fantomas (`dotnet fantomas build.fsx src tests --check`) em todos os arquivos novos e modificados. |
| **TASK-MOD-005** | `Done` | Executar build completo de release e empacotamento VSIX (`dotnet fsi .\build.fsx release`), garantindo código de saída 0 e zero regressões. |
| **TASK-MOD-006** | `Done` | Extrair o projeto `FSharpQueryStudio.Samples.fsproj` contendo geradores de dados de amostra, scripts de inicialização, templates docker-compose e cadernos bilíngues. Adicionar à solution e referenciar em `Connectors` e `Worker`. |
| **TASK-MOD-007** | `Done` | Criar suíte de testes `tests/FSharpQueryStudio.Samples.Tests/` garantindo validação de geração de samples e cobertura completa com no mínimo 2 testes por cenário. |
| **TASK-MOD-008** | `Done` | Introduzir abstrações de execução (`IEvaluationSession`, `IExecutionEngine`, `SessionKey`) em `FSharpQueryStudio.Execution` para permitir múltiplos runtimes (F#, C#) sem acoplamento direto com o Worker. |
| **TASK-MOD-009** | `Done` | Executar validação de formatação Fantomas, testes automatizados e validação de build de release (`dotnet fsi .\build.fsx release`). |
