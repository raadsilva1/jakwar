namespace Jakwar

open System
open System.Threading
open System.Threading.Tasks

type WorkflowCallbacks =
    { OnUserStatus: string -> unit
      OnDiagnostic: string -> unit
      OnStepState: string -> string -> string -> unit
      OnEnvironment: EnvironmentInfo -> unit
      OnDevices: HardwareDevice array -> unit
      OnFinished: string -> unit }

type WorkflowContext =
    { Config: AppConfig
      Logger: Logger
      ResumeStore: ResumeStore
      Callbacks: WorkflowCallbacks }

module Workflow =
    let private summarizeProblems (devices: HardwareDevice array) =
        if devices.Length = 0 then
            "No device problems were detected."
        else
            devices
            |> Array.truncate 10
            |> Array.map (fun d -> $"- {d.Name} ({if d.ConfigManagerErrorCode = 0 then d.Status else $"Code {d.ConfigManagerErrorCode}"})")
            |> String.concat Environment.NewLine

    let private runRetriedAsync (ctx: WorkflowContext) (title: string) (work: int -> Task<AttemptResult<'T>>) =
        let retry = ctx.Config.Retry

        task {
            let mutable attempt = 1
            let mutable lastFailure = "Unknown failure."

            while attempt <= retry.MaxAttempts do
                ctx.Callbacks.OnUserStatus($"{title} (attempt {attempt} of {retry.MaxAttempts})")
                ctx.Logger.Info("retry.attempt", title, $"Attempt {attempt} of {retry.MaxAttempts}")

                let! result = work attempt

                match result with
                | Success value ->
                    return Success value
                | Failure(message, retryable) ->
                    lastFailure <- message
                    ctx.Callbacks.OnDiagnostic(message)
                    ctx.Logger.Warn("retry.failure", title, message)

                    if (not retryable) || attempt = retry.MaxAttempts then
                        return Failure(message, retryable)
                    else
                        ctx.Callbacks.OnUserStatus($"{title} did not complete yet. jakwar will retry safely.")
                        do! Task.Delay(TimeSpan.FromSeconds(float retry.DelaySeconds))
                        attempt <- attempt + 1

            return Failure(lastFailure, false)
        }

    let scanAsync (ctx: WorkflowContext) (cancellationToken: CancellationToken) =
        task {
            cancellationToken.ThrowIfCancellationRequested()
            ctx.Callbacks.OnStepState(WellKnown.StepOverview, "Running", "Collecting operating system details.")
            ctx.Callbacks.OnUserStatus("Checking the current server environment.")
            let! envResult = OsDetection.collectAsync ctx.Logger

            match envResult with
            | Failure(message, retryable) ->
                ctx.Callbacks.OnStepState(WellKnown.StepOverview, "Failed", message)
                return Failure(message, retryable)
            | Success environment ->
                let! rebootResult = RebootDetection.collectAsync ctx.Logger

                let environmentWithReboot =
                    match rebootResult with
                    | Success(pending, reasons) ->
                        { environment with
                            PendingReboot = pending
                            PendingRebootReasons = reasons }
                    | Failure(message, _) ->
                        ctx.Callbacks.OnDiagnostic($"Pending reboot detection failed: {message}")
                        environment

                ctx.Callbacks.OnEnvironment(environmentWithReboot)
                ctx.Callbacks.OnStepState(WellKnown.StepOverview, "Succeeded", environmentWithReboot.SupportReason)

                ctx.Callbacks.OnStepState(WellKnown.StepHardware, "Running", "Inspecting hardware and drivers.")
                let! hardwareResult = HardwareInventory.getAllAsync ctx.Logger

                match hardwareResult with
                | Failure(message, retryable) ->
                    ctx.Callbacks.OnStepState(WellKnown.StepHardware, "Failed", message)
                    return Failure(message, retryable)
                | Success devices ->
                    ctx.Callbacks.OnDevices(devices)
                    let summary =
                        if devices |> Array.exists (fun d -> d.IsProblem || d.NeedsDriver) then
                            "Hardware scan finished with devices that still need attention."
                        else
                            "Hardware scan finished without device-manager style problems."

                    ctx.Callbacks.OnStepState(WellKnown.StepHardware, "Succeeded", summary)
                    return Success(environmentWithReboot, devices)
        }

    let private configureRecommendedFeaturesAsync (ctx: WorkflowContext) (environment: EnvironmentInfo) (devices: HardwareDevice array) =
        task {
            ctx.Callbacks.OnStepState(WellKnown.StepFeatures, "Running", "Checking supported Windows Server features.")
            let! featureStateResult = FeatureManager.listAsync ctx.Logger

            match featureStateResult with
            | Failure(message, retryable) ->
                ctx.Callbacks.OnStepState(WellKnown.StepFeatures, "Failed", message)
                return Failure(message, retryable)
            | Success featureStates ->
                let recommended = FeatureManager.recommend ctx.Config environment devices featureStates

                if recommended.Length = 0 then
                    ctx.Callbacks.OnStepState(WellKnown.StepFeatures, "Skipped", "No supported recommended features were found for this server state.")
                    return Success featureStates
                else
                    let mutable latestStates = featureStates
                    let mutable errors = ResizeArray<string>()

                    for item in recommended do
                        let! installResult =
                            runRetriedAsync ctx $"Installing {item.FriendlyName}" (fun _ ->
                                task {
                                    let! result = FeatureManager.installAsync ctx.Logger item.Name
                                    return result
                                })

                        match installResult with
                        | Failure(message, _) ->
                            errors.Add($"Feature {item.Name}: {message}")
                        | Success _ ->
                            let! refreshResult = FeatureManager.listAsync ctx.Logger
                            match refreshResult with
                            | Success refreshed when FeatureManager.verifyInstalled item.Name refreshed ->
                                latestStates <- refreshed
                            | Success _ ->
                                errors.Add($"Feature {item.Name}: verification did not confirm the installed state.")
                            | Failure(message, _) ->
                                errors.Add($"Feature {item.Name}: refresh failed after installation. {message}")

                    if errors.Count = 0 then
                        ctx.Callbacks.OnStepState(WellKnown.StepFeatures, "Succeeded", "All recommended feature changes completed and were verified.")
                    else
                        ctx.Callbacks.OnStepState(WellKnown.StepFeatures, "Failed", String.Join(" | ", errors))

                    return Success latestStates
        }

    let private shouldConfigureService (devices: HardwareDevice array) (service: ServiceCatalogItem) =
        if service.Name.Equals("wlansvc", StringComparison.OrdinalIgnoreCase) then
            HardwareInventory.hasPotentialWifiHardware devices
        elif service.Name.Equals("Audiosrv", StringComparison.OrdinalIgnoreCase) || service.Name.Equals("AudioEndpointBuilder", StringComparison.OrdinalIgnoreCase) then
            HardwareInventory.hasPotentialAudioHardware devices
        else
            true

    let private configureRecommendedServicesAsync (ctx: WorkflowContext) (devices: HardwareDevice array) =
        task {
            ctx.Callbacks.OnStepState(WellKnown.StepServices, "Running", "Checking supported services for the recommended experience.")
            let enabledServices =
                ctx.Config.ServiceCatalog
                |> Array.filter (fun item -> item.EnabledByDefault && shouldConfigureService devices item)

            if enabledServices.Length = 0 then
                ctx.Callbacks.OnStepState(WellKnown.StepServices, "Skipped", "No service changes were needed for this hardware profile.")
                return Success()
            else
                let mutable errors = ResizeArray<string>()

                for item in enabledServices do
                    let! currentState = ServiceManager.getAsync ctx.Logger item.Name

                    match currentState with
                    | Failure(message, _) ->
                        errors.Add($"Service {item.Name}: {message}")
                    | Success service when not service.Exists ->
                        ctx.Callbacks.OnDiagnostic($"Service {item.Name} is not present on this server, so jakwar skipped it.")
                    | Success _ ->
                        let! configureResult =
                            runRetriedAsync ctx $"Configuring {item.FriendlyName}" (fun _ ->
                                task {
                                    let! result = ServiceManager.configureAsync ctx.Logger item.Name item.StartupType item.StartAfterConfig
                                    return result
                                })

                        match configureResult with
                        | Failure(message, _) ->
                            errors.Add($"Service {item.Name}: {message}")
                        | Success configured when not (ServiceManager.verify item.StartupType item.StartAfterConfig configured) ->
                            errors.Add($"Service {item.Name}: verification did not confirm the expected startup mode or running state.")
                        | Success _ -> ()

                if errors.Count = 0 then
                    ctx.Callbacks.OnStepState(WellKnown.StepServices, "Succeeded", "Service changes completed and were verified where the services exist.")
                else
                    ctx.Callbacks.OnStepState(WellKnown.StepServices, "Failed", String.Join(" | ", errors))

                return Success()
        }

    let private remediateDriversAsync (ctx: WorkflowContext) (environment: EnvironmentInfo) (initialDevices: HardwareDevice array) =
        task {
            ctx.Callbacks.OnStepState(WellKnown.StepDrivers, "Running", "Evaluating driver remediation paths.")
            let mutable currentDevices = initialDevices
            let mutable unresolved = HardwareInventory.getProblemDevices currentDevices
            let mutable notes = ResizeArray<string>()

            if unresolved.Length = 0 then
                ctx.Callbacks.OnStepState(WellKnown.StepDrivers, "Skipped", "No driver remediation was needed.")
                return Success currentDevices
            else
                match DriverManagement.findUsableStagedSource ctx.Config with
                | Some staged ->
                    let! stagedResult =
                        runRetriedAsync ctx "Installing staged driver packages" (fun _ ->
                            task { return! DriverManagement.installFromDirectoryAsync ctx.Logger staged.Path })

                    match stagedResult with
                    | Success detail ->
                        notes.Add($"Staged directory: {detail}")
                        let! rescanned = HardwareInventory.getAllAsync ctx.Logger
                        match rescanned with
                        | Success devices ->
                            currentDevices <- devices
                            unresolved <- HardwareInventory.getProblemDevices currentDevices
                            ctx.Callbacks.OnDevices(currentDevices)
                        | Failure(message, _) ->
                            notes.Add($"Hardware rescan after staged installation failed: {message}")
                    | Failure(message, _) ->
                        notes.Add($"Staged driver installation failed: {message}")
                | None ->
                    notes.Add("No usable staged driver directory with INF files was found.")

                if unresolved.Length > 0 && environment.HasInternet && DriverManagement.isWindowsUpdateEnabled ctx.Config then
                    let! wuSearch = DriverManagement.searchWindowsUpdateDriversAsync ctx.Logger

                    match wuSearch with
                    | Success updates when updates.Length = 0 ->
                        notes.Add("Windows Update did not report pending driver updates.")
                    | Success updates ->
                        notes.Add($"Windows Update reported {updates.Length} driver update(s).")

                        let! wuInstall =
                            runRetriedAsync ctx "Installing Windows Update driver updates" (fun _ ->
                                task { return! DriverManagement.installWindowsUpdateDriversAsync ctx.Logger })

                        match wuInstall with
                        | Success detail ->
                            notes.Add($"Windows Update install result: {detail}")
                            let! rescanned = HardwareInventory.getAllAsync ctx.Logger
                            match rescanned with
                            | Success devices ->
                                currentDevices <- devices
                                unresolved <- HardwareInventory.getProblemDevices currentDevices
                                ctx.Callbacks.OnDevices(currentDevices)
                            | Failure(message, _) ->
                                notes.Add($"Hardware rescan after Windows Update failed: {message}")
                        | Failure(message, _) ->
                            notes.Add($"Windows Update driver installation failed: {message}")
                    | Failure(message, _) ->
                        notes.Add($"Windows Update search failed: {message}")
                elif unresolved.Length > 0 && not environment.HasInternet then
                    notes.Add("Windows Update fallback was skipped because internet connectivity was not confirmed.")
                elif unresolved.Length > 0 && not (DriverManagement.isWindowsUpdateEnabled ctx.Config) then
                    notes.Add("Windows Update fallback is disabled in appsettings.json.")

                if unresolved.Length = 0 then
                    ctx.Callbacks.OnStepState(WellKnown.StepDrivers, "Succeeded", "Driver remediation completed and the remaining hardware scan is clean.")
                else
                    let summary = summarizeProblems unresolved
                    let details = String.Join(Environment.NewLine, notes)
                    ctx.Callbacks.OnStepState(WellKnown.StepDrivers, "Failed", $"Some devices still need attention.{Environment.NewLine}{summary}")
                    ctx.Callbacks.OnDiagnostic(details)

                return Success currentDevices
        }

    let runRecommendedAsync (ctx: WorkflowContext) (resumeFile: string option) (cancellationToken: CancellationToken) =
        task {
            let! scan = scanAsync ctx cancellationToken

            match scan with
            | Failure(message, _) -> return Blocked message
            | Success(environment, devices) ->
                ctx.Callbacks.OnStepState(WellKnown.StepReadiness, "Running", "Checking whether the server is ready for safe changes.")

                if not environment.Supported then
                    ctx.Callbacks.OnStepState(WellKnown.StepReadiness, "Blocked", environment.SupportReason)
                    return Blocked environment.SupportReason
                elif environment.PendingReboot then
                    let detail = "A restart is already pending. jakwar stops before mutable work to avoid stacking servicing and driver state."
                    ctx.Callbacks.OnStepState(WellKnown.StepReadiness, "Blocked", detail)
                    ctx.Callbacks.OnDiagnostic(String.Join("; ", environment.PendingRebootReasons))
                    return Blocked detail
                elif environment.SystemDriveFreeGb < 5L then
                    let detail = "The system drive has less than 5 GB free. jakwar stops here because servicing and driver staging are not safe with that amount of free space."
                    ctx.Callbacks.OnStepState(WellKnown.StepReadiness, "Blocked", detail)
                    return Blocked detail
                elif not environment.IsElevated then
                    let filePath =
                        match resumeFile with
                        | Some path -> path
                        | None ->
                            let newPath, _ = ctx.ResumeStore.Create(WellKnown.WorkflowRunRecommended, WellKnown.StepReadiness)
                            newPath

                    let relaunch = Elevation.relaunchElevated filePath

                    match relaunch with
                    | Success() ->
                        ctx.Callbacks.OnStepState(WellKnown.StepReadiness, "Succeeded", "Administrative relaunch requested.")
                        return RelaunchRequested filePath
                    | Failure(message, _) ->
                        ctx.Callbacks.OnStepState(WellKnown.StepReadiness, "Failed", message)
                        return Blocked message
                else
                    let installModeNote =
                        if environment.InstallationType.IndexOf("Core", StringComparison.OrdinalIgnoreCase) >= 0 then
                            "Server Core was detected. jakwar will continue with supported servicing and driver work only. It will not pretend it can add the full Desktop Experience later."
                        else
                            "The server installation type allows desktop-oriented servicing where the OS actually supports it."

                    ctx.Callbacks.OnDiagnostic(installModeNote)
                    ctx.Callbacks.OnStepState(WellKnown.StepReadiness, "Succeeded", "Readiness checks passed.")

                    let! _ = configureRecommendedFeaturesAsync ctx environment devices
                    let! _ = configureRecommendedServicesAsync ctx devices

                    let! refreshedHardware = HardwareInventory.getAllAsync ctx.Logger
                    let hardwareAfterConfig =
                        match refreshedHardware with
                        | Success refreshed ->
                            ctx.Callbacks.OnDevices(refreshed)
                            refreshed
                        | Failure(message, _) ->
                            ctx.Callbacks.OnDiagnostic($"Hardware refresh after feature and service configuration failed: {message}")
                            devices

                    let! remediated = remediateDriversAsync ctx environment hardwareAfterConfig
                    let finalDevices =
                        match remediated with
                        | Success value -> value
                        | Failure(message, _) ->
                            ctx.Callbacks.OnDiagnostic(message)
                            hardwareAfterConfig

                    let remainingProblems = HardwareInventory.getProblemDevices finalDevices

                    let summary =
                        if remainingProblems.Length = 0 then
                            "jakwar finished with no unresolved device-manager style problems detected. Review the feature and service notes to confirm that the resulting experience matches this server's role and edition."
                        else
                            $"jakwar finished, but {remainingProblems.Length} device(s) still need attention. See Diagnostics for the exact devices and the conservative steps that were attempted."

                    ctx.Callbacks.OnStepState(WellKnown.StepSummary, "Succeeded", summary)
                    ctx.Callbacks.OnFinished(summary)

                    match resumeFile with
                    | Some path -> ctx.ResumeStore.Delete(path)
                    | None -> ()

                    return Completed summary
        }
