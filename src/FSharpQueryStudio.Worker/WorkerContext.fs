namespace FSharpQueryStudio.Worker

open System
open System.Collections.Concurrent
open System.IO
open System.Reflection
open System.Text.Json
open System.Threading
open FSharpQueryStudio.Protocol
open FSharpQueryStudio.Execution
open FSharpQueryStudio.Results
open FSharpQueryStudio.Fsac
open FSharpQueryStudio.Storage
open FSharpQueryStudio.Connectors
open FSharpQueryStudio.Samples
open FSharpQueryStudio.Security

module WorkerContext =

    let workerVersion () =
        match Assembly.GetExecutingAssembly().GetName().Version with
        | null -> "0.0.0"
        | v -> v.ToString()

    let evaluationInFlight = ref 0
    let mutable currentWorkDir: string option = None

    let pagingCursors = ConcurrentDictionary<string, PagingCursor>()
    let sessionTokens = ConcurrentDictionary<string, string>()

    let disposeCursor (cursor: PagingCursor) : unit =
        try
            cursor.Dispose()
        with _ ->
            ()

    let resolveSessionKey (evalParams: EvaluateParams) : string =
        match evalParams.SessionId with
        | Some sid when not (String.IsNullOrWhiteSpace sid) -> sid
        | _ ->
            if not (String.IsNullOrWhiteSpace evalParams.DocumentUri) then
                evalParams.DocumentUri
            else
                "default"

    let mutable workspaceDirOverride: string option = None

    type WorkspaceEntityReadiness =
        {
            WorkspaceFileTimestamp: DateTime
            GeneratedFileTimestamp: DateTime
        }

    let verifiedWorkspaceEntities =
        ConcurrentDictionary<string, WorkspaceEntityReadiness>()

    let invalidateWorkspaceEntitiesCache () : unit =
        verifiedWorkspaceEntities.Clear()
        EntityBackgroundGenerator.resetCache ()

    let workspaceDir () : string =
        defaultArg
            workspaceDirOverride
            (Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FSharpQueryStudio"
            ))

    let setWorkspaceDirForTests (dir: string option) : unit =
        workspaceDirOverride <- dir
        invalidateWorkspaceEntitiesCache ()
        FSharpQueryStudio.Fsac.Prologue.setWorkspaceDirForTests dir

    let waitForPendingGeneration () : unit =
        EntityBackgroundGenerator.waitForPendingGeneration ()
        Connections.waitForPendingSync ()

    let mutable secretStore: ISecretStore = InMemorySecretStore()

    let configureSecretStore (store: ISecretStore) : unit = secretStore <- store

    let mutable hostChannel: HostChannel option = None

    let configureHostChannel (ch: HostChannel) : unit =
        hostChannel <- Some ch

        EntityBackgroundGenerator.onStatusChanged <-
            Some(fun status ->
                let statusStr =
                    match status with
                    | EntityBackgroundGenerator.EntityMappingStatus.Started -> "started"
                    | EntityBackgroundGenerator.EntityMappingStatus.Completed _ -> "completed"
                    | EntityBackgroundGenerator.EntityMappingStatus.Failed _ -> "failed"

                ch.Request("entityMapping/status", {| status = statusStr |}) |> ignore)

        FileSqliteEngine.GlobalProgressCallback <-
            Some(fun ev ->
                ch.Request(
                    "staging/progress",
                    {|
                        tableName = ev.TableName
                        filePath = ev.FilePath
                        phase = ev.Phase
                        rowCount =
                            (match ev.RowCount with
                             | Some n -> box n
                             | None -> null)
                        currentIndex =
                            (match ev.CurrentIndex with
                             | Some n -> box n
                             | None -> null)
                        totalCount =
                            (match ev.TotalCount with
                             | Some n -> box n
                             | None -> null)
                        elapsedMs =
                            (match ev.ElapsedMs with
                             | Some n -> box n
                             | None -> null)
                        message =
                            (match ev.Message with
                             | Some m -> m
                             | None -> "")
                    |}
                )
                |> ignore)

    let busyResponse (id: string) : WorkerResponseFrame =
        {
            Id = id
            Result = None
            Error =
                Some
                    {
                        Code = "execution/busy"
                        Message = "Another evaluation is already in progress."
                    }
        }

    let resolveWorkspaceForDocument (docUriStr: string) : string =
        Prologue.resolveWorkspaceForDocument docUriStr
        |> Option.orElseWith (fun () ->
            let current = Directory.GetCurrentDirectory()

            if
                not (String.IsNullOrWhiteSpace current)
                && Directory.Exists current
                && current <> Path.GetTempPath()
            then
                Some current
            else
                None)
        |> Option.defaultValue (workspaceDir ())

    let cleanLeakedGlobalSampleConnections (globalWs: string) : ConnectionDefinition list =
        let conns = Workspace.readConnections globalWs

        let sampleNames =
            set
                [
                    "SampleStore"
                    "InventoryStore"
                    "SalesFeed"
                    "CustomersFeed"
                    "RegionalTargets"
                    "CommerceOps"
                    "ProductCatalog"
                    "LogisticsHub"
                    "GitHubFSharp"
                ]

        let isLeakedSample (c: ConnectionDefinition) =
            sampleNames.Contains c.Name
            && (try
                    let doc = JsonDocument.Parse(c.Configuration.GetRawText())
                    let mutable fpProp = Unchecked.defaultof<JsonElement>

                    if
                        doc.RootElement.ValueKind = JsonValueKind.Object
                        && doc.RootElement.TryGetProperty("filePath", &fpProp)
                        && fpProp.ValueKind = JsonValueKind.String
                    then
                        let fp = fpProp.GetString()

                        let fullFp =
                            if Path.IsPathRooted fp then
                                fp
                            else
                                Path.Combine(globalWs, fp)

                        not (File.Exists fullFp)
                        || not (fullFp.StartsWith(globalWs, StringComparison.OrdinalIgnoreCase))
                    else
                        false
                with _ ->
                    false)

        let leaked = conns |> List.filter isLeakedSample

        if not (List.isEmpty leaked) then
            let cleaned = conns |> List.filter (fun c -> not (isLeakedSample c))
            Workspace.writeConnections globalWs cleaned
            cleaned
        else
            conns

    let readEffectiveConnections (targetWs: string) (includeGlobalForTemp: bool) : ConnectionDefinition list =
        let wsConns = Workspace.readConnections targetWs
        let globalWs = workspaceDir ()

        if targetWs <> globalWs then
            let isTempTarget =
                try
                    let fullTarget = Path.GetFullPath(targetWs)
                    let fullTemp = Path.GetFullPath(Path.GetTempPath())
                    fullTarget.StartsWith(fullTemp, StringComparison.OrdinalIgnoreCase)
                with _ ->
                    false

            if isTempTarget && workspaceDirOverride.IsNone && not includeGlobalForTemp then
                wsConns
            else
                let globalConns = cleanLeakedGlobalSampleConnections globalWs
                let localNames = wsConns |> List.map (fun c -> c.Name) |> Set.ofList
                let localIds = wsConns |> List.map (fun c -> c.Id) |> Set.ofList

                let filteredGlobal =
                    globalConns
                    |> List.filter (fun c -> not (Set.contains c.Name localNames) && not (Set.contains c.Id localIds))

                wsConns @ filteredGlobal
        else
            cleanLeakedGlobalSampleConnections targetWs

    let ensureSampleFilesHealed (targetWs: string) (connections: ConnectionDefinition list) : unit =
        for def in connections do
            try
                if def.Configuration.ValueKind = JsonValueKind.Object then
                    let mutable fpProp = Unchecked.defaultof<JsonElement>

                    if
                        def.Configuration.TryGetProperty("filePath", &fpProp)
                        && fpProp.ValueKind = JsonValueKind.String
                    then
                        let fp = fpProp.GetString()

                        if not (String.IsNullOrWhiteSpace fp) then
                            let fullFp =
                                if Path.IsPathRooted fp then
                                    fp
                                else
                                    Path.Combine(targetWs, fp)

                            let isMissingOrEmpty = not (File.Exists fullFp) || (FileInfo(fullFp).Length = 0L)

                            if isMissingOrEmpty then
                                if String.Equals(def.Name, "SampleStore", StringComparison.OrdinalIgnoreCase) then
                                    SampleDataGenerator.createSampleStoreDatabase fullFp
                                elif String.Equals(def.Name, "InventoryStore", StringComparison.OrdinalIgnoreCase) then
                                    SampleDataGenerator.createInventoryDatabase fullFp
                                elif String.Equals(def.Name, "SalesFeed", StringComparison.OrdinalIgnoreCase) then
                                    SampleDataGenerator.createSampleCsv fullFp
                                elif String.Equals(def.Name, "CustomersFeed", StringComparison.OrdinalIgnoreCase) then
                                    SampleDataGenerator.createSampleCustomersCsv fullFp
                                elif String.Equals(def.Name, "RegionalTargets", StringComparison.OrdinalIgnoreCase) then
                                    SampleDataGenerator.createSampleExcelWorkbook fullFp
                                elif String.Equals(def.Name, "CommerceOps", StringComparison.OrdinalIgnoreCase) then
                                    SampleDataGenerator.createSampleCommerceExcelWorkbook fullFp
                                elif String.Equals(def.Name, "ProductCatalog", StringComparison.OrdinalIgnoreCase) then
                                    SampleDataGenerator.createSampleJsonFile fullFp
                                elif String.Equals(def.Name, "LogisticsHub", StringComparison.OrdinalIgnoreCase) then
                                    SampleDataGenerator.createSampleXmlFile fullFp
                            else if String.Equals(def.Name, "SampleStore", StringComparison.OrdinalIgnoreCase) then
                                SampleDataGenerator.ensureSampleStoreIndexes fullFp
                            elif String.Equals(def.Name, "InventoryStore", StringComparison.OrdinalIgnoreCase) then
                                SampleDataGenerator.ensureInventoryIndexes fullFp
            with _ ->
                ()
