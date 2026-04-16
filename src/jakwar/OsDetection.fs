namespace Jakwar

open System
open System.IO
open System.Security.Principal

module Security =
    let isElevated () =
        use identity = WindowsIdentity.GetCurrent()
        let principal = WindowsPrincipal(identity)
        principal.IsInRole(WindowsBuiltInRole.Administrator)

module OsDetection =
    let private systemDriveFreeGb () =
        let systemRoot = Path.GetPathRoot(Environment.SystemDirectory)
        let drive = DriveInfo(systemRoot)
        drive.AvailableFreeSpace / 1024L / 1024L / 1024L

    let private normalizeInstallType (value: string) =
        if String.IsNullOrWhiteSpace(value) then
            "Unknown"
        elif value.IndexOf("core", StringComparison.OrdinalIgnoreCase) >= 0 then
            "Server Core"
        else
            value.Trim()

    let private isSupportedServer (productName: string) =
        let text = if isNull productName then String.Empty else productName
        text.IndexOf("Windows Server 2022", StringComparison.OrdinalIgnoreCase) >= 0
        || text.IndexOf("Windows Server 2025", StringComparison.OrdinalIgnoreCase) >= 0

    let collectAsync (logger: Logger) =
        task {
            let script =
                """
$ErrorActionPreference = 'Stop'
$info = Get-ComputerInfo -Property CsName,WindowsProductName,WindowsEditionId,WindowsVersion,OsBuildNumber,WindowsInstallationType
$internet = $false
try {
    $internet = [bool](Test-NetConnection -ComputerName 'www.microsoft.com' -CommonTCPPort HTTPS -InformationLevel Quiet)
} catch {
    $internet = $false
}
[PSCustomObject]@{
    MachineName      = [string]$info.CsName
    ProductName      = [string]$info.WindowsProductName
    EditionId        = [string]$info.WindowsEditionId
    Version          = [string]$info.WindowsVersion
    BuildNumber      = [string]$info.OsBuildNumber
    InstallationType = [string]$info.WindowsInstallationType
    HasInternet      = [bool]$internet
} | ConvertTo-Json -Depth 5 -Compress
"""
            let! jsonResult = PowerShell.runJsonAsync logger script

            match jsonResult with
            | Failure(message, retryable) -> return Failure(message, retryable)
            | Success json ->
                let root = json.RootElement
                let product = JsonHelpers.getStringOrDefault "ProductName" String.Empty root
                let supported = isSupportedServer product

                let supportReason =
                    if supported then
                        "Supported target detected."
                    else
                        "jakwar only supports Windows Server 2022 and Windows Server 2025."

                let info =
                    { MachineName = JsonHelpers.getStringOrDefault "MachineName" Environment.MachineName root
                      ProductName = product
                      EditionId = JsonHelpers.getStringOrDefault "EditionId" String.Empty root
                      Version = JsonHelpers.getStringOrDefault "Version" String.Empty root
                      BuildNumber = JsonHelpers.getStringOrDefault "BuildNumber" String.Empty root
                      InstallationType = normalizeInstallType (JsonHelpers.getStringOrDefault "InstallationType" "Unknown" root)
                      HasInternet = JsonHelpers.getBoolOrDefault "HasInternet" false root
                      IsElevated = Security.isElevated ()
                      Supported = supported
                      SupportReason = supportReason
                      PendingReboot = false
                      PendingRebootReasons = [||]
                      SystemDriveFreeGb = systemDriveFreeGb () }

                return Success info
        }
