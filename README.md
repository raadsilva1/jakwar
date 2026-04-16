# jakwar

jakwar is a conservative F# WinForms application for **Windows Server 2022** and **Windows Server 2025** that helps a server move toward a more desktop-oriented and hardware-usable state without pretending unsupported capabilities exist.

## What is implemented

This project is a **real multi-file application scaffold** with working code for:

- WinForms UI with a guided workflow, step list, diagnostics pane, and hardware table
- environment detection through PowerShell 5.1 `Get-ComputerInfo`
- pending-reboot detection through conservative servicing and update signals
- resumable elevation handoff using self-relaunch and a persisted resume-state file
- feature discovery and installation through `Get-WindowsFeature` and `Install-WindowsFeature`
- service inspection and configuration through `Win32_Service`
- hardware and driver inventory through `Win32_PnPEntity` and `Win32_PnPSignedDriver`
- staged driver installation through `pnputil /add-driver ... /install`
- optional Windows Update Agent driver fallback through `Microsoft.Update.Session`
- structured JSONL logs
- retry orchestration with safe bounded retries
- self-contained publish readiness for `win-x64`

## Important honesty boundaries

jakwar is intentionally conservative.

It **does not**:

- invent feature names
- invent vendor driver URLs
- assume a feature exists on every edition or install mode
- claim success based on process exit code alone
- try to convert Server Core into Desktop Experience after installation
- bypass signature checks or install unsigned drivers
- scrape arbitrary vendor websites

## Production model

The code is organized into:

- `Domain.fs` — typed models
- `Execution.fs` — process execution with timeout and capture
- `PowerShell.fs` — strict PowerShell execution and JSON marshaling
- `OsDetection.fs` — server identity and support checks
- `RebootDetection.fs` — pending restart checks
- `FeatureManager.fs` — feature enumeration, recommendation, install, verify
- `ServiceManager.fs` — service existence, startup mode, start/verify
- `Hardware.fs` — device and signed-driver inventory
- `DriverManagement.fs` — staged driver install and optional WUA fallback
- `Elevation.fs` — internal UAC relaunch flow
- `Workflow.fs` — orchestration, retries, resume semantics
- `MainForm.fs` — polished WinForms UI shell

## Build

Use a Windows machine with the .NET 8 SDK installed.

```powershell
cd .\src\jakwar
dotnet restore
dotnet build -c Release
```

## Self-contained publish

```powershell
cd .\src\jakwar
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

Published output will be under:

```text
src\jakwar\bin\Release\net8.0-windows\win-x64\publish
```

## Runtime behavior

### First run

Run `jakwar.exe` normally. The app can inspect the system without elevation. When you apply the recommended plan, it persists a resume-state file and relaunches itself with UAC elevation.

### Logs

Logs are written to:

```text
%ProgramData%\jakwar\logs
```

### Resume state

Resume files are written to:

```text
%ProgramData%\jakwar\state
```

### Staged driver packages

Place signed vendor INF packages under:

```text
%ProgramData%\jakwar\drivers
```

jakwar uses `pnputil` so Windows selects only applicable packages.

## Safe defaults in appsettings.json

The default config ships with:

- WLAN feature candidate: `Wireless-Networking`
- Media feature candidate: `Server-Media-Foundation`
- services: `wlansvc`, `AudioEndpointBuilder`, `Audiosrv`
- staged-driver source enabled
- Windows Update driver fallback disabled until you explicitly enable it

## Constraints you should keep in front of production rollout

1. **Server Core remains limited.** The app will continue with supported servicing, service, and driver work, but it will not pretend it can retrofit the full Desktop Experience later.
2. **Feature availability is edition and install-state dependent.** The app checks the live feature catalog before attempting installation.
3. **Windows Update driver fallback is environment dependent.** It can be blocked by policy, WSUS, internet reachability, or update-service configuration.
4. **“Generic Microsoft driver” is advisory.** jakwar logs it as a review signal, not proof that a vendor driver is mandatory.
5. **Pending-reboot detection is conservative.** If a restart is already pending, jakwar stops before mutable operations.

## Suggested next production steps

- add signed package bundles for your approved hardware fleet under `%ProgramData%\jakwar\drivers`
- expand `appsettings.json` with your exact approved feature catalog per edition
- validate on:
  - Server 2022 Standard with Desktop Experience
  - Server 2022 Datacenter with Desktop Experience
  - Server 2025 Standard with Desktop Experience
  - Server 2025 Datacenter with Desktop Experience
  - one Server Core machine from each release to confirm the blocked/limited paths
- add code-signing and MSI packaging if you want enterprise rollout
