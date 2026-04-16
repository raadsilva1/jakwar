namespace Jakwar

open System
open System.IO
open System.Text.Json

module AppConfigStore =
    let private options = JsonSerializerOptions(PropertyNameCaseInsensitive = true, WriteIndented = true)

    let private defaultJson =
        """
{
  "Retry": {
    "MaxAttempts": 3,
    "DelaySeconds": 3
  },
  "Paths": {
    "LogRoot": "%ProgramData%\\jakwar\\logs",
    "StateRoot": "%ProgramData%\\jakwar\\state",
    "DriverRoot": "%ProgramData%\\jakwar\\drivers"
  },
  "FeatureCatalog": [
    {
      "Name": "Wireless-Networking",
      "FriendlyName": "Wi-Fi support",
      "Reason": "Lets the server use wireless adapters when the WLAN feature is supported and hardware is present.",
      "Category": "Connectivity",
      "RequiresDesktopExperience": false,
      "OnlyWhenHardwareClasses": [ "NET" ],
      "EnabledByDefault": true
    },
    {
      "Name": "Server-Media-Foundation",
      "FriendlyName": "Media Foundation",
      "Reason": "Adds core media components that many audio and video scenarios depend on when the feature exists on the installed server.",
      "Category": "Multimedia",
      "RequiresDesktopExperience": false,
      "OnlyWhenHardwareClasses": [ "MEDIA", "DISPLAY" ],
      "EnabledByDefault": true
    }
  ],
  "ServiceCatalog": [
    {
      "Name": "wlansvc",
      "FriendlyName": "WLAN AutoConfig",
      "Reason": "Allows the server to discover and use Wi-Fi networks when the WLAN feature and compatible hardware are present.",
      "StartupType": "Manual",
      "StartAfterConfig": true,
      "EnabledByDefault": true
    },
    {
      "Name": "AudioEndpointBuilder",
      "FriendlyName": "Windows Audio Endpoint Builder",
      "Reason": "Required for Windows audio endpoint discovery when the service exists on the installed server.",
      "StartupType": "Automatic",
      "StartAfterConfig": true,
      "EnabledByDefault": true
    },
    {
      "Name": "Audiosrv",
      "FriendlyName": "Windows Audio",
      "Reason": "Allows the server to play sound when the service exists and usable audio hardware and drivers are available.",
      "StartupType": "Automatic",
      "StartAfterConfig": true,
      "EnabledByDefault": true
    }
  ],
  "DriverSources": [
    {
      "Kind": "StagedDirectory",
      "Path": "%ProgramData%\\jakwar\\drivers",
      "Enabled": true
    },
    {
      "Kind": "WindowsUpdate",
      "Path": "",
      "Enabled": false
    }
  ]
}
"""

    let private ensureConfigFile (configPath: string) =
        if not (File.Exists(configPath)) then
            Directory.CreateDirectory(Path.GetDirectoryName(configPath)) |> ignore
            File.WriteAllText(configPath, defaultJson)

    let private expandConfig (config: AppConfig) =
        let expandedPaths =
            { config.Paths with
                LogRoot = Environment.ExpandEnvironmentVariables(config.Paths.LogRoot)
                StateRoot = Environment.ExpandEnvironmentVariables(config.Paths.StateRoot)
                DriverRoot = Environment.ExpandEnvironmentVariables(config.Paths.DriverRoot) }

        let expandedDriverSources =
            config.DriverSources
            |> Array.map (fun source ->
                { source with
                    Path =
                        if String.IsNullOrWhiteSpace(source.Path) then
                            source.Path
                        else
                            Environment.ExpandEnvironmentVariables(source.Path) })

        Directory.CreateDirectory(expandedPaths.LogRoot) |> ignore
        Directory.CreateDirectory(expandedPaths.StateRoot) |> ignore
        Directory.CreateDirectory(expandedPaths.DriverRoot) |> ignore

        { config with
            Paths = expandedPaths
            DriverSources = expandedDriverSources }

    let loadOrCreate (configPath: string) =
        ensureConfigFile configPath
        let text = File.ReadAllText(configPath)
        let config = JsonSerializer.Deserialize<AppConfig>(text, options)
        expandConfig config
