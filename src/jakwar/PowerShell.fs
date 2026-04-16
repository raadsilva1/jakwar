namespace Jakwar

open System
open System.IO
open System.Text
open System.Text.Json
open System.Threading.Tasks

module PowerShell =
    let private resolvePowerShellExe () =
        let systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows)
        let candidate = Path.Combine(systemRoot, "System32", "WindowsPowerShell", "v1.0", "powershell.exe")
        if File.Exists(candidate) then candidate else "powershell.exe"

    let private encodeScript (script: string) =
        let bytes = Encoding.Unicode.GetBytes(script)
        Convert.ToBase64String(bytes)

    let runScriptAsync (logger: Logger) (script: string) =
        task {
            let encoded = encodeScript script

            let spec =
                { FileName = resolvePowerShellExe ()
                  Arguments =
                    [| "-NoLogo"
                       "-NoProfile"
                       "-NonInteractive"
                       "-ExecutionPolicy"
                       "Bypass"
                       "-EncodedCommand"
                       encoded |]
                  WorkingDirectory = String.Empty
                  Timeout = TimeSpan.FromMinutes(15.0) }

            logger.Info("powershell.exec", "Executing PowerShell script.", spec.FileName)
            let! result = ProcessExecution.runAsync spec

            if result.TimedOut then
                logger.Error("powershell.timeout", "PowerShell execution timed out.", result.CommandLine)
            elif result.ExitCode <> 0 then
                logger.Warn("powershell.nonzero", "PowerShell execution returned a non-zero exit code.", result.StandardError)

            return result
        }

    let runJsonAsync (logger: Logger) (script: string) =
        task {
            let! result = runScriptAsync logger script

            if result.TimedOut then
                return Failure("The PowerShell command timed out.", false)
            elif result.ExitCode <> 0 then
                let combined = (result.StandardOutput + Environment.NewLine + result.StandardError).Trim()
                return Failure(combined, false)
            else
                let raw = result.StandardOutput.Trim()

                if String.IsNullOrWhiteSpace(raw) then
                    return Failure("The PowerShell command returned no JSON payload.", false)
                else
                    try
                        let json = JsonDocument.Parse(raw)
                        return Success(json)
                    with ex ->
                        let detail = $"Unable to parse PowerShell JSON output: {ex.Message}{Environment.NewLine}{raw}"
                        return Failure(detail, false)
        }
