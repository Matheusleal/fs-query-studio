# Proposta Técnica: Modularização Arquitetural e Desacoplamento de Componentes
# Technical Proposal: Architectural Modularization & Component Decoupling

**Status:** Proposto / Planejado  
**Data:** Novembro 2026  
**Autores:** F# Query Studio Core Team  
**Metodologia:** Spec-Driven Development (SDD)  

---

## 1. Sumário Executivo e Motivação

O **F# Query Studio** evoluiu rapidamente de uma prova de conceito para uma ferramenta robusta de análise e exploração de dados relacionais e semiestruturados. No entanto, o crescimento acelerado de funcionalidades gerou acoplamento excessivo em pontos críticos da solução:

1. **Monolito `FSharpQueryStudio.Connectors`**: O projeto agrega simultaneamente conectores de dados, engine de tradução LINQ para SQL (*pushdown* de predicados e projeções), motor de dialetos SQL, geradores de código de entidades em tempo de execução (`EntityBackgroundGenerator`), geradores de dados de amostra sintéticos (`SampleDataGenerator`, templates Docker) e mecanismo de *staging* SQLite local.
2. **Monolito de Handlers no Worker (`Handlers.fs` > 1.600 linhas)**: Uma única unidade de compilação concentra dispatch de execução, reset de sessões, análise de código FSAC, CRUD de conexões, exportação de CSV, paginação e comandos de workspace.
3. **Acoplamento Monolíngue na Execução**: O projeto `FSharpQueryStudio.Execution` e a extensão do VS Code foram desenhados assumindo exclusivamente F# Interactive (`FsiSession`), sem interfaces abstratas que viabilizem a incorporação limpa de outras linguagens (como C# via Roslyn Scripting ou Python) ou a reutilização da engine de consulta fora do contexto do FSI.
4. **Dificuldade de Compartilhamento de Código**: A lógica sofisticada de tradução de expressões FSQL/LINQ e geração de SQL parametrizado está aprisionada dentro de `Connectors`, impossibilitando seu consumo direto por ferramentas CLI independentes, bibliotecas externas ou sessões C#.

Esta proposta estabelece um **plano diretor de modularização e componentização** para desacoplar as camadas do sistema, definir fronteiras arquiteturais claras (*architectural seams*), compartilhar a base de código e preparar o F# Query Studio para suportar múltiplos motores de execução (incluindo C#) e novos frontends.

---

## 2. Intent Block (SDD)

```text
Intent Block:
Goal:        Reestruturar a arquitetura do F# Query Studio em módulos desacoplados e de responsabilidade única, extraindo a engine de consulta, geradores de código, provedores de execução e rotas de handlers.
Expectation: O código-fonte torna-se modular, altamente testável em isolamento, livre de dependências circulares e capaz de compartilhar o núcleo de consulta entre F#, C# e potenciais clientes CLI sem duplicidade.
Action:      Decompor FSharpQueryStudio.Connectors em QueryEngine, Codegen e Connectors puros; abstrair o subsistema de execução em IExecutionEngine; decompor Handlers.fs em módulos de domínio; e isolar os geradores de dados de amostra em FSharpQueryStudio.Samples.
Result:      Redução de complexidade ciclomática, independência de ciclos de compilação, base compartilhável para C# e polyglot runtimes, preservando 100.00% de cobertura de testes automatizados e total retrocompatibilidade de API.
```

---

## 3. Diagnóstico de Acoplamento da Arquitetura Atual

```mermaid
graph TD
    subgraph Atual["Estrutura Atual (Alto Acoplamento)"]
        Worker["FSharpQueryStudio.Worker\n(Handlers.fs: 1.638 linhas misturando tudo)"]
        Exec["FSharpQueryStudio.Execution\n(Acoplado diretamente ao FsiSession / FCS)"]
        
        Connectors["FSharpQueryStudio.Connectors (God Project)\n- Tradução LINQ/FSQL (Pushdown)\n- Dialetos SQL (Postgres, SqlServer, Oracle...)\n- CodeGen (DatabaseEntityGenerator, BackgroundGen)\n- Staging Engine (SQLite File Cache)\n- Samples (Dados sintéticos, Docker templates)"]
        
        Worker --> Exec
        Worker --> Connectors
        Exec --> Connectors
    end
```

### 3.1. Problemas Identificados
1. **Violação do Princípio da Responsabilidade Única (SRP)**:
   - `FSharpQueryStudio.Connectors` possui mais de 25 arquivos que tratam de domínios completamente ortogonais: metaprogramação, SQL AST, I/O de rede e dados de teste.
