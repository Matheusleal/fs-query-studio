# Proposta Técnica: Suporte a C# Scripting e Cadernos Poliglotas (.fsqnb)
# Technical Proposal: C# Scripting & Polyglot Notebooks Support

**Status:** Proposto / Planejado  
**Data:** Novembro 2026  
**Autores:** F# Query Studio Core Team  
**Metodologia:** Spec-Driven Development (SDD)  

---

## 1. Contexto e Motivação

O **F# Query Studio** consolidou-se como um estúdio de análise e exploração interativa de dados em .NET, operando através de cadernos interativos de extensão `.fsqnb` no Visual Studio Code, com execução nativa em F# Interactive (FSI), inferência de esquemas relacionais, consultas tipadas (FSQL / LINQ) e visualização tabular com paginação virtualizada.

Entretanto, o ecossistema .NET possui uma base substancial de desenvolvedores e analistas cujo domínio primordial é **C#**. Embora o backend e a geração de tipos sejam implementados em F#, a infraestrutura do .NET permite interoperabilidade total entre linguagens através do Common Language Runtime (CLR).

Esta proposta define a arquitetura para transformar o F# Query Studio em uma plataforma **bilíngue e poliglota (.NET Polyglot)**, permitindo que células de código em C# coexistam com células em F# nos cadernos `.fsqnb`, executando consultas tipadas via LINQ contra os mesmos bancos de dados relacionais e arquivos locais, com a mesma experiência rica de visualização de resultados em grade tabular.

---

## 2. Intent Block (SDD)

```text
Intent Block:
Goal:        Habilitar execução de células de código em C# (.NET) nos cadernos interativos (.fsqnb) do F# Query Studio, permitindo consultas tipadas via LINQ contra bancos relacionais, arquivos locais e APIs.
Expectation: Desenvolvedores C# poderão utilizar o F# Query Studio para prototipagem de dados com a mesma experiência de projeção em tabelas virtuais, paginação e exportação CSV, operando células F# e C# isoladas ou no mesmo caderno.
Action:      Integrar a engine de script do Roslyn (Microsoft.CodeAnalysis.CSharp.Scripting) ao subsistema de execução, expandir a projeção de resultados para tipos anônimos e POCOs de C#, suportar o seletor de linguagem "csharp" no controller do VS Code e interoperar com os esquemas gerados.
Result:      Cadernos .fsqnb passam a ser bilíngues (.NET Polyglot: F# e C#), com sessões persistentes independentes por linguagem, 100% de cobertura de testes automatizados e zero impacto na performance de F#.
```

---

## 3. Diagnóstico do Estado Atual vs. Estado Desejado

