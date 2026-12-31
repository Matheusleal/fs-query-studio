# Delta Spec: Modularização Arquitetural e Desacoplamento de Componentes

## 1. ADDED

```text
When the solution builds,
the build system shall compile FSharpQueryStudio.QueryEngine as an independent core library containing relational SQL dialects, pushdown query planning, expression pushdown translation, and computation extensions without referencing physical database connectors or file drivers.

When executing or formatting relational pushdown queries,
the QueryEngine shall provide SqlDialect, SqlPushdownPlan, RecordReaders, ExpressionPushdownTranslator, SqlPushdownQuery, and SqlComputationExtensions to consumer projects.

When the worker dispatches incoming JSON-RPC requests,
the worker dispatcher shall route requests across specialized modular handler modules segregated by domain (Execution, Analysis, Connections, Results, and Workspace).

When the automated test runner executes the test suite,
the test runner shall validate FSharpQueryStudio.QueryEngine via a dedicated test project maintaining 100.00% line coverage and at least 2 distinct tests per scenario.

When the solution builds,
the build system shall compile FSharpQueryStudio.Samples as an independent project containing demo dataset generators, Docker Compose templates, initialization scripts, and bilingual sample notebooks.

When creating sample or advanced workspaces,
the workspace handlers and sample generators shall use FSharpQueryStudio.Samples to generate sample files, SQLite demo databases, and language-specific sample notebooks.

When an evaluation session is requested,
the execution engine shall support session abstraction through IEvaluationSession and SessionKey to allow pluggable language evaluators.
```

## 2. MODIFIED

```text
When FSharpQueryStudio.Connectors compiles,
the connectors project shall reference FSharpQueryStudio.QueryEngine to resolve SQL pushdown query models, dialects, and computation extensions instead of defining them locally.

When FSharpQueryStudio.Worker processes requests,
the worker request dispatcher shall delegate domain operations to modular sub-handlers while preserving identical JSON-RPC protocol signatures, responses, and error shapes.
```

## 3. REMOVED

```text
When building FSharpQueryStudio.Connectors,
the connectors project shall no longer compile local duplicate source files for SqlDialect, SqlPushdownPlan, RecordReaders, ExpressionPushdownTranslator, SqlPushdownQuery, and SqlComputationExtensions.
```