2. **Dependência Transitiva Pesada**:
   - Qualquer projeto que precise do dialeto SQL acaba herdando dependências de Excel (`ClosedXML`), SQLite, parsers XML e geradores de código.
3. **Impossibilidade de Plugar Novas Linguagens sem Duplicação**:
   - Para suportar C#, a tradução LINQ e o acesso a esquemas precisariam ser duplicados caso permaneçam amarrados aos tipos concretos de `FSharpQueryStudio.Connectors`.
4. **Falta de Abstração no Ciclo de Vida de Sessões**:
   - `SessionStore` armazena diretamente `FsiSession.Session`, impedindo que uma sessão seja uma abstração polimórfica (`IEvaluationSession`).

---

## 4. Arquitetura Alvo Modular e Componentizada

```mermaid
graph TD
    subgraph ClientLayer["Camada de Apresentação / Clientes"]
        VSCodeExt["VS Code Extension\n(TypeScript / .fsqnb)"]
        FutureCLI["CLI Runner / Standalone Tool\n(Futuro)"]
    end

    subgraph AppServiceLayer["Camada de Serviço e Dispatch (Worker)"]
        WorkerHost["FSharpQueryStudio.Worker\n(Program.fs - JSON-RPC Host)"]
        
        subgraph ModularHandlers["Handlers Especializados"]
            HExec["ExecutionHandlers"]
            HAnalysis["AnalysisHandlers"]
            HConn["ConnectionHandlers"]
            HResults["ResultsHandlers"]
            HWS["WorkspaceHandlers"]
        end
        WorkerHost --> ModularHandlers
    end

    subgraph CoreDomainLayer["Núcleo Compartilhado (Core Domain)"]
        Protocol["FSharpQueryStudio.Protocol\n(Contratos DTO, Mensagens, Frames)"]
        Results["FSharpQueryStudio.Results\n(Projeção Universal, Paginação, Export CSV)"]
        
        QueryEngine["FSharpQueryStudio.QueryEngine (Novo)\n- AST de Consulta Relacional\n- Dialetos SQL (Postgres, SQLite, SqlServer, MySQL, MariaDB, Oracle)\n- ExpressionPushdownTranslator\n- SqlComputationExtensions (fsql)\n- RecordReaders & Deserializers"]
    end

    subgraph ExecutionLayer["Camada de Execução Plugável"]
        ExecAbs["FSharpQueryStudio.Execution.Abstractions (Novo)\n- IExecutionEngine\n- IEvaluationSession\n- SessionKey (SessionId, Language)"]
        
        FSIEngine["FSharpQueryStudio.Execution.Fsi\n(F# Interactive / FCS)"]
        CSEngine["FSharpQueryStudio.Execution.CSharp\n(Roslyn CSharpScript)"]
        
        ExecAbs --> FSIEngine
        ExecAbs --> CSEngine
    end

    subgraph DataAndCodegenLayer["Conectores e Metaprogramação"]
        ConnAbs["FSharpQueryStudio.Connectors.Abstractions"]
        ConnSpecific["FSharpQueryStudio.Connectors.*\n(Postgres, SqlServer, MySql, Oracle, Csv, Json...)"]
        
        Codegen["FSharpQueryStudio.Codegen (Novo)\n- DatabaseEntityGenerator\n- ModularEntityGenerators\n- EntityBackgroundGenerator\n- Assembly Compiler (FCS -> in-memory DLL)"]
        
        Samples["FSharpQueryStudio.Samples (Novo)\n- SampleDataGenerator\n- AdvancedSampleGenerator\n- Docker Compose Templates"]
    end

    VSCodeExt --> Protocol
    FutureCLI --> Protocol
    ModularHandlers --> ExecAbs
    ModularHandlers --> QueryEngine
    ModularHandlers --> Codegen
    ModularHandlers --> Results
    ModularHandlers --> ConnAbs
    
    QueryEngine --> ConnAbs
    Codegen --> QueryEngine
    Codegen --> ConnAbs
    ConnSpecific --> ConnAbs
    Samples --> ConnAbs
```

---

## 5. Fronteiras Arquiteturais e Novos Componentes

