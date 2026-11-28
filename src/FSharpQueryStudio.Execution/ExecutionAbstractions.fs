namespace FSharpQueryStudio.Execution

open System

[<RequireQualifiedAccess>]
type ExecutionLanguage =
    | FSharp
    | CSharp
    | Other of string

    static member Parse(lang: string) : ExecutionLanguage =
        if String.IsNullOrWhiteSpace lang then
            ExecutionLanguage.FSharp
        else
            match lang.Trim().ToLowerInvariant() with
            | "fsharp"
            | "f#"
            | "fs" -> ExecutionLanguage.FSharp
            | "csharp"
            | "c#"
            | "cs" -> ExecutionLanguage.CSharp
            | other -> ExecutionLanguage.Other other

    member this.Name =
        match this with
        | ExecutionLanguage.FSharp -> "fsharp"
        | ExecutionLanguage.CSharp -> "csharp"
        | ExecutionLanguage.Other o -> o

[<CustomEquality; CustomComparison>]
type SessionKey =
    {
        SessionId: string
        Language: ExecutionLanguage
    }

    static member Create(sessionId: string, ?language: ExecutionLanguage) : SessionKey =
        {
            SessionId = sessionId
            Language = defaultArg language ExecutionLanguage.FSharp
        }

    override this.ToString() =
        $"{this.SessionId}:{this.Language.Name}"

    override this.Equals(other: obj) =
        match other with
        | :? SessionKey as sk -> this.SessionId = sk.SessionId && this.Language = sk.Language
        | _ -> false

    override this.GetHashCode() =
        HashCode.Combine(this.SessionId, this.Language)

    interface IComparable with
        member this.CompareTo(other: obj) =
            match other with
            | :? SessionKey as sk ->
                let c = String.Compare(this.SessionId, sk.SessionId, StringComparison.Ordinal)

                if c <> 0 then
                    c
                else
                    String.Compare(this.Language.Name, sk.Language.Name, StringComparison.Ordinal)
            | _ -> -1

type IEvaluationSession =
    inherit IDisposable
    abstract member Key: SessionKey
    abstract member Evaluate: source: string -> Evaluation.EvaluationOutcome
    abstract member Reset: unit -> unit

type IExecutionEngine =
    abstract member SupportedLanguages: ExecutionLanguage list
    abstract member Supports: language: ExecutionLanguage -> bool

    abstract member CreateSession:
        key: SessionKey * workingDirectory: string * workspaceDirectory: string -> IEvaluationSession

type FsiEvaluationSession(key: SessionKey, session: FsiSession.Session) =
    member _.RawSession = session

    interface IEvaluationSession with
        member _.Key = key
        member _.Evaluate(source: string) = Evaluation.evaluate session source
        member _.Reset() = ()
        member _.Dispose() = ()

type FsiExecutionEngine() =
    interface IExecutionEngine with
        member _.SupportedLanguages = [ ExecutionLanguage.FSharp ]
        member _.Supports(lang: ExecutionLanguage) = lang = ExecutionLanguage.FSharp

        member _.CreateSession(key: SessionKey, workingDirectory: string, workspaceDirectory: string) =
            let session = FsiSession.createInWorkspace workingDirectory workspaceDirectory
            new FsiEvaluationSession(key, session) :> IEvaluationSession

module ExecutionEngineRegistry =
    let private engines =
        System.Collections.Concurrent.ConcurrentDictionary<string, IExecutionEngine>()

    let register (engine: IExecutionEngine) =
        for lang in engine.SupportedLanguages do
            engines.[lang.Name] <- engine

    do register (FsiExecutionEngine())

    let tryFindEngine (lang: ExecutionLanguage) : IExecutionEngine option =
        match engines.TryGetValue(lang.Name) with
        | true, e -> Some e
        | false, _ -> None

    let getEngine (lang: ExecutionLanguage) : IExecutionEngine =
        match tryFindEngine lang with
        | Some e -> e
        | None -> failwith $"No execution engine registered for language '{lang.Name}'"
