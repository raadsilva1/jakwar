namespace Jakwar

open System
open System.IO
open System.Text.Json

type ResumeStore(stateRoot: string) =
    let options = JsonSerializerOptions(WriteIndented = true)
    let resolvedRoot =
        let path = Environment.ExpandEnvironmentVariables(stateRoot)
        Directory.CreateDirectory(path) |> ignore
        path

    member _.StateRoot = resolvedRoot

    member _.Create(actionName: string, lastStepId: string) =
        let sessionId = Guid.NewGuid().ToString("N")
        let filePath = Path.Combine(resolvedRoot, $"resume-{sessionId}.json")

        let state =
            { SessionId = sessionId
              RequestedAction = actionName
              LastStepId = lastStepId
              CreatedUtc = DateTimeOffset.UtcNow.ToString("O")
              UpdatedUtc = DateTimeOffset.UtcNow.ToString("O") }

        File.WriteAllText(filePath, JsonSerializer.Serialize(state, options))
        filePath, state

    member _.Save(filePath: string, state: ResumeState) =
        let payload = { state with UpdatedUtc = DateTimeOffset.UtcNow.ToString("O") }
        File.WriteAllText(filePath, JsonSerializer.Serialize(payload, options))

    member _.TryLoad(filePath: string) =
        if String.IsNullOrWhiteSpace(filePath) || not (File.Exists(filePath)) then
            None
        else
            let text = File.ReadAllText(filePath)
            JsonSerializer.Deserialize<ResumeState>(text, options) |> Some

    member _.Delete(filePath: string) =
        if File.Exists(filePath) then
            File.Delete(filePath)
