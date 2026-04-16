namespace Jakwar

module RebootDetection =
    let collectAsync (logger: Logger) =
        task {
            let script =
                """
$ErrorActionPreference = 'Stop'
$reasons = New-Object System.Collections.Generic.List[string]

if (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending') {
    $reasons.Add('Component Based Servicing')
}

if (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired') {
    $reasons.Add('Windows Update')
}

$pendingRename = $null
try {
    $pendingRename = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' -Name 'PendingFileRenameOperations' -ErrorAction SilentlyContinue).PendingFileRenameOperations
} catch {
    $pendingRename = $null
}

if ($null -ne $pendingRename -and $pendingRename.Count -gt 0) {
    $reasons.Add('Pending file rename operations')
}

[PSCustomObject]@{
    Pending = [bool]($reasons.Count -gt 0)
    Reasons = @($reasons.ToArray())
} | ConvertTo-Json -Depth 5 -Compress
"""
            let! jsonResult = PowerShell.runJsonAsync logger script

            match jsonResult with
            | Failure(message, _) -> return Failure(message, false)
            | Success json ->
                let root = json.RootElement
                let pending = JsonHelpers.getBoolOrDefault "Pending" false root
                let reasons = JsonHelpers.getStringArrayOrEmpty "Reasons" root
                return Success(pending, reasons)
        }
