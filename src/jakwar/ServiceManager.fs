namespace Jakwar

open System

module ServiceManager =
    let getAsync (logger: Logger) (serviceName: string) =
        task {
            let script =
                $"""
$ErrorActionPreference = 'Stop'
$svc = Get-CimInstance Win32_Service -Filter "Name = '{serviceName}'" -ErrorAction SilentlyContinue
if ($null -eq $svc) {{
    [PSCustomObject]@{{ Exists = $false; Name = '{serviceName}'; DisplayName = ''; State = ''; StartMode = '' }}
}} else {{
    [PSCustomObject]@{{
        Exists = $true
        Name = [string]$svc.Name
        DisplayName = [string]$svc.DisplayName
        State = [string]$svc.State
        StartMode = [string]$svc.StartMode
    }}
}} | ConvertTo-Json -Depth 4 -Compress
"""
            let! jsonResult = PowerShell.runJsonAsync logger script

            match jsonResult with
            | Failure(message, _) -> return Failure(message, false)
            | Success json ->
                let root = json.RootElement
                let state =
                    { Name = JsonHelpers.getStringOrDefault "Name" serviceName root
                      DisplayName = JsonHelpers.getStringOrDefault "DisplayName" String.Empty root
                      State = JsonHelpers.getStringOrDefault "State" String.Empty root
                      StartMode = JsonHelpers.getStringOrDefault "StartMode" String.Empty root
                      Exists = JsonHelpers.getBoolOrDefault "Exists" false root }

                return Success state
        }

    let configureAsync (logger: Logger) (serviceName: string) (startupType: string) (startAfter: bool) =
        task {
            let startBlock =
                if startAfter then
                    $"Start-Service -Name '{serviceName}' -ErrorAction SilentlyContinue"
                else
                    ""

            let script =
                $"""
$ErrorActionPreference = 'Stop'
Set-Service -Name '{serviceName}' -StartupType {startupType}
{startBlock}
$svc = Get-CimInstance Win32_Service -Filter "Name = '{serviceName}'" -ErrorAction Stop
[PSCustomObject]@{{
    Exists = $true
    Name = [string]$svc.Name
    DisplayName = [string]$svc.DisplayName
    State = [string]$svc.State
    StartMode = [string]$svc.StartMode
}} | ConvertTo-Json -Depth 4 -Compress
"""
            let! jsonResult = PowerShell.runJsonAsync logger script

            match jsonResult with
            | Failure(message, _) -> return Failure(message, true)
            | Success json ->
                let root = json.RootElement
                let state =
                    { Name = JsonHelpers.getStringOrDefault "Name" serviceName root
                      DisplayName = JsonHelpers.getStringOrDefault "DisplayName" String.Empty root
                      State = JsonHelpers.getStringOrDefault "State" String.Empty root
                      StartMode = JsonHelpers.getStringOrDefault "StartMode" String.Empty root
                      Exists = JsonHelpers.getBoolOrDefault "Exists" false root }

                return Success state
        }

    let verify (expectedStartupType: string) (expectedStarted: bool) (service: ServiceState) =
        let startModeMatches =
            service.StartMode.Equals(expectedStartupType, StringComparison.OrdinalIgnoreCase)

        let stateMatches =
            if expectedStarted then
                service.State.Equals("Running", StringComparison.OrdinalIgnoreCase)
            else
                true

        service.Exists && startModeMatches && stateMatches
