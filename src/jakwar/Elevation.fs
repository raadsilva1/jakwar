namespace Jakwar

open System
open System.Diagnostics

module Elevation =
    let relaunchElevated (resumeFile: string) =
        let exePath = Environment.ProcessPath

        if String.IsNullOrWhiteSpace(exePath) then
            Failure("Unable to resolve the current executable path for elevation.", false)
        else
            try
                let startInfo = ProcessStartInfo()
                startInfo.FileName <- exePath
                startInfo.Arguments <- $"--resume-state \"{resumeFile}\""
                startInfo.UseShellExecute <- true
                startInfo.Verb <- "runas"
                startInfo.WorkingDirectory <- AppContext.BaseDirectory

                Process.Start(startInfo) |> ignore
                Success()
            with ex ->
                Failure($"Elevation was not accepted or could not be started: {ex.Message}", false)
