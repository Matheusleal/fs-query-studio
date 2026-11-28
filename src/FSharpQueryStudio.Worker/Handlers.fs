namespace FSharpQueryStudio.Worker

open System
open System.IO
open System.Text.Json
open System.Threading.Tasks
open Serilog
open FSharpQueryStudio.Protocol
open FSharpQueryStudio.Execution
open FSharpQueryStudio.Connectors
open WorkerContext
open ExecutionHandlers
open AnalysisHandlers
open ResultsHandlers
open ConnectionHandlers
open WorkspaceHandlers

module Handlers =

    let workspaceDir = WorkerContext.workspaceDir
    let setWorkspaceDirForTests = WorkerContext.setWorkspaceDirForTests
    let waitForPendingGeneration = WorkerContext.waitForPendingGeneration
    let configureSecretStore = WorkerContext.configureSecretStore
    let configureHostChannel = WorkerContext.configureHostChannel
    let resolveWorkspaceForDocument = WorkerContext.resolveWorkspaceForDocument
    let ensureSampleFilesHealed = WorkerContext.ensureSampleFilesHealed

    let handleHealth (request: WorkerRequestFrame) : WorkerResponseFrame =
        let health: HealthInfo =
            {
                Version = workerVersion ()
                Capabilities = []
            }

        {
            Id = request.Id
            Result = Some(JsonSerializer.SerializeToElement(health, Serialization.options))
            Error = None
        }

    let beginEvaluate = ExecutionHandlers.beginEvaluate
    let runEvaluate = ExecutionHandlers.runEvaluate
    let handleEvaluate = ExecutionHandlers.handleEvaluate
    let handleSessionReset = ExecutionHandlers.handleSessionReset
    let handleCancel = ExecutionHandlers.handleCancel

    let handleAnalysisCheck = AnalysisHandlers.handleAnalysisCheck
    let handleAnalysisHover = AnalysisHandlers.handleAnalysisHover
    let handleAnalysisDefinition = AnalysisHandlers.handleAnalysisDefinition
    let handleAnalysisSignatureHelp = AnalysisHandlers.handleAnalysisSignatureHelp
    let handleAnalysisComplete = AnalysisHandlers.handleAnalysisComplete
    let handleAnalysisRename = AnalysisHandlers.handleAnalysisRename

    let handleResultsPage = ResultsHandlers.handleResultsPage
    let handleResultsExportCsv = ResultsHandlers.handleResultsExportCsv
    let handleResultsDiscard = ResultsHandlers.handleResultsDiscard

    let handleConnectionRegister = ConnectionHandlers.handleConnectionRegister
    let handleConnectionList = ConnectionHandlers.handleConnectionList
    let handleConnectorList = ConnectionHandlers.handleConnectorList
    let handleConnectionRemove = ConnectionHandlers.handleConnectionRemove
    let handleConnectionSchema = ConnectionHandlers.handleConnectionSchema

    let handleCreateSampleData = WorkspaceHandlers.handleCreateSampleData
    let handleCreateAdvancedSamples = WorkspaceHandlers.handleCreateAdvancedSamples
    let handleInitEmptyProject = WorkspaceHandlers.handleInitEmptyProject
    let handleAutoImportDataSources = WorkspaceHandlers.handleAutoImportDataSources
    let handleSyncDataSources = WorkspaceHandlers.handleSyncDataSources
    let handleWorkspaceUpgrade = WorkspaceHandlers.handleWorkspaceUpgrade

    let dispatch (request: WorkerRequestFrame) : Task<WorkerResponseFrame> =
        task {
            match request.Method with
            | "worker/health" -> return handleHealth request
            | "execution/evaluate" -> return handleEvaluate request
            | "execution/cancel" -> return handleCancel request
            | "session/reset" -> return handleSessionReset request
            | "analysis/check" -> return! handleAnalysisCheck request
            | "analysis/hover" -> return! handleAnalysisHover request
            | "analysis/definition" -> return! handleAnalysisDefinition request
            | "analysis/signatureHelp" -> return! handleAnalysisSignatureHelp request
            | "analysis/complete" -> return! handleAnalysisComplete request
            | "analysis/rename" -> return! handleAnalysisRename request
            | "results/page" -> return handleResultsPage request
            | "results/exportCsv" -> return handleResultsExportCsv request
            | "results/discard" -> return handleResultsDiscard request
            | "connector/list" -> return handleConnectorList request
            | "connection/list" -> return handleConnectionList request

            | "connection/register" -> return handleConnectionRegister request
            | "connection/remove" -> return handleConnectionRemove request
            | "connection/refresh"
            | "workspace/refreshEntities" ->
                Connections.clearSchemaCache ()
                EntityBackgroundGenerator.resetCache ()
                verifiedWorkspaceEntities.Clear()
                let defaultDir = Directory.GetCurrentDirectory()

                let targetWs =
                    try
                        let doc = JsonDocument.Parse(request.Params.GetRawText())
                        let root = doc.RootElement
                        let mutable prop = Unchecked.defaultof<JsonElement>

                        if
                            root.TryGetProperty("workspaceDir", &prop)
                            || root.TryGetProperty("workspaceDirectory", &prop)
                            || root.TryGetProperty("targetDir", &prop)
                        then
                            prop.GetString()
                        else
                            defaultDir
                    with _ ->
                        defaultDir

                if not (String.IsNullOrEmpty targetWs) && Directory.Exists targetWs then
                    let connections = readEffectiveConnections targetWs false

                    try
                        (EntityBackgroundGenerator.generateForConnectionsAsync targetWs connections secretStore)
                            .GetAwaiter()
                            .GetResult()
                        |> ignore
                    with ex ->
                        Log.Warning("FS Query Studio: Forced entity regeneration failed: {Error}", ex.Message)

                SessionStore.resetAll ()

                return
                    {
                        Id = request.Id
                        Result = Some(JsonSerializer.SerializeToElement({| ok = true |}, Serialization.options))
                        Error = None
                    }
            | "connection/schema" -> return! handleConnectionSchema request
            | "workspace/createSampleData" -> return handleCreateSampleData request
            | "workspace/createAdvancedSamples" -> return handleCreateAdvancedSamples request
            | "workspace/initProject"
            | "workspace/initEmptyProject" -> return handleInitEmptyProject request
            | "workspace/autoImportDataSources"
            | "workspace/autoImportFolder" -> return handleAutoImportDataSources request
            | "workspace/syncDataSources" -> return! handleSyncDataSources request
            | "workspace/upgrade" -> return handleWorkspaceUpgrade request
            | unknown ->
                return
                    {
                        Id = request.Id
                        Result = None
                        Error =
                            Some
                                {
                                    Code = "method/unknown"
                                    Message = $"Unknown method: {unknown}"
                                }
                    }
        }