### 5.1. `FSharpQueryStudio.QueryEngine` (Extraído de `Connectors`)
- **Propósito**: Biblioteca pura de construção, otimização e compilação de consultas relacionais.
- **Responsabilidades**:
  - `SqlDialect.fs`: Implementação de dialetos específicos (PostgreSQL, SQL Server, MySQL, MariaDB, Oracle, SQLite).
  - `SqlPushdownPlan.fs` e `SqlPushdownQuery.fs`: Representação da árvore de operadores SQL (filtros, projeções, joins, limites, agregações, window functions, CTEs).
  - `ExpressionPushdownTranslator.fs`: Tradução de Quotations F# / Expression Trees para `SqlPushdownPlan`.
  - `SqlComputationExtensions.fs`: Definição canônica da computation expression `fsql { ... }`.
  - `RecordReaders.fs`: Conversores de alto desempenho de `DbDataReader` para instâncias CLR.
- **Benefício**: Pode ser consumido por qualquer engine (F#, C#, CLI) sem depender de bibliotecas de terceiros como `ClosedXML` ou providers de dados específicos.

### 5.2. `FSharpQueryStudio.Codegen` (Extraído de `Connectors`)
- **Propósito**: Metaprogramação e geração de esquemas tipados a partir de metadados relacionais.
- **Responsabilidades**:
  - `DatabaseEntityGenerator.fs` e `ModularEntityGenerators.fs`: Geração de tipos estáticos e modelos de tabelas em código-fonte F# e C#.
  - `EntityBackgroundGenerator.fs`: Orquestração em background, cache de esquemas e compilação para DLL em `.fsqs/cache/`.
- **Dependências**: Referencia `FSharpQueryStudio.Connectors.Abstractions` e `FSharpQueryStudio.QueryEngine`.

### 5.3. `FSharpQueryStudio.Samples` (Extraído de `Connectors`)
- **Propósito**: Dados sintéticos e ambientes de demonstração.
- **Responsabilidades**:
  - `SampleDataGenerator.fs`, `SampleDataSqlite.fs`, `SampleDataFiles.fs`.
  - `AdvancedSampleGenerator.fs` (definições de containers Docker, inicialização de esquemas de teste).
  - Templates bilíngues de cadernos de demonstração (`SampleDemoNotebookEn.fs`, `SampleDemoNotebookPt.fs`, cadernos por engine).
- **Benefício**: Remove centenas de kilobytes de strings embutidas e lógica de teste do caminho crítico de produção.

### 5.4. `FSharpQueryStudio.Execution.Abstractions` & Motores Especializados
- **Propósito**: Tornar o motor de execução agnóstico à linguagem de script.
- **Contratos Principais**:
  ```fsharp
  type IEvaluationSession =
      inherit IDisposable
      abstract Language: string
      abstract Evaluate: source: string -> EvaluationOutcome
      abstract Reset: unit -> unit

  type IExecutionEngine =
      abstract Language: string
      abstract CreateSession: workingDirectory: string -> workspaceDirectory: string -> IEvaluationSession

  type PolyglotSessionStore(engines: IExecutionEngine list) =
      member _.GetOrCreateSession(sessionId: string, language: string, workDir: string, wsDir: string) : IEvaluationSession
      member _.AppendFragment(sessionId: string, language: string, fragment: string, workDir: string, wsDir: string) : IEvaluationSession
      member _.ResetSession(sessionId: string) : unit
  ```
- **Implementações**:
  - `FSharpQueryStudio.Execution` (ou `.Execution.Fsi`): Motor F# Interactive existente.
  - `FSharpQueryStudio.Execution.CSharp`: Novo motor Roslyn Scripting (ver proposta C#).

### 5.5. Decomposição de `FSharpQueryStudio.Worker/Handlers.fs`
Substituir o arquivo monolítico de 1.600 linhas por módulos especializados agrupados em `src/FSharpQueryStudio.Worker/Handlers/`:
- `ExecutionHandlers.fs`: `handleEvaluate`, `handleCancel`, `handleSessionReset`.
- `AnalysisHandlers.fs`: `handleAnalysisCheck`, `handleAnalysisHover`, `handleAnalysisDefinition`, `handleAnalysisComplete`, `handleAnalysisRename`.
- `ConnectionHandlers.fs`: `handleConnectionList`, `handleConnectionRegister`, `handleConnectionRemove`, `handleConnectionRefresh`.
- `ResultsHandlers.fs`: `handleResultsPage`, `handleResultsExportCsv`, `handleResultsDiscard`.
- `WorkspaceHandlers.fs`: `handleInitProject`, `handleCreateSampleData`, `handleCreateAdvancedSamples`, `handleAutoImportDataSources`.
- `WorkerDispatcher.fs`: Apenas o *pattern matching* de entrada roteando o frame JSON-RPC para o módulo correspondente.

---

## 6. Plano de Ação em Fases Incrementais (Roadmap)

A refatoração deve ser executada em fases estritas, garantindo que em cada etapa a suíte de testes permaneça verde (100.00% de cobertura) e o build de release passe sem regressões:

```mermaid
flowchart LR
    Fase1["Fase 1\nExtração do\nQueryEngine"] --> Fase2["Fase 2\nIsolamento de\nCodegen e Samples"]
    Fase2 --> Fase3["Fase 3\nDecomposição dos\nHandlers do Worker"]
    Fase3 --> Fase4["Fase 4\nAbstração do\nExecution Runtime"]
    Fase4 --> Fase5["Fase 5\nPlug-in da Engine C#\ne Integração Final"]
```

### Fase 1: Extração do `FSharpQueryStudio.QueryEngine`
- Criar o projeto `src/FSharpQueryStudio.QueryEngine/FSharpQueryStudio.QueryEngine.fsproj`.
- Mover `SqlDialect.fs`, `SqlPushdownPlan.fs`, `SqlPushdownQuery.fs`, `ExpressionPushdownTranslator.fs`, `SqlComputationExtensions.fs` e `RecordReaders.fs`.
- Criar o projeto de testes espelho `tests/FSharpQueryStudio.QueryEngine.Tests`.
- Atualizar referências da solution (`dotnet sln add`).
- **Gate**: Executar `dotnet test` e verificar que todas as queries de pushdown e tradução passam 100%.

### Fase 2: Isolamento de `Codegen` e `Samples`
- Criar `src/FSharpQueryStudio.Codegen/` para geração de entidades e compilação em background.
- Criar `src/FSharpQueryStudio.Samples/` para geradores de dados de demonstração e cadernos de exemplo.
- `FSharpQueryStudio.Connectors` fica reduzido estritamente ao papel de *connector provider*, orquestrando conexões e conectores específicos.
- **Gate**: Validação com `npm run test:samples` (verificando se a criação de amostras continua funcionando ponta a ponta).

### Fase 3: Decomposição Modular de `Handlers.fs` no Worker
- Criar submódulo `FSharpQueryStudio.Worker.Handlers.*`.
- Fatiar `Handlers.fs` em 5 submódulos independentes por domínio de negócio.
- Criar testes unitários focados para cada handler isoladamente.
- **Gate**: Execução de `tests/FSharpQueryStudio.Worker.Tests` mantendo 100.00% de cobertura.

### Fase 4: Abstração do Subsistema de Execução
- Introduzir `IExecutionEngine` e `IEvaluationSession`.
- Refatorar `SessionStore` para chave composta `(sessionId, language)`.
- Fazer `FsiSession` implementar `IEvaluationSession`.
- **Gate**: Testes de execução e cancelamento em `FSharpQueryStudio.Execution.Tests`.

### Fase 5: Plug-in do Motor C# (Integração com a Proposta C#)
- Implementar `CSharpExecutionEngine` baseado em Roslyn Scripting conforme detalhado em `proposta-suporte-csharp-scripting-polyglot-notebooks.md`.
- Conectar o seletor `csharp` no VS Code controller.
- Adicionar cadernos de amostra C#.
- **Gate**: Execução de testes E2E com cadernos F# e C# intercalados.

---

## 7. Critérios de Sucesso e Salvaguardas

1. **Zero Regressão de Funcionalidades**:
   - Todas as consultas FSQL avançadas (`fsql { ... }`), pushdowns de predicados/joins e geração de entidades devem manter 100% de paridade.
2. **Conformidade Estrita com Fantomas**:
   - Todo o código F# refatorado deve ser formatado via `dotnet fantomas build.fsx src tests` e verificado com `--check`.
3. **100.00% de Cobertura de Código em Toda a Cadeia**:
   - Cada novo projeto criado (`QueryEngine`, `Codegen`, `Samples`, novos handlers) deve atingir cobertura estrita de 100.00%.
4. **Validação E2E e Release Build**:
   - `node editors/vscode/test_all_samples_e2e.mjs` executando 100% dos cadernos com sucesso.
   - `dotnet fsi .\build.fsx release` com sucesso absoluto (código 0).
