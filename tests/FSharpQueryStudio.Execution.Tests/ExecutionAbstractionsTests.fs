namespace FSharpQueryStudio.Execution.Tests

open System
open System.IO
open Xunit
open FSharpQueryStudio.Execution

module ExecutionAbstractionsTests =

    [<Fact>]
    let ``ExecutionLanguage Parse returns FSharp for standard tokens`` () =
        Assert.Equal(ExecutionLanguage.FSharp, ExecutionLanguage.Parse "fsharp")
        Assert.Equal(ExecutionLanguage.FSharp, ExecutionLanguage.Parse "F#")
        Assert.Equal(ExecutionLanguage.FSharp, ExecutionLanguage.Parse "fs")
        Assert.Equal(ExecutionLanguage.FSharp, ExecutionLanguage.Parse "  f#  ")

    [<Fact>]
    let ``ExecutionLanguage Parse defaults to FSharp on null or whitespace`` () =
        Assert.Equal(ExecutionLanguage.FSharp, ExecutionLanguage.Parse null)
        Assert.Equal(ExecutionLanguage.FSharp, ExecutionLanguage.Parse "")
        Assert.Equal(ExecutionLanguage.FSharp, ExecutionLanguage.Parse "   ")

    [<Fact>]
    let ``ExecutionLanguage Parse returns CSharp for csharp tokens`` () =
        Assert.Equal(ExecutionLanguage.CSharp, ExecutionLanguage.Parse "csharp")
        Assert.Equal(ExecutionLanguage.CSharp, ExecutionLanguage.Parse "c#")
        Assert.Equal(ExecutionLanguage.CSharp, ExecutionLanguage.Parse "cs")
        Assert.Equal(ExecutionLanguage.CSharp, ExecutionLanguage.Parse "  CS  ")

    [<Fact>]
    let ``ExecutionLanguage Parse returns Other for unknown tokens`` () =
        let lang1 = ExecutionLanguage.Parse "python"
        let lang2 = ExecutionLanguage.Parse "sql"
        Assert.Equal(ExecutionLanguage.Other "python", lang1)
        Assert.Equal(ExecutionLanguage.Other "sql", lang2)

    [<Fact>]
    let ``ExecutionLanguage Name returns correct string representations`` () =
        Assert.Equal("fsharp", ExecutionLanguage.FSharp.Name)
        Assert.Equal("csharp", ExecutionLanguage.CSharp.Name)
        Assert.Equal("r", (ExecutionLanguage.Other "r").Name)
        Assert.Equal("julia", (ExecutionLanguage.Other "julia").Name)

    [<Fact>]
    let ``SessionKey Create creates keys with default or explicit language`` () =
        let key1 = SessionKey.Create "session-1"
        let key2 = SessionKey.Create("session-2", ExecutionLanguage.CSharp)
        Assert.Equal("session-1", key1.SessionId)
        Assert.Equal(ExecutionLanguage.FSharp, key1.Language)
        Assert.Equal("session-2", key2.SessionId)
        Assert.Equal(ExecutionLanguage.CSharp, key2.Language)

    [<Fact>]
    let ``SessionKey ToString formats SessionId and Language correctly`` () =
        let key1 = SessionKey.Create "sess-abc"
        let key2 = SessionKey.Create("sess-xyz", ExecutionLanguage.CSharp)
        Assert.Equal("sess-abc:fsharp", key1.ToString())
        Assert.Equal("sess-xyz:csharp", key2.ToString())

    [<Fact>]
    let ``SessionKey Equality and HashCode compare SessionId and Language properly`` () =
        let key1 = SessionKey.Create "sess-1"
        let key2 = SessionKey.Create "sess-1"
        let key3 = SessionKey.Create("sess-1", ExecutionLanguage.CSharp)
        let key4 = SessionKey.Create "sess-2"

        Assert.True(key1.Equals(key2))
        Assert.Equal(key1.GetHashCode(), key2.GetHashCode())
        Assert.False(key1.Equals(key3))
        Assert.False(key1.Equals(key4))
        Assert.False(key1.Equals("not-a-session-key"))

    [<Fact>]
    let ``SessionKey IComparable orders keys consistently`` () =
        let keyA = SessionKey.Create "alpha"
        let keyB = SessionKey.Create "beta"
        let keyACs = SessionKey.Create("alpha", ExecutionLanguage.CSharp)

        let cmp1 = (keyA :> IComparable).CompareTo(keyB)
        let cmp2 = (keyB :> IComparable).CompareTo(keyA)
        let cmp3 = (keyA :> IComparable).CompareTo(keyACs)
        let cmp4 = (keyA :> IComparable).CompareTo("invalid")

        Assert.True(cmp1 < 0)
        Assert.True(cmp2 > 0)
        Assert.NotEqual(0, cmp3)
        Assert.Equal(-1, cmp4)

    [<Fact>]
    let ``FsiExecutionEngine reports FSharp support and creates FsiEvaluationSession`` () =
        let engine = FsiExecutionEngine() :> IExecutionEngine
        Assert.Contains(ExecutionLanguage.FSharp, engine.SupportedLanguages)
        Assert.True(engine.Supports ExecutionLanguage.FSharp)
        Assert.False(engine.Supports ExecutionLanguage.CSharp)

        let key = SessionKey.Create "engine-test"
        use session = engine.CreateSession(key, Environment.CurrentDirectory, "")
        Assert.NotNull(session)
        Assert.Equal(key, session.Key)

    [<Fact>]
    let ``FsiEvaluationSession evaluates code and handles reset and dispose cleanly`` () =
        let engine = FsiExecutionEngine() :> IExecutionEngine
        let key = SessionKey.Create "eval-test"
        use session = engine.CreateSession(key, Environment.CurrentDirectory, "")

        let outcome = session.Evaluate "let sum = 20 + 22\nsum"
        Assert.NotNull(outcome)
        Assert.True(outcome.Exception.IsNone)
        Assert.True(outcome.Value.IsSome)

        session.Reset()
        (session :> IDisposable).Dispose()

    [<Fact>]
    let ``ExecutionEngineRegistry finds registered engine and throws for unregistered language`` () =
        let engine = ExecutionEngineRegistry.getEngine ExecutionLanguage.FSharp
        Assert.NotNull(engine)
        Assert.True(engine.Supports ExecutionLanguage.FSharp)

        let tryEngine = ExecutionEngineRegistry.tryFindEngine ExecutionLanguage.FSharp
        Assert.True(tryEngine.IsSome)

        let unknown = ExecutionLanguage.Other "unsupported_runtime"
        let tryUnknown = ExecutionEngineRegistry.tryFindEngine unknown
        Assert.True(tryUnknown.IsNone)

        let ex =
            Assert.Throws<Exception>(fun () -> ExecutionEngineRegistry.getEngine unknown |> ignore)

        Assert.Contains("unsupported_runtime", ex.Message)

    [<Fact>]
    let ``ExecutionEngineRegistry can register and retrieve custom engines`` () =
        let mockEngine =
            { new IExecutionEngine with
                member _.SupportedLanguages = [ ExecutionLanguage.Other "custom-dsl" ]

                member _.Supports(lang) =
                    lang = ExecutionLanguage.Other "custom-dsl"

                member _.CreateSession(key, _, _) =
                    { new IEvaluationSession with
                        member _.Key = key

                        member _.Evaluate(_) =
                            {
                                Value = None
                                Output = "mock"
                                ErrorOutput = ""
                                Diagnostics = [||]
                                Exception = None
                            }

                        member _.Reset() = ()
                        member _.Dispose() = ()
                    }
            }

        ExecutionEngineRegistry.register mockEngine

        let retrieved =
            ExecutionEngineRegistry.getEngine (ExecutionLanguage.Other "custom-dsl")

        Assert.Same(mockEngine, retrieved)

        let session =
            retrieved.CreateSession(SessionKey.Create("mock", ExecutionLanguage.Other "custom-dsl"), "", "")

        let outcome = session.Evaluate "run test"
        Assert.Equal("mock", outcome.Output)

    [<Fact>]
    let ``SessionStore getOrCreateKey and appendFragmentKey track sessions with SessionKey`` () =
        let tempDir =
            Path.Combine(Path.GetTempPath(), "fsqs_session_key_" + Guid.NewGuid().ToString("N"))

        try
            Directory.CreateDirectory tempDir |> ignore
            let key = SessionKey.Create("key-" + Guid.NewGuid().ToString("N"))

            let sess1 = SessionStore.getOrCreateKey key tempDir "let a = 1" ""
            let sess2 = SessionStore.getOrCreateKey key tempDir "let a = 1" ""
            Assert.Same(sess1, sess2)

            let sess3 = SessionStore.appendFragmentKey key tempDir "let b = 2" ""
            Assert.Same(sess1, sess3)

            SessionStore.resetKey key
            let sess4 = SessionStore.getOrCreateKey key tempDir "let a = 1" ""
            Assert.NotSame(sess1, sess4)
        finally
            if Directory.Exists tempDir then
                try
                    Directory.Delete(tempDir, true)
                with _ ->
                    ()
