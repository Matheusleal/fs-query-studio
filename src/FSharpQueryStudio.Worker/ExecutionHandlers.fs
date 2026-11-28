namespace FSharpQueryStudio.Worker

open System
open System.Diagnostics
open System.IO
open System.Text.Json
open System.Threading
open Serilog
open FSharpQueryStudio.Protocol
open FSharpQueryStudio.Execution
open FSharpQueryStudio.Results
open FSharpQueryStudio.Storage
open FSharpQueryStudio.Connectors
open WorkerContext

module ExecutionHandlers =

    let beginEvaluate (request: WorkerRequestFrame) : Choice<string, WorkerResponseFrame> =
        if Interlocked.CompareExchange(evaluationInFlight, 1, 0) <> 0 then
            Choice2Of2(busyResponse request.Id)
        else
            let workDir =
                Path.Combine(Path.GetTempPath(), "fqs-exec-" + Guid.NewGuid().ToString("N"))

            Directory.CreateDirectory(workDir) |> ignore
            CancellationSignal.reset workDir
            currentWorkDir <- Some workDir

            try
                let evalParams =
                    JsonSerializer.Deserialize<EvaluateParams>(request.Params, Serialization.options)

                let sessionKey = resolveSessionKey evalParams

                match sessionTokens.TryGetValue(sessionKey) with
                | true, oldToken -> pagingCursors.TryRemove(oldToken) |> ignore
                | false, _ -> ()
            with _ ->
                ()

            Choice1Of2 workDir

    let runEvaluate (request: WorkerRequestFrame) (workDir: string) : WorkerResponseFrame =
        let initialCwd =
            try
                Directory.GetCurrentDirectory()
            with _ ->
                Path.GetTempPath()

        try
            let evalParams =
                JsonSerializer.Deserialize<EvaluateParams>(request.Params, Serialization.options)

            let stopwatch = Stopwatch.StartNew()

            let targetWs = resolveWorkspaceForDocument evalParams.DocumentUri
            let connections = readEffectiveConnections targetWs false
            ensureSampleFilesHealed targetWs connections
            Connections.configure (WorkspaceConnectionResolver(connections, secretStore, targetWs))

            let wsFile = Workspace.workspaceFilePath targetWs
            let genFile = EntityBackgroundGenerator.generatedFilePath targetWs

            let wsTimestamp =
                if File.Exists wsFile then
                    File.GetLastWriteTimeUtc wsFile
                else
                    DateTime.MinValue

            let genTimestamp =
                if File.Exists genFile then
                    File.GetLastWriteTimeUtc genFile
                else
                    DateTime.MinValue

            let isEntitiesVerified =
                match verifiedWorkspaceEntities.TryGetValue(targetWs) with
                | true, cached when
                    cached.WorkspaceFileTimestamp = wsTimestamp
                    && cached.GeneratedFileTimestamp = genTimestamp
                    && genTimestamp <> DateTime.MinValue
                    && not (EntityBackgroundGenerator.needsSynchronousGeneration genFile connections)
                    ->
                    true
                | _ -> false

            if not isEntitiesVerified then
                EntityBackgroundGenerator.ensureGenerated targetWs connections secretStore

                let newGenTimestamp =
                    if File.Exists genFile then
                        File.GetLastWriteTimeUtc genFile
                    else
                        DateTime.MinValue

                verifiedWorkspaceEntities.[targetWs] <-
                    {
                        WorkspaceFileTimestamp = wsTimestamp
                        GeneratedFileTimestamp = newGenTimestamp
                    }

            let effectiveWorkDir =
                if not (String.IsNullOrEmpty targetWs) && Directory.Exists targetWs then
                    targetWs
                else
                    workDir

            Directory.SetCurrentDirectory(effectiveWorkDir)
            CancellationSignal.reset effectiveWorkDir

            let session =
                match evalParams.Mode, evalParams.SessionId with
                | Persistent, Some sessionId when evalParams.IsNotebookCell ->
                    Log.Information(
                        "Appending notebook cell to persistent FSI session {SessionId} in {WorkingDirectory} with workspace {WorkspaceDir}",
                        sessionId,
                        effectiveWorkDir,
                        targetWs
                    )

                    SessionStore.appendFragmentInWorkspace sessionId effectiveWorkDir evalParams.Source targetWs
                | Persistent, Some sessionId ->
                    Log.Information(
                        "Evaluating persistent FSI session {SessionId} in {WorkingDirectory} with workspace {WorkspaceDir}",
                        sessionId,
                        effectiveWorkDir,
                        targetWs
                    )

                    SessionStore.getOrCreateInWorkspace sessionId effectiveWorkDir evalParams.Source targetWs
                | Persistent, None ->
                    Log.Warning("Persistent mode requested without a SessionId; falling back to an isolated session")
                    FsiSession.createInWorkspace effectiveWorkDir targetWs
                | Isolated, _ ->
                    Log.Information(
                        "Creating FSI session in {WorkingDirectory} with workspace {WorkspaceDir}",
                        effectiveWorkDir,
                        targetWs
                    )

                    FsiSession.createInWorkspace effectiveWorkDir targetWs

            FSharpQueryStudio.Protocol.LastQueryTracker.Reset()
            let outcome = Evaluation.evaluate session evalParams.Source
            stopwatch.Stop()

            let output = Projection.toOutputLines outcome.Output outcome.ErrorOutput
            Projection.registerSourceCode evalParams.Source

            let envelope =
                match outcome.Exception with
                | Some ex ->
                    let sessionKey = resolveSessionKey evalParams

                    match sessionTokens.TryGetValue(sessionKey) with
                    | true, oldToken ->
                        match pagingCursors.TryRemove(oldToken) with
                        | true, oldCursor -> disposeCursor oldCursor
                        | false, _ -> ()
                    | false, _ -> ()

                    let diagMsg =
                        if outcome.Diagnostics.Length > 0 then
                            outcome.Diagnostics
                            |> Array.map (fun d ->
                                let sub =
                                    if String.IsNullOrEmpty d.Subcategory then
                                        "error"
                                    else
                                        d.Subcategory

                                $"{sub} FS{d.ErrorNumber:D4}: {d.Message} (line {d.StartLine})")
                            |> String.concat "\n"
                        elif not (String.IsNullOrWhiteSpace outcome.ErrorOutput) then
                            outcome.ErrorOutput
                        else
                            ""

                    { Projection.projectErrorWithDetails
                          ex
                          (if String.IsNullOrWhiteSpace diagMsg then
                               None
                           else
                               Some diagMsg)
                          stopwatch.ElapsedMilliseconds with
                        Output = output
                    }
                | None ->
                    let value = outcome.Value |> Option.map (fun v -> v.ReflectionValue) |> Option.toObj

                    let projected, cursor, retained =
                        Projection.projectWithCursorDetailed
                            value
                            stopwatch.ElapsedMilliseconds
                            (Some evalParams.Source)
                            None

                    if cursor.IsNone && not (isNull value) then
                        match value with
                        | :? IDisposable as d ->
                            try
                                d.Dispose()
                            with _ ->
                                ()
                        | _ -> ()

                    if not (String.IsNullOrEmpty evalParams.DocumentUri) then
                        match retained with
                        | Some t -> ResultRetention.set evalParams.DocumentUri { Columns = t.Columns; Rows = t.Rows }
                        | None -> ()

                    let sessionKey = resolveSessionKey evalParams

                    match sessionTokens.TryGetValue(sessionKey) with
                    | true, oldToken ->
                        match pagingCursors.TryRemove(oldToken) with
                        | true, oldCursor -> disposeCursor oldCursor
                        | false, _ -> ()
                    | false, _ -> ()

                    let continuationToken =
                        cursor
                        |> Option.map (fun c ->
                            let token = Guid.NewGuid().ToString("N")
                            pagingCursors.[token] <- c
                            sessionTokens.[sessionKey] <- token
                            token)

                    let projectedWithQuery =
                        if projected.RawQuery.IsSome then
                            projected
                        else
                            match FSharpQueryStudio.Protocol.LastQueryTracker.Current with
                            | Some(sql, parms) when not (String.IsNullOrWhiteSpace sql) ->
                                let formatted =
                                    try
                                        FSharpQueryStudio.Connectors.SqlPushdownFormatting.formatSql sql
                                    with _ ->
                                        sql

                                { projected with
                                    RawQuery = Some formatted
                                    Parameters =
                                        parms
                                        |> List.map (fun (name, v) ->
                                            FSharpQueryStudio.Protocol.QueryParameter.Create(name, v))
                                }
                            | _ -> projected

                    { projectedWithQuery with
                        Output = output
                        ContinuationToken = continuationToken
                    }

            Log.Information(
                "Execution completed with outcome {Outcome} in {ElapsedMs}ms",
                envelope.Kind,
                stopwatch.ElapsedMilliseconds
            )

            {
                Id = request.Id
                Result = Some(JsonSerializer.SerializeToElement(envelope, Serialization.options))
                Error = None
            }
        finally
            currentWorkDir <- None
            Interlocked.Exchange(evaluationInFlight, 0) |> ignore

            try
                Directory.SetCurrentDirectory(initialCwd)

                let targetWs =
                    try
                        let p =
                            JsonSerializer.Deserialize<EvaluateParams>(request.Params, Serialization.options)

                        resolveWorkspaceForDocument p.DocumentUri
                    with _ ->
                        ""

                if
                    Directory.Exists workDir
                    && (String.IsNullOrEmpty targetWs
                        || not (
                            String.Equals(
                                Path.GetFullPath workDir,
                                Path.GetFullPath targetWs,
                                StringComparison.OrdinalIgnoreCase
                            )
                        ))
                then
                    Directory.Delete(workDir, true)
            with _ ->
                ()

            try
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools()
            with _ ->
                ()

            let currentMemory = GC.GetTotalMemory(false)

            if currentMemory > 200_000_000L then
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode <-
                    System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce

                GC.Collect(2, GCCollectionMode.Forced, true, true)
            else
                GC.Collect(1, GCCollectionMode.Optimized)

    let handleEvaluate (request: WorkerRequestFrame) : WorkerResponseFrame =
        match beginEvaluate request with
        | Choice2Of2 busy -> busy
        | Choice1Of2 workDir -> runEvaluate request workDir

    let handleSessionReset (request: WorkerRequestFrame) : WorkerResponseFrame =
        let resetParams =
            JsonSerializer.Deserialize<SessionResetParams>(request.Params, Serialization.options)

        if not (String.IsNullOrWhiteSpace resetParams.SessionId) then
            Log.Information("Resetting persistent session {SessionId}", resetParams.SessionId)
            SessionStore.reset resetParams.SessionId

            match sessionTokens.TryRemove(resetParams.SessionId) with
            | true, oldToken ->
                match pagingCursors.TryRemove(oldToken) with
                | true, oldCursor -> disposeCursor oldCursor
                | false, _ -> ()
            | false, _ -> ()

        try
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools()
        with _ ->
            ()

        GC.Collect()
        GC.WaitForPendingFinalizers()
        GC.Collect()

        {
            Id = request.Id
            Result = Some(JsonSerializer.SerializeToElement({| acknowledged = true |}, Serialization.options))
            Error = None
        }

    let handleCancel (request: WorkerRequestFrame) : WorkerResponseFrame =
        Log.Information("Cancellation requested")

        match currentWorkDir with
        | Some workDir ->
            CancellationSignal.requestCancel workDir

            try
                let curr = Directory.GetCurrentDirectory()

                if
                    not (String.IsNullOrEmpty curr)
                    && Directory.Exists curr
                    && not (
                        String.Equals(
                            Path.GetFullPath curr,
                            Path.GetFullPath workDir,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                then
                    CancellationSignal.requestCancel curr
            with _ ->
                ()
        | None -> ()

        {
            Id = request.Id
            Result = Some(JsonSerializer.SerializeToElement({| acknowledged = true |}, Serialization.options))
            Error = None
        }
