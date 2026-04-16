namespace Jakwar

open System

module FeatureManager =
    let listAsync (logger: Logger) =
        task {
            let script =
                """
$ErrorActionPreference = 'Stop'
Import-Module ServerManager
Get-WindowsFeature |
    Select-Object Name,DisplayName,InstallState,Installed |
    ConvertTo-Json -Depth 5 -Compress
"""
            let! jsonResult = PowerShell.runJsonAsync logger script

            match jsonResult with
            | Failure(message, _) -> return Failure(message, false)
            | Success json ->
                let items =
                    JsonHelpers.asArray json.RootElement
                    |> Array.map (fun item ->
                        { Name = JsonHelpers.getStringOrDefault "Name" String.Empty item
                          DisplayName = JsonHelpers.getStringOrDefault "DisplayName" String.Empty item
                          InstallState = JsonHelpers.getStringOrDefault "InstallState" String.Empty item
                          Installed = JsonHelpers.getBoolOrDefault "Installed" false item })

                return Success items
        }

    let private hardwareClasses (devices: HardwareDevice array) =
        devices
        |> Array.map (fun d -> if String.IsNullOrWhiteSpace(d.PnpClass) then "OTHER" else d.PnpClass.Trim().ToUpperInvariant())
        |> Set.ofArray

    let recommend (config: AppConfig) (environment: EnvironmentInfo) (devices: HardwareDevice array) (features: FeatureState array) =
        let classes = hardwareClasses devices

        config.FeatureCatalog
        |> Array.filter (fun item -> item.EnabledByDefault)
        |> Array.filter (fun item ->
            not item.RequiresDesktopExperience
            || environment.InstallationType.IndexOf("Desktop", StringComparison.OrdinalIgnoreCase) >= 0
            || environment.InstallationType.Equals("Server", StringComparison.OrdinalIgnoreCase))
        |> Array.filter (fun item ->
            item.OnlyWhenHardwareClasses.Length = 0
            || item.OnlyWhenHardwareClasses
               |> Array.exists (fun c -> classes.Contains(c.Trim().ToUpperInvariant())))
        |> Array.choose (fun item ->
            features
            |> Array.tryFind (fun state -> state.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase))
            |> Option.bind (fun state -> if state.Installed then None else Some item))

    let installAsync (logger: Logger) (featureName: string) =
        task {
            let script =
                $"""
$ErrorActionPreference = 'Stop'
Import-Module ServerManager
$result = Install-WindowsFeature -Name '{featureName}' -IncludeManagementTools:$false
[PSCustomObject]@{{
    Success = [bool]$result.Success
    RestartNeeded = [string]$result.RestartNeeded
    ExitCode = [string]$result.ExitCode
}} | ConvertTo-Json -Depth 5 -Compress
"""
            let! jsonResult = PowerShell.runJsonAsync logger script

            match jsonResult with
            | Failure(message, _) -> return Failure(message, true)
            | Success json ->
                let root = json.RootElement
                let success = JsonHelpers.getBoolOrDefault "Success" false root
                let restartNeeded = JsonHelpers.getStringOrDefault "RestartNeeded" String.Empty root
                let exitCode = JsonHelpers.getStringOrDefault "ExitCode" String.Empty root

                if success then
                    return Success(restartNeeded, exitCode)
                else
                    return Failure($"Install-WindowsFeature reported failure for {featureName}. RestartNeeded={restartNeeded}; ExitCode={exitCode}", true)
        }

    let verifyInstalled (featureName: string) (features: FeatureState array) =
        features
        |> Array.exists (fun feature -> feature.Name.Equals(featureName, StringComparison.OrdinalIgnoreCase) && feature.Installed)
