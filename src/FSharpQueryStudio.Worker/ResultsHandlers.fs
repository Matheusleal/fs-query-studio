namespace FSharpQueryStudio.Worker

open System
open System.IO
open System.Text.Json
open FSharpQueryStudio.Protocol
open FSharpQueryStudio.Results
open WorkerContext

module ResultsHandlers =

    let handleResultsPage (request: WorkerRequestFrame) : WorkerResponseFrame =
        let pageParams =
            JsonSerializer.Deserialize<ResultPageRequest>(request.Params, Serialization.options)

        match pagingCursors.TryGetValue(pageParams.ContinuationToken) with
        | true, cursor ->
            let rows, hasMore = cursor.TakePage(Projection.PreviewRowLimit)

            if not hasMore then
                match pagingCursors.TryRemove(pageParams.ContinuationToken) with
                | true, c -> disposeCursor c
                | false, _ -> ()

            let page: ResultPage =
                {
                    Rows = rows |> Array.map (fun r -> [| r |])
                    IsTruncated = hasMore
                    ContinuationToken = (if hasMore then Some pageParams.ContinuationToken else None)
                }

            {
                Id = request.Id
                Result = Some(JsonSerializer.SerializeToElement(page, Serialization.options))
                Error = None
            }
        | _ ->
            {
                Id = request.Id
                Result = None
                Error =
                    Some
                        {
                            Code = "results/unknownToken"
                            Message = "The continuation token is unknown or has expired."
                        }
            }

    let handleResultsExportCsv (request: WorkerRequestFrame) : WorkerResponseFrame =
        let exportParams =
            JsonSerializer.Deserialize<ExportCsvParams>(request.Params, Serialization.options)

        let targetWs = resolveWorkspaceForDocument exportParams.DocumentUri

        let fullPath =
            if Path.IsPathRooted exportParams.FilePath then
                exportParams.FilePath
            else
                Path.Combine(targetWs, exportParams.FilePath)

        match ResultRetention.tryGet exportParams.DocumentUri with
        | None ->
            {
                Id = request.Id
                Result = None
                Error =
                    Some
                        {
                            Code = "results/nothingToExport"
                            Message = $"No retained table result for '{exportParams.DocumentUri}'."
                        }
            }
        | Some retained ->
            try
                let dir = Path.GetDirectoryName fullPath

                if not (String.IsNullOrEmpty dir) && not (Directory.Exists dir) then
                    Directory.CreateDirectory(dir) |> ignore

                use writer = new StreamWriter(fullPath, false, System.Text.Encoding.UTF8)
                CsvExport.write writer retained.Columns retained.Rows

                {
                    Id = request.Id
                    Result = Some(JsonSerializer.SerializeToElement({| acknowledged = true |}, Serialization.options))
                    Error = None
                }
            with ex ->
                {
                    Id = request.Id
                    Result = None
                    Error =
                        Some
                            {
                                Code = "results/exportFailed"
                                Message = ex.Message
                            }
                }

    let handleResultsDiscard (request: WorkerRequestFrame) : WorkerResponseFrame =
        let discardParams =
            JsonSerializer.Deserialize<ResultsDiscardParams>(request.Params, Serialization.options)

        ResultRetention.discard discardParams.DocumentUri

        {
            Id = request.Id
            Result = Some(JsonSerializer.SerializeToElement({| acknowledged = true |}, Serialization.options))
            Error = None
        }
