namespace Jakwar

open System

module HardwareInventory =
    let private classifyDevice (device: HardwareDevice) =
        let isProblem =
            device.ConfigManagerErrorCode <> 0
            || (not (String.IsNullOrWhiteSpace(device.Status)) && not (device.Status.Equals("OK", StringComparison.OrdinalIgnoreCase)))

        let needsDriver =
            device.ConfigManagerErrorCode = 28
            || (isProblem && String.IsNullOrWhiteSpace(device.DriverInfName))

        let hasGenericDriverHint =
            (not (String.IsNullOrWhiteSpace(device.DriverProviderName)))
            && device.DriverProviderName.Equals("Microsoft", StringComparison.OrdinalIgnoreCase)
            && (not (String.IsNullOrWhiteSpace(device.PnpClass)))
            && [| "DISPLAY"; "MEDIA"; "NET"; "BLUETOOTH" |]
               |> Array.exists (fun cls -> device.PnpClass.Equals(cls, StringComparison.OrdinalIgnoreCase))

        { device with
            IsProblem = isProblem
            NeedsDriver = needsDriver
            HasGenericDriverHint = hasGenericDriverHint }

    let getAllAsync (logger: Logger) =
        task {
            let script =
                """
$ErrorActionPreference = 'Stop'
$driverMap = @{}
Get-CimInstance Win32_PnPSignedDriver | ForEach-Object {
    if ($null -ne $_.DeviceID -and -not $driverMap.ContainsKey($_.DeviceID)) {
        $driverMap[$_.DeviceID] = $_
    }
}

Get-CimInstance Win32_PnPEntity | ForEach-Object {
    $drv = $null
    if ($null -ne $_.PNPDeviceID -and $driverMap.ContainsKey($_.PNPDeviceID)) {
        $drv = $driverMap[$_.PNPDeviceID]
    }

    [PSCustomObject]@{
        DeviceId            = [string]$_.PNPDeviceID
        Name                = [string]$_.Name
        PnpClass            = [string]$_.PNPClass
        Manufacturer        = [string]$_.Manufacturer
        Status              = [string]$_.Status
        ConfigManagerErrorCode = if ($null -eq $_.ConfigManagerErrorCode) { 0 } else { [int]$_.ConfigManagerErrorCode }
        HardwareIds         = @($_.HardwareID)
        Service             = [string]$_.Service
        DriverProviderName  = if ($null -ne $drv) { [string]$drv.DriverProviderName } else { '' }
        DriverVersion       = if ($null -ne $drv) { [string]$drv.DriverVersion } else { '' }
        DriverInfName       = if ($null -ne $drv) { [string]$drv.InfName } else { '' }
        DriverDate          = if ($null -ne $drv -and $null -ne $drv.DriverDate) { ([DateTime]$drv.DriverDate).ToString('o') } else { '' }
    }
} | ConvertTo-Json -Depth 6 -Compress
"""
            let! jsonResult = PowerShell.runJsonAsync logger script

            match jsonResult with
            | Failure(message, _) -> return Failure(message, false)
            | Success json ->
                let devices =
                    JsonHelpers.asArray json.RootElement
                    |> Array.map (fun item ->
                        { DeviceId = JsonHelpers.getStringOrDefault "DeviceId" String.Empty item
                          Name = JsonHelpers.getStringOrDefault "Name" String.Empty item
                          PnpClass = JsonHelpers.getStringOrDefault "PnpClass" String.Empty item
                          Manufacturer = JsonHelpers.getStringOrDefault "Manufacturer" String.Empty item
                          Status = JsonHelpers.getStringOrDefault "Status" String.Empty item
                          ConfigManagerErrorCode = JsonHelpers.getIntOrDefault "ConfigManagerErrorCode" 0 item
                          HardwareIds = JsonHelpers.getStringArrayOrEmpty "HardwareIds" item
                          Service = JsonHelpers.getStringOrDefault "Service" String.Empty item
                          DriverProviderName = JsonHelpers.getStringOrDefault "DriverProviderName" String.Empty item
                          DriverVersion = JsonHelpers.getStringOrDefault "DriverVersion" String.Empty item
                          DriverInfName = JsonHelpers.getStringOrDefault "DriverInfName" String.Empty item
                          DriverDate = JsonHelpers.getStringOrDefault "DriverDate" String.Empty item
                          IsProblem = false
                          NeedsDriver = false
                          HasGenericDriverHint = false }
                        |> classifyDevice)

                return Success devices
        }

    let getProblemDevices (devices: HardwareDevice array) =
        devices |> Array.filter (fun device -> device.IsProblem || device.NeedsDriver)

    let hasPotentialWifiHardware (devices: HardwareDevice array) =
        devices
        |> Array.exists (fun device ->
            let haystack = $"{device.Name} {device.Manufacturer} {device.PnpClass}".ToUpperInvariant()
            haystack.Contains("WIRELESS")
            || haystack.Contains("WI-FI")
            || haystack.Contains("WIFI")
            || haystack.Contains("802.11"))

    let hasPotentialAudioHardware (devices: HardwareDevice array) =
        devices
        |> Array.exists (fun device ->
            device.PnpClass.Equals("MEDIA", StringComparison.OrdinalIgnoreCase)
            || device.Name.IndexOf("audio", StringComparison.OrdinalIgnoreCase) >= 0
            || device.Name.IndexOf("sound", StringComparison.OrdinalIgnoreCase) >= 0)
