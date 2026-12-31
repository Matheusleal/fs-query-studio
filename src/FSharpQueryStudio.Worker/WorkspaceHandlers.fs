namespace FSharpQueryStudio.Worker

open System
open System.IO
open System.Text.Json
open System.Threading.Tasks
open FSharpQueryStudio.Protocol
open FSharpQueryStudio.Connectors
open FSharpQueryStudio.Storage
open WorkerContext
open ConnectionHandlers

module WorkspaceHandlers =

    type SyncDataSourcesResult =
        {
            TargetDir: string
            StagedCount: int
            SkippedCount: int
            Total: int
            ElapsedMs: int64
        }

    let handleCreateSampleData (request: WorkerRequestFrame) : WorkerResponseFrame =
        try
            let dir =
                let tryGetProp (name: string) =
                    try
                        if request.Params.ValueKind = JsonValueKind.Object then
                            let mutable prop = Unchecked.defaultof<JsonElement>

                            if
                                request.Params.TryGetProperty(name, &prop)
                                && prop.ValueKind = JsonValueKind.String
                            then
                                let v = prop.GetString()
                                if String.IsNullOrWhiteSpace v then None else Some v
                            else
                                None
                        else
                            None
                    with _ ->
                        None

                tryGetProp "targetDir"
                |> Option.orElse (tryGetProp "targetDirectory")
                |> Option.orElse (tryGetProp "TargetDir")
                |> Option.orElse (tryGetProp "TargetDirectory")
                |> Option.defaultValue (workspaceDir ())

            let language =
                let tryGetProp (name: string) =
                    try
                        if request.Params.ValueKind = JsonValueKind.Object then
                            let mutable prop = Unchecked.defaultof<JsonElement>

                            if
                                request.Params.TryGetProperty(name, &prop)
                                && prop.ValueKind = JsonValueKind.String
                            then
                                let v = prop.GetString()

                                if String.IsNullOrWhiteSpace v then
                                    None
                                else
                                    Some(v.Trim().ToLowerInvariant())
                            else
                                None
                        else
                            None
                    with _ ->
                        None

                tryGetProp "language"
                |> Option.orElse (tryGetProp "Language")
                |> Option.orElse (tryGetProp "lang")

            let result =
                WorkspaceOperations.createSampleDataWithLanguage dir language secretStore

            {
                Id = request.Id
                Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                Error = None
            }
        with ex ->
            {
                Id = request.Id
                Result = None
                Error =
                    Some
                        {
                            Code = "sample/createFailed"
                            Message = ex.Message
                        }
            }

    let handleCreateAdvancedSamples (request: WorkerRequestFrame) : WorkerResponseFrame =
        try
            let dir =
                let tryGetProp (name: string) =
                    try
                        if request.Params.ValueKind = JsonValueKind.Object then
                            let mutable prop = Unchecked.defaultof<JsonElement>

                            if
                                request.Params.TryGetProperty(name, &prop)
                                && prop.ValueKind = JsonValueKind.String
                            then
                                let v = prop.GetString()
                                if String.IsNullOrWhiteSpace v then None else Some v
                            else
                                None
                        else
                            None
                    with _ ->
                        None

                tryGetProp "targetDir"
                |> Option.orElse (tryGetProp "targetDirectory")
                |> Option.orElse (tryGetProp "TargetDir")
                |> Option.orElse (tryGetProp "TargetDirectory")
                |> Option.defaultValue (workspaceDir ())

            let engines =
                try
                    if request.Params.ValueKind = JsonValueKind.Object then
                        let mutable prop = Unchecked.defaultof<JsonElement>

                        if
                            (request.Params.TryGetProperty("engines", &prop)
                             || request.Params.TryGetProperty("selectedEngines", &prop))
                            && prop.ValueKind = JsonValueKind.Array
                        then
                            [
                                for el in prop.EnumerateArray() do
                                    if el.ValueKind = JsonValueKind.String then
                                        let s = el.GetString()

                                        if not (String.IsNullOrWhiteSpace s) then
                                            yield s
                            ]
                        else
                            [ "sqlite"; "postgresql"; "sqlserver" ]
                    else
                        [ "sqlite"; "postgresql"; "sqlserver" ]
                with _ ->
                    [ "sqlite"; "postgresql"; "sqlserver" ]

            let language =
                let tryGetProp (name: string) =
                    try
                        if request.Params.ValueKind = JsonValueKind.Object then
                            let mutable prop = Unchecked.defaultof<JsonElement>

                            if
                                request.Params.TryGetProperty(name, &prop)
                                && prop.ValueKind = JsonValueKind.String
                            then
                                let v = prop.GetString()

                                if String.IsNullOrWhiteSpace v then
                                    None
                                else
                                    Some(v.Trim().ToLowerInvariant())
                            else
                                None
                        else
                            None
                    with _ ->
                        None

                tryGetProp "language"
                |> Option.orElse (tryGetProp "Language")
                |> Option.orElse (tryGetProp "lang")

            let result =
                WorkspaceOperations.createAdvancedSamplesWithLanguage dir engines language secretStore

            {
                Id = request.Id
                Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                Error = None
            }
        with ex ->
            {
                Id = request.Id
                Result = None
                Error =
                    Some
                        {
                            Code = "sample/createAdvancedFailed"
                            Message = ex.Message
                        }
            }

    let handleInitEmptyProject (request: WorkerRequestFrame) : WorkerResponseFrame =
        try
            let rootDir = tryGetWorkspaceDir request.Params
            let result = WorkspaceOperations.initEmptyProject rootDir

            {
                Id = request.Id
                Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                Error = None
            }
        with ex ->
            {
                Id = request.Id
                Result = None
                Error =
                    Some
                        {
                            Code = "workspace/initFailed"
                            Message = ex.Message
                        }
            }

    let handleAutoImportDataSources (request: WorkerRequestFrame) : WorkerResponseFrame =
        try
            let rawDir = tryGetWorkspaceDir request.Params
            let result = WorkspaceOperations.autoImportDataSources rawDir secretStore

            {
                Id = request.Id
                Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                Error = None
            }
        with ex ->
            {
                Id = request.Id
                Result = None
                Error =
                    Some
                        {
                            Code = "workspace/autoImportFailed"
                            Message = ex.Message
                        }
            }

    let handleSyncDataSources (request: WorkerRequestFrame) : Task<WorkerResponseFrame> =
        task {
            try
                let targetDir = tryGetWorkspaceDir request.Params
                let connections = readEffectiveConnections targetDir false
                let! summary = Connections.syncDataSources targetDir connections secretStore
                EntityBackgroundGenerator.triggerBackgroundGeneration targetDir connections secretStore

                let result: SyncDataSourcesResult =
                    {
                        TargetDir = targetDir
                        StagedCount = summary.StagedCount
                        SkippedCount = summary.SkippedCount
                        Total = summary.Total
                        ElapsedMs = summary.ElapsedMs
                    }

                return
                    {
                        Id = request.Id
                        Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                        Error = None
                    }
            with ex ->
                return
                    {
                        Id = request.Id
                        Result = None
                        Error =
                            Some
                                {
                                    Code = "workspace/syncDataSourcesFailed"
                                    Message = ex.Message
                                }
                    }
        }

    let handleWorkspaceUpgrade (request: WorkerRequestFrame) : WorkerResponseFrame =
        try
            let rootDir = tryGetWorkspaceDir request.Params
            let report = ProjectUpgrader.upgradeWorkspace rootDir

            let result: WorkspaceUpgradeResult =
                {
                    Upgraded = report.Upgraded
                    PreviousVersion = report.PreviousVersion
                    CurrentVersion = report.CurrentVersion
                    Actions = report.Actions
                }

            {
                Id = request.Id
                Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                Error = None
            }
        with ex ->
            {
                Id = request.Id
                Result = None
                Error =
                    Some
                        {
                            Code = "workspace/upgradeFailed"
                            Message = ex.Message
                        }
            }
