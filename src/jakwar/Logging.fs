namespace Jakwar

open System
open System.IO
open System.Text.Json

type Logger(logRoot: string) =
    let gate = obj ()
    let resolvedRoot =
        let path = Environment.ExpandEnvironmentVariables(logRoot)
        Directory.CreateDirectory(path) |> ignore
        path

    let currentFile =
        let stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss")
        Path.Combine(resolvedRoot, $"jakwar-{stamp}.log.jsonl")

    member _.LogRoot = resolvedRoot
    member _.CurrentLogFile = currentFile

    member _.Write(level: string, eventId: string, message: string, details: string) =
        lock gate (fun () ->
            let payload =
                {| timestampUtc = DateTimeOffset.UtcNow.ToString("O")
                   level = level
                   eventId = eventId
                   message = message
                   details = details |}

            let json = JsonSerializer.Serialize(payload)
            File.AppendAllText(currentFile, json + Environment.NewLine))

    member this.Info(eventId: string, message: string, details: string) =
        this.Write("Information", eventId, message, details)

    member this.Warn(eventId: string, message: string, details: string) =
        this.Write("Warning", eventId, message, details)

    member this.Error(eventId: string, message: string, details: string) =
        this.Write("Error", eventId, message, details)