| Camada | Estado Atual (F# Exclusivo) | Estado Desejado (Poliglota F# + C#) |
|---|---|---|
| **Formato `.fsqnb`** | Serializa `language: "fsharp"` ou `"markdown"` (o campo `language` já existe no schema JSON v1). | Preserva o schema v1 inalterado; passa a aceitar e persistir `language: "csharp"` em células de código. |
| **VS Code Controller** | `controller.supportedLanguages = ["fsharp"]`. | `controller.supportedLanguages = ["fsharp", "csharp"]`. Permite alternar a linguagem da célula nativamente na UI do VS Code. |
| **Protocolo RPC** | `EvaluateParams` não possui campo de linguagem (assume F# implicitamente). | `EvaluateParams` recebe `Language: string option` (opcional, padrão `"fsharp"` para retrocompatibilidade total). |
| **Engine de Execução** | Baseada exclusivamente em `FSharp.Compiler.Service` (`FsiSession.fs`). | Arquitetura com engine plugável: `FsiSession.fs` (FSI) e nova `CSharpSession.fs` (Roslyn `CSharpScript`). |
| **Gestão de Sessões** | `SessionStore` armazena sessões por `sessionId: string`. | `SessionStore` armazena instâncias por chave composta `(sessionId, language)`, isolando o estado de F# e C# no mesmo caderno. |
| **Projeção de Tabelas** | `Projection.fs` inspeciona `FSharpType.IsRecord` e `FSharpType.IsTuple`. Tipos de classe/anônimos caem para texto simples. | `Projection.fs` reconhece tipos anônimos do C# (`<>f__AnonymousType`), C# Records, POCOs via propriedades públicas e `System.ValueTuple`. |
| **Entidades Geradas** | `GeneratedEntities.fs` é carregado via `#load` no FSI. | O C# referencia o assembly compilado em memória/cache das entidades via Roslyn `MetadataReference`. |

---

## 4. Arquitetura Técnica Proposta

```mermaid
flowchart TD
    subgraph VSCode["VS Code Client (TypeScript)"]
        UI["Notebook Editor (.fsqnb)"]
        Ctrl["FsQueryController\n(supportedLanguages: ['fsharp', 'csharp'])"]
        Context["CellContext\n(Pipeline de contexto por linguagem)"]
        UI --> Ctrl
        Ctrl --> Context
    end

    subgraph Protocol["Protocol Layer (NDJSON-RPC)"]
        Req["EvaluateParams\n{ Source, SessionId, Mode, DocumentUri, Language: 'csharp' | 'fsharp' }"]
        Resp["ResultEnvelope\n{ Kind, Schema, Rows, ElapsedMs, ... }"]
    end

    subgraph Worker["F# Query Studio Worker (.NET)"]
        Disp["Handlers.dispatch\n(Roteamento por Language)"]
        
        subgraph ExecEngines["Execution Engines"]
            FSI["FsiSession (FCS)\nKernel F#"]
            CS["CSharpSession (Roslyn)\nKernel C#"]
        end
        
        Store["SessionStore\nChave: (SessionId, Language)"]
        
        subgraph ResultsProj["Results Projection"]
            Proj["Projection.fs"]
            FSRec["F# Records & Tuples"]
            CSAnon["C# Anonymous Types\n& C# Records / POCOs"]
            Proj --> FSRec
            Proj --> CSAnon
        end
        
        CodeGen["Entity Generator\n(GeneratedEntities.dll compilada)"]
    end

    Ctrl -->|stdio/ndjson| Req
    Req --> Disp
    Disp --> Store
    Store -->|F#| FSI
    Store -->|C#| CS
    CodeGen -.->|#load| FSI
    CodeGen -.->|MetadataReference| CS
    FSI --> Proj
    CS --> Proj
    Proj --> Resp
    Resp -->|stdio/ndjson| Ctrl
```

### 4.1. Camada de Execução C# (`FSharpQueryStudio.Execution`)
- **Novo componente `CSharpSession.fs`**:
  - Utiliza `Microsoft.CodeAnalysis.CSharp.Scripting` (`CSharpScript.Create` / `ScriptState`).
  - Configuração do `ScriptOptions`:
    - Referências a assemblies core: `System`, `System.Core`, `System.Data`, `System.Linq`, `System.Collections.Generic`.
    - Referências do Studio: `FSharpQueryStudio.Protocol.dll`, `FSharpQueryStudio.Connectors.dll`, `FSharpQueryStudio.Results.dll` e o assembly de entidades geradas do workspace (`GeneratedEntities.dll`).
    - *Imports/usings* padrão automáticos:
      ```csharp
      using System;
      using System.Collections.Generic;
      using System.Linq;
      using FSharpQueryStudio.Protocol;
      using FSharpQueryStudio.Connectors;
      ```
  - Redirecionamento de `Console.Out` e `Console.Error` para captura de saídas de texto emitidas pelo código do usuário (`Console.WriteLine`).
  - Suporte a cancelamento gracioso via `CancellationToken` integrado ao `CancellationSignal`.
- **Evolução de `SessionStore.fs`**:
  - Armazenamento em `ConcurrentDictionary<string * string, Entry>` onde a chave é `(sessionId, language)`.
  - Execuções consecutivas de células C# no mesmo caderno preservam variáveis locais, métodos e classes declarados previamente.
  - Reset de sessão (`session/reset`) limpa o estado de ambas as runtimes do caderno.

### 4.2. Projeção de Resultados (`FSharpQueryStudio.Results`)
- **Evolução de `Projection.fs`**:
  - **C# Anonymous Types** (`new { u.Id, u.Name }`):
    - Identificação: classe genérica com atributo `[CompilerGenerated]` contendo `AnonymousType` no nome.
    - Extração de colunas: propriedades públicas legíveis refletidas na ordem em que foram declaradas.
    - Desempenho: cache de leitores compilados (`ConcurrentDictionary<Type, obj -> obj array>`).
  - **C# Records e Classes POCO**:
    - Extração do schema a partir de `PropertyInfo[]` públicas de instância que não sejam indexadores.
  - **C# ValueTuples** (`(int, string)` / `ValueTuple<int, string>`):
    - Suporte a `ITuple` e extração dinâmica de campos `Item1`, `Item2`...
  - **Consultas LINQ (`IQueryable<T>` e `IEnumerable<T>`)**:
    - Paginação e streaming transparentes reutilizando `PagingCursor`.

### 4.3. Interoperabilidade com Conexões e Esquemas (`FSharpQueryStudio.Connectors`)
- Em F#, as conexões são acessadas via `Connections.<nome_conexao>.<tabela>`.
- Como `Connections` e seus métodos/tipos são classes CLI públicas em .NET, o C# Scripting tem acesso direto:
  ```csharp
  // Exemplo de consulta C# em célula de caderno .fsqnb
  var q = from c in Connections.my_store.customers
          where c.active
          select new { c.id, c.name, c.email };
  ```
- O gerador de entidades (`EntityBackgroundGenerator`) compila `GeneratedEntities.fs` para um assembly transitório `.dll` no diretório `.fsqs/cache/`, tornando todos os tipos de registros F# consumíveis como classes C# fortemente tipadas.

### 4.4. Camada de Protocolo (`FSharpQueryStudio.Protocol`)
- `Payloads.fs`:
  ```fsharp
  type EvaluateParams =
      {
          Source: string
          SessionId: string option
          Mode: SessionMode
          DocumentUri: string
          IsNotebookCell: bool
          Language: string option // None = "fsharp"
      }
  ```

### 4.5. Extensão VS Code (`editors/vscode`)
- **`controller.ts`**:
  - Habilitar `controller.supportedLanguages = ["fsharp", "csharp"]`.
  - Enviar `language: cell.document.languageId` no payload de avaliação do worker.
- **`cell-context.ts`**:
  - Agrupamento de contexto de análise por linguagem: células C# anteriores alimentam o contexto C#; células F# anteriores alimentam o contexto F#.
- **`providers.ts`**:
  - Registrar completions de nomes de conexão para ambos os seletores (`fsharp` e `csharp`).

---

## 5. Requisitos Formais em Sintaxe GEARS

### ADDED:
```text
When a notebook code cell with language "csharp" is evaluated,
the worker execution engine shall execute the source code via the Roslyn C# Scripting runtime within the corresponding persistent notebook session.

When a C# evaluation produces an IEnumerable of C# anonymous types or POCO classes,
the result projection engine shall inspect the public instance properties and generate a tabular ResultEnvelope preserving column names and order.

When a notebook contains both F# and C# code cells,
the session store shall maintain independent runtime states for each language under the same notebook session identifier.

Where a workspace has active database or file connections,
the entity background generator shall expose the compiled entity models to the C# scripting runtime environment.
```

### MODIFIED:
```text
When the VS Code notebook controller initializes,
the controller shall declare support for both "fsharp" and "csharp" languages on the "fsquery-notebook" notebook type.

When an evaluate request is received without a specified language,
the worker request dispatcher shall default the evaluation language to "fsharp" preserving complete backwards compatibility.
```

---

## 6. Ledger de Tarefas (Tasks Breakdown)

### Fase 1: Protocolo e Projeção de Resultados
- [ ] **TASK-CS-001**: Adicionar campo opcional `Language` ao `EvaluateParams` em `FSharpQueryStudio.Protocol` com serialização e testes unitários (mínimo 2 testes).
- [ ] **TASK-CS-002**: Expandir `Projection.fs` para detectar e extrair esquemas e valores de Tipos Anônimos C# (`new { ... }`) e `ValueTuple` (mínimo 2 testes por tipo).
- [ ] **TASK-CS-003**: Expandir `Projection.fs` para projetar classes POCO C# e C# Records com propriedades de instância legíveis (mínimo 2 testes).

### Fase 2: Motor de Execução C# (Roslyn Scripting)
- [ ] **TASK-CS-004**: Adicionar pacote `Microsoft.CodeAnalysis.CSharp.Scripting` ao projeto `FSharpQueryStudio.Execution.fsproj`.
- [ ] **TASK-CS-005**: Implementar `CSharpSession.fs` com suporte a execução isolada, redirecionamento de `Console.Out`/`Error` e captura de exceções.
- [ ] **TASK-CS-006**: Implementar suporte a cancelamento de execução C# via `CancellationToken` integrado a `CancellationSignal`.
- [ ] **TASK-CS-007**: Atualizar `SessionStore.fs` para gerenciar sessões compostas `(sessionId, language)` com invalidação e append de fragmentos.

### Fase 3: Worker Dispatcher & Interoperabilidade de Esquemas
- [ ] **TASK-CS-008**: Atualizar `Handlers.fs` no `FSharpQueryStudio.Worker` para despachar `execution/evaluate` para F# ou C# com base no parâmetro `Language`.
- [ ] **TASK-CS-009**: Configurar o carregamento de referências de entidades do workspace no `CSharpSession`.
- [ ] **TASK-CS-010**: Atualizar `handleSessionReset` para resetar sessões de ambas as linguagens.

### Fase 4: Extensão VS Code & Serialização
- [ ] **TASK-CS-011**: Atualizar `controller.ts` para registrar `supportedLanguages = ["fsharp", "csharp"]` e repassar `cell.document.languageId` na requisição de execução.
- [ ] **TASK-CS-012**: Atualizar `cell-context.ts` para segregar e encadear o histórico de células por linguagem na sessão do caderno.
- [ ] **TASK-CS-013**: Garantir que `fsqnb.ts` e `serializer.ts` persistam e restaurem células com `language: "csharp"` sem perda de metadados.

### Fase 5: Cadernos de Exemplo e Validação E2E
- [ ] **TASK-CS-014**: Criar cadernos de demonstração em C#: `sample_csharp.fsqnb` e `sample_csharp_pt.fsqnb` demonstrando consultas LINQ com SQLite, CSV e JSON.
- [ ] **TASK-CS-015**: Criar testes de integração E2E do worker validando execução de cadernos mistos (células F# intercaladas com células C#).
- [ ] **TASK-CS-016**: Adicionar testes E2E do VS Code com `vitest` cobrindo a execução de células C# e renderização da grade de resultados.

---

## 7. Critérios de Qualidade e Gates de Validação Obrigatórios

1. **Git & Branch Protection**: Execução exclusiva em feature branch (`feature/...`), PR apenas após 100% concluído e validado.
2. **100.00% de Cobertura de Testes**: Todo código novo ou modificado deve atingir 100.00% de cobertura de linha, com no mínimo 2 testes distintos por cenário.
3. **Formatação Fantomas**: `dotnet fantomas build.fsx src tests --check` deve passar com 0 violações.
4. **Validação E2E dos Samples**: `node editors/vscode/test_all_samples_e2e.mjs` executando 100% de todas as células de cadernos (EN e PT) sem falhas.
5. **Release Build e VSIX**: `dotnet fsi .\build.fsx release` executado com código de saída 0.
