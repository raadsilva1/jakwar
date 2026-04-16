namespace Jakwar

open System

[<CLIMutable>]
type RetryPolicy =
    { MaxAttempts: int
      DelaySeconds: int }

[<CLIMutable>]
type AppPaths =
    { LogRoot: string
      StateRoot: string
      DriverRoot: string }

[<CLIMutable>]
type FeatureCatalogItem =
    { Name: string
      FriendlyName: string
      Reason: string
      Category: string
      RequiresDesktopExperience: bool
      OnlyWhenHardwareClasses: string array
      EnabledByDefault: bool }

[<CLIMutable>]
type ServiceCatalogItem =
    { Name: string
      FriendlyName: string
      Reason: string
      StartupType: string
      StartAfterConfig: bool
      EnabledByDefault: bool }

[<CLIMutable>]
type DriverSourceConfig =
    { Kind: string
      Path: string
      Enabled: bool }

[<CLIMutable>]
type AppConfig =
    { Retry: RetryPolicy
      Paths: AppPaths
      FeatureCatalog: FeatureCatalogItem array
      ServiceCatalog: ServiceCatalogItem array
      DriverSources: DriverSourceConfig array }

[<CLIMutable>]
type EnvironmentInfo =
    { MachineName: string
      ProductName: string
      EditionId: string
      Version: string
      BuildNumber: string
      InstallationType: string
      HasInternet: bool
      IsElevated: bool
      Supported: bool
      SupportReason: string
      PendingReboot: bool
      PendingRebootReasons: string array
      SystemDriveFreeGb: int64 }

[<CLIMutable>]
type FeatureState =
    { Name: string
      DisplayName: string
      InstallState: string
      Installed: bool }

[<CLIMutable>]
type ServiceState =
    { Name: string
      DisplayName: string
      State: string
      StartMode: string
      Exists: bool }

[<CLIMutable>]
type HardwareDevice =
    { DeviceId: string
      Name: string
      PnpClass: string
      Manufacturer: string
      Status: string
      ConfigManagerErrorCode: int
      HardwareIds: string array
      Service: string
      DriverProviderName: string
      DriverVersion: string
      DriverInfName: string
      DriverDate: string
      IsProblem: bool
      NeedsDriver: bool
      HasGenericDriverHint: bool }

[<CLIMutable>]
type DriverUpdateInfo =
    { Title: string
      UpdateId: string }

[<CLIMutable>]
type ProcessSpec =
    { FileName: string
      Arguments: string array
      WorkingDirectory: string
      Timeout: TimeSpan }

[<CLIMutable>]
type ProcessResult =
    { CommandLine: string
      ExitCode: int
      StandardOutput: string
      StandardError: string
      TimedOut: bool
      StartedUtc: DateTimeOffset
      EndedUtc: DateTimeOffset }

[<CLIMutable>]
type ResumeState =
    { SessionId: string
      RequestedAction: string
      LastStepId: string
      CreatedUtc: string
      UpdatedUtc: string }

type AttemptResult<'T> =
    | Success of 'T
    | Failure of message: string * retryable: bool

type WorkflowOutcome =
    | Completed of finalSummary: string
    | RelaunchRequested of resumeFile: string
    | Blocked of reason: string

module WellKnown =
    [<Literal>]
    let WorkflowScan = "Scan"

    [<Literal>]
    let WorkflowRunRecommended = "RunRecommendedPlan"

    [<Literal>]
    let StepOverview = "overview"

    [<Literal>]
    let StepReadiness = "readiness"

    [<Literal>]
    let StepFeatures = "features"

    [<Literal>]
    let StepServices = "services"

    [<Literal>]
    let StepHardware = "hardware"

    [<Literal>]
    let StepDrivers = "drivers"

    [<Literal>]
    let StepSummary = "summary"
