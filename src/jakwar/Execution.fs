namespace Jakwar

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Threading.Tasks

module ProcessExecution =
    let private quoteArgument (value: string) =
        if String.IsNullOrEmpty(value) then
            "\"\""
        elif value.Contains(" ") || value.Contains("\t") || value.Contains("\"") then
            "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""
        else
            value

    let private buildArgumentLine (arguments: string array) =
        arguments |> Array.map quoteArgument |> String.concat " "

    let runAsync (spec: ProcessSpec) =
        task {
            let output = StringBuilder()
            let error = StringBuilder()
            let started = DateTimeOffset.UtcNow

            use process = new Process()
            let startInfo = ProcessStartInfo()
            startInfo.FileName <- spec.FileName
            startInfo.Arguments <- buildArgumentLine spec.Arguments
            startInfo.CreateNoWindow <- true
            startInfo.UseShellExecute <- false
            startInfo.RedirectStandardOutput <- true
            startInfo.RedirectStandardError <- true

            if not (String.IsNullOrWhiteSpace(spec.WorkingDirectory)) then
                startInfo.WorkingDirectory <- spec.WorkingDirectory

            process.StartInfo <- startInfo

            process.OutputDataReceived.Add(fun args ->
                if not (isNull args.Data) then
                    output.AppendLine(args.Data) |> ignore)

            process.ErrorDataReceived.Add(fun args ->
                if not (isNull args.Data) then
                    error.AppendLine(args.Data) |> ignore)

            if not (process.Start()) then
                return
                    { CommandLine = $"{spec.FileName} {startInfo.Arguments}".Trim()
                      ExitCode = -1
                      StandardOutput = String.Empty
                      StandardError = "Process failed to start."
                      TimedOut = false
                      StartedUtc = started
                      EndedUtc = DateTimeOffset.UtcNow }
            else
                process.BeginOutputReadLine()
                process.BeginErrorReadLine()

                let timeoutMs =
                    if spec.Timeout.TotalMilliseconds <= 0 then
                        0
                    elif spec.Timeout.TotalMilliseconds > float Int32.MaxValue then
                        Int32.MaxValue
                    else
                        int spec.Timeout.TotalMilliseconds

                let! exited = Task.Run(fun () -> process.WaitForExit(timeoutMs))

                if not exited then
                    try
                        process.Kill(true)
                    with _ ->
                        ()

                if exited then
                    process.WaitForExit()

                return
                    { CommandLine = $"{spec.FileName} {startInfo.Arguments}".Trim()
                      ExitCode = if exited then process.ExitCode else -1
                      StandardOutput = output.ToString()
                      StandardError = error.ToString()
                      TimedOut = not exited
                      StartedUtc = started
                      EndedUtc = DateTimeOffset.UtcNow }
        }
