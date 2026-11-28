namespace FSharpQueryStudio.Worker

open System
open System.IO
open System.Text.Json
open System.Threading.Tasks
open Serilog
open FSharpQueryStudio.Protocol
open FSharpQueryStudio.Fsac
open FSharpQueryStudio.Storage
open FSharpQueryStudio.Connectors
open WorkerContext

module AnalysisHandlers =

    let ensureEntitiesReadyForDocument (docUriStr: string) =
        try
            let ws = resolveWorkspaceForDocument docUriStr
            let wsFile = Workspace.workspaceFilePath ws
            let genFile = EntityBackgroundGenerator.generatedFilePath ws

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

            match verifiedWorkspaceEntities.TryGetValue(ws) with
            | true, cached when
                cached.WorkspaceFileTimestamp = wsTimestamp
                && cached.GeneratedFileTimestamp = genTimestamp
                && genTimestamp <> DateTime.MinValue
                ->
                ()
            | _ ->
                let connections = readEffectiveConnections ws false
                EntityBackgroundGenerator.ensureGenerated ws connections secretStore

                let newGenTimestamp =
                    if File.Exists genFile then
                        File.GetLastWriteTimeUtc genFile
                    else
                        DateTime.MinValue

                verifiedWorkspaceEntities.[ws] <-
                    {
                        WorkspaceFileTimestamp = wsTimestamp
                        GeneratedFileTimestamp = newGenTimestamp
                    }
        with ex ->
            Log.Warning(
                "FS Query Studio: Failed to ensure entities ready before analysis for {Uri}: {Error}",
                docUriStr,
                ex.Message
            )

    let ensureEntitiesReady () = ensureEntitiesReadyForDocument ""

    let handleAnalysisCheck (request: WorkerRequestFrame) : Task<WorkerResponseFrame> =
        task {
            let checkParams =
                JsonSerializer.Deserialize<AnalysisCheckParams>(request.Params, Serialization.options)

            ensureEntitiesReadyForDocument checkParams.DocumentUri

            let! diagnostics =
                FsacBridge.check checkParams.DocumentUri checkParams.Version checkParams.Source

            let result: AnalysisCheckResult = { Diagnostics = diagnostics }

            return
                {
                    Id = request.Id
                    Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                    Error = None
                }
        }

    let handleAnalysisHover (request: WorkerRequestFrame) : Task<WorkerResponseFrame> =
        task {
            let hoverParams =
                JsonSerializer.Deserialize<AnalysisHoverParams>(request.Params, Serialization.options)

            ensureEntitiesReadyForDocument hoverParams.DocumentUri

            let! hover =
                FsacBridge.hover
                    hoverParams.DocumentUri
                    hoverParams.Version
                    hoverParams.Source
                    hoverParams.Line
                    hoverParams.Column

            let result: AnalysisHoverResult = { Hover = hover }

            return
                {
                    Id = request.Id
                    Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                    Error = None
                }
        }

    let handleAnalysisDefinition (request: WorkerRequestFrame) : Task<WorkerResponseFrame> =
        task {
            let definitionParams =
                JsonSerializer.Deserialize<AnalysisDefinitionParams>(request.Params, Serialization.options)

            ensureEntitiesReadyForDocument definitionParams.DocumentUri

            let! location =
                FsacBridge.definition
                    definitionParams.DocumentUri
                    definitionParams.Version
                    definitionParams.Source
                    definitionParams.Line
                    definitionParams.Column

            let result: AnalysisDefinitionResult = { Location = location }

            return
                {
                    Id = request.Id
                    Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                    Error = None
                }
        }

    let handleAnalysisSignatureHelp (request: WorkerRequestFrame) : Task<WorkerResponseFrame> =
        task {
            let signatureHelpParams =
                JsonSerializer.Deserialize<AnalysisSignatureHelpParams>(request.Params, Serialization.options)

            let! signatureHelp =
                FsacBridge.signatureHelp
                    signatureHelpParams.DocumentUri
                    signatureHelpParams.Version
                    signatureHelpParams.Source
                    signatureHelpParams.Line
                    signatureHelpParams.Column

            let result: AnalysisSignatureHelpResult = { SignatureHelp = signatureHelp }

            return
                {
                    Id = request.Id
                    Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                    Error = None
                }
        }

    let handleAnalysisComplete (request: WorkerRequestFrame) : Task<WorkerResponseFrame> =
        task {
            let completionParams =
                JsonSerializer.Deserialize<AnalysisCompletionParams>(request.Params, Serialization.options)

            ensureEntitiesReadyForDocument completionParams.DocumentUri

            let! items =
                FsacBridge.complete
                    completionParams.DocumentUri
                    completionParams.Version
                    completionParams.Source
                    completionParams.Line
                    completionParams.Column

            let result: AnalysisCompletionResult =
                {
                    Items = items |> List.map (fun i -> i.Label)
                    DetailedItems = Some items
                }

            return
                {
                    Id = request.Id
                    Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                    Error = None
                }
        }

    let handleAnalysisRename (request: WorkerRequestFrame) : Task<WorkerResponseFrame> =
        task {
            let renameParams =
                JsonSerializer.Deserialize<AnalysisRenameParams>(request.Params, Serialization.options)

            let! edits =
                FsacBridge.rename
                    renameParams.DocumentUri
                    renameParams.Version
                    renameParams.Source
                    renameParams.Line
                    renameParams.Column

            let result: AnalysisRenameResult = { Edits = edits }

            return
                {
                    Id = request.Id
                    Result = Some(JsonSerializer.SerializeToElement(result, Serialization.options))
                    Error = None
                }
        }
