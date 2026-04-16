namespace Jakwar

open System
open System.IO

module DriverManagement =
    let findUsableStagedSource (config: AppConfig) =
        config.DriverSources
        |> Array.tryFind (fun source ->
            source.Enabled
            && source.Kind.Equals("StagedDirectory", StringComparison.OrdinalIgnoreCase)
            && not (String.IsNullOrWhiteSpace(source.Path))
            && Directory.Exists(source.Path)
            && Directory.EnumerateFiles(source.Path, "*.inf", SearchOption.AllDirectories) |> Seq.tryHead |> Option.isSome)

    let isWindowsUpdateEnabled (config: AppConfig) =
        config.DriverSources
        |> Array.exists (fun source ->
            source.Enabled
            && source.Kind.Equals("WindowsUpdate", StringComparison.OrdinalIgnoreCase))

    let installFromDirectoryAsync (logger: Logger) (directoryPath: string) =
        task {
            let pattern = Path.Combine(directoryPath, "*.inf")

            let spec =
                { FileName = "pnputil.exe"
                  Arguments = [| "/add-driver"; pattern; "/subdirs"; "/install" |]
                  WorkingDirectory = directoryPath
                  Timeout = TimeSpan.FromMinutes(20.0) }

            let! result = ProcessExecution.runAsync spec

            if result.TimedOut then
                return Failure("pnputil timed out while installing staged driver packages.", true)
            elif result.ExitCode <> 0 then
                let detail = (result.StandardOutput + Environment.NewLine + result.StandardError).Trim()
                return Failure($"pnputil reported a failure while staging drivers from {directoryPath}.{Environment.NewLine}{detail}", true)
            else
                return Success(result.StandardOutput.Trim())
        }

    let searchWindowsUpdateDriversAsync (logger: Logger) =
        task {
            let script =
                """
$ErrorActionPreference = 'Stop'
$session = New-Object -ComObject Microsoft.Update.Session
$searcher = $session.CreateUpdateSearcher()
$result = $searcher.Search("IsInstalled=0 and Type='Driver'")
$result.Updates | ForEach-Object {
    [PSCustomObject]@{
        Title = [string]$_.Title
        UpdateId = [string]$_.Identity.UpdateID
    }
} | ConvertTo-Json -Depth 5 -Compress
"""
            let! jsonResult = PowerShell.runJsonAsync logger script

            match jsonResult with
            | Failure(message, _) -> return Failure(message, false)
            | Success json ->
                let updates =
                    JsonHelpers.asArray json.RootElement
                    |> Array.map (fun item ->
                        { Title = JsonHelpers.getStringOrDefault "Title" String.Empty item
                          UpdateId = JsonHelpers.getStringOrDefault "UpdateId" String.Empty item })

                return Success updates
        }

    let installWindowsUpdateDriversAsync (logger: Logger) =
        task {
            let script =
                """
$ErrorActionPreference = 'Stop'
$session = New-Object -ComObject Microsoft.Update.Session
$searcher = $session.CreateUpdateSearcher()
$result = $searcher.Search("IsInstalled=0 and Type='Driver'")

$updates = New-Object -ComObject Microsoft.Update.UpdateColl
foreach ($update in $result.Updates) {
    [void]$updates.Add($update)
}

if ($updates.Count -eq 0) {
    [PSCustomObject]@{
        Found = 0
        DownloadResultCode = 0
        InstallResultCode = 0
        RebootRequired = $false
    } | ConvertTo-Json -Depth 5 -Compress
    return
}

$downloader = $session.CreateUpdateDownloader()
$downloader.Updates = $updates
$downloadResult = $downloader.Download()

$installer = $session.CreateUpdateInstaller()
$installer.Updates = $updates
$installResult = $installer.Install()

[PSCustomObject]@{
    Found = [int]$updates.Count
    DownloadResultCode = [int]$downloadResult.ResultCode
    InstallResultCode = [int]$installResult.ResultCode
    RebootRequired = [bool]$installResult.RebootRequired
} | ConvertTo-Json -Depth 5 -Compress
"""
            let! jsonResult = PowerShell.runJsonAsync logger script

            match jsonResult with
            | Failure(message, _) -> return Failure(message, true)
            | Success json ->
                let root = json.RootElement
                let found = JsonHelpers.getIntOrDefault "Found" 0 root
                let rebootRequired = JsonHelpers.getBoolOrDefault "RebootRequired" false root
                let detail =
                    $"Found={found}; DownloadResultCode={JsonHelpers.getIntOrDefault "DownloadResultCode" 0 root}; InstallResultCode={JsonHelpers.getIntOrDefault "InstallResultCode" 0 root}; RebootRequired={rebootRequired}"

                return Success detail
        }
