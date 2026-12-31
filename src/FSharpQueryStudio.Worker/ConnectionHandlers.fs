namespace FSharpQueryStudio.Worker

open System
open System.IO
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open FSharpQueryStudio.Protocol
open FSharpQueryStudio.Connectors
open FSharpQueryStudio.Storage
open WorkerContext

module ConnectionHandlers =

    let tryGetWorkspaceDir (paramsElem: JsonElement) : string =
        try
            if paramsElem.ValueKind = JsonValueKind.Object then
                let mutable prop = Unchecked.defaultof<JsonElement>

                if
                    (paramsElem.TryGetProperty("workspaceDir", &prop)
                     || paramsElem.TryGetProperty("targetDir", &prop)
                     || paramsElem.TryGetProperty("WorkspaceDir", &prop)
                     || paramsElem.TryGetProperty("TargetDir", &prop))
                    && prop.ValueKind = JsonValueKind.String
                then
                    let v = prop.GetString()
                    if String.IsNullOrWhiteSpace v then workspaceDir () else v
                else
                    workspaceDir ()
            else
                workspaceDir ()
        with _ ->
            workspaceDir ()

    let handleConnectionRegister (request: WorkerRequestFrame) : WorkerResponseFrame =
        let targetWs = tryGetWorkspaceDir request.Params

        let connection =
            JsonSerializer.Deserialize<ConnectionDefinition>(request.Params, Serialization.options)

        if targetWs <> (workspaceDir ()) then
            let fsqsDir = Path.Combine(targetWs, ".fsqs")

            if
                not (Directory.Exists fsqsDir)
                && not (targetWs.EndsWith(".fsqs", StringComparison.OrdinalIgnoreCase))
            then
                Directory.CreateDirectory fsqsDir |> ignore

        let updated = Workspace.registerConnection targetWs connection
        invalidateWorkspaceEntitiesCache ()
        Connections.configure (WorkspaceConnectionResolver(updated, secretStore, targetWs))
        EntityBackgroundGenerator.triggerBackgroundGeneration targetWs updated secretStore
        Connections.triggerBackgroundSync targetWs updated secretStore

        {
            Id = request.Id
            Result = Some(JsonSerializer.SerializeToElement(updated, Serialization.options))
            Error = None
        }

    let handleConnectionList (request: WorkerRequestFrame) : WorkerResponseFrame =
        let targetWs = tryGetWorkspaceDir request.Params
        let connections = readEffectiveConnections targetWs true

        {
            Id = request.Id
            Result = Some(JsonSerializer.SerializeToElement({| connections = connections |}, Serialization.options))
            Error = None
        }

    let handleConnectorList (request: WorkerRequestFrame) : WorkerResponseFrame =
        try
            BuiltinConnectors.registerDefaults ()

            let descriptors =
                ConnectorRegistry.Instance.AllDescriptors()
                |> List.map ConnectorDescriptor.toDto

            let result: ConnectorListResult = { Connectors = descriptors }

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
                            Code = "connector/listFailed"
                            Message = ex.Message
                        }
            }

    let handleConnectionRemove (request: WorkerRequestFrame) : WorkerResponseFrame =
        let targetWs = tryGetWorkspaceDir request.Params

        let removeParams =
            JsonSerializer.Deserialize<ConnectionRemoveParams>(request.Params, Serialization.options)

        let updated = Workspace.removeConnection targetWs removeParams.Id
        invalidateWorkspaceEntitiesCache ()

        if targetWs <> (workspaceDir ()) then
            Workspace.removeConnection (workspaceDir ()) removeParams.Id |> ignore

        Connections.configure (WorkspaceConnectionResolver(updated, secretStore, targetWs))
        EntityBackgroundGenerator.triggerBackgroundGeneration targetWs updated secretStore

        {
            Id = request.Id
            Result = Some(JsonSerializer.SerializeToElement(updated, Serialization.options))
            Error = None
        }

    let handleConnectionSchema (request: WorkerRequestFrame) : Task<WorkerResponseFrame> =
        task {
            let schemaParams =
                JsonSerializer.Deserialize<ConnectionSchemaParams>(request.Params, Serialization.options)

            let targetWs = tryGetWorkspaceDir request.Params

            let connections =
                let local = Workspace.readConnections targetWs

                if local |> List.exists (fun c -> c.Id = schemaParams.Id) then
                    local
                else
                    Workspace.readConnections (workspaceDir ())

            match connections |> List.tryFind (fun c -> c.Id = schemaParams.Id) with
            | None ->
                return
                    {
                        Id = request.Id
                        Result = None
                        Error =
                            Some
                                {
                                    Code = "connection/unknown"
                                    Message = $"No connection is registered with Id '{schemaParams.Id}'."
                                }
                    }
            | Some definition ->
                try
                    let resolver =
                        WorkspaceConnectionResolver([ definition ], secretStore, targetWs) :> IConnectionResolver

                    let connector = resolver.Resolve(definition.Name)
                    let! tables = connector.DiscoverSchemaAsync(CancellationToken.None)

                    EntityBackgroundGenerator.triggerBackgroundGeneration targetWs connections secretStore

                    let result: ConnectionSchemaResult =
                        {
                            Tables =
                                tables
                                |> List.map (fun t ->
                                    {
                                        Name = t.Name
                                        Columns =
                                            t.Columns
                                            |> List.map (fun c ->
                                                ({ Name = c.Name; DataType = c.DataType }: SchemaColumn))
                                    }
                                    : SchemaTable)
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
                                        Code = "connection/schemaFailed"
                                        Message = ex.Message
                                    }
                        }
        }
