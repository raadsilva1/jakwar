# jakwar architecture and operational notes

## 1. High-level architecture

jakwar is intentionally split into four bands:

- **UI band** — `MainForm.fs`
- **workflow/orchestration band** — `Workflow.fs`
- **platform integration band** — `OsDetection.fs`, `RebootDetection.fs`, `FeatureManager.fs`, `ServiceManager.fs`, `Hardware.fs`, `DriverManagement.fs`, `Elevation.fs`
- **foundation band** — `Domain.fs`, `Execution.fs`, `PowerShell.fs`, `StateStore.fs`, `Logging.fs`, `Config.fs`, `Json.fs`

## 2. Workflow/state model

### Scan workflow

1. Collect environment identity
2. Check pending reboot state
3. Collect hardware and driver inventory
4. Show results without changing the server

### Recommended workflow

1. Scan the environment again
2. Block if OS is unsupported
3. Block if a reboot is already pending
4. Block if free space is too low
5. Relaunch elevated if needed
6. Re-check supported server features
7. Install only supported recommended features
8. Configure only relevant services that actually exist
9. Re-scan hardware
10. Attempt staged driver remediation
11. Optionally attempt Windows Update driver remediation
12. Re-scan hardware
13. Produce final summary

## 3. Retry and fallback model

### Retries

Mutable operations use bounded retries:

- default attempts: 3 total
- default delay: 3 seconds
- state is re-queried after each major mutable area

### Fallback order

Driver remediation fallback order:

1. signed local INF packages staged under `%ProgramData%\jakwar\drivers`
2. Windows Update Agent driver search/install, if enabled in config and internet is confirmed
3. safe unresolved report

## 4. Verification model

jakwar never trusts exit code alone.

### Feature verification

After `Install-WindowsFeature`, jakwar refreshes `Get-WindowsFeature` and checks the feature's installed state.

### Service verification

After `Set-Service` and optional `Start-Service`, jakwar queries `Win32_Service` and verifies:

- service exists
- startup mode matches
- running state matches when start-after-config is expected

### Driver verification

After staged or Windows Update driver operations, jakwar re-runs the hardware inventory and checks whether device-manager style problem indicators remain.

## 5. Driver strategy

### Discovery

Discovery is based on:

- `Win32_PnPEntity`
- `Win32_PnPSignedDriver`

### Priority

The project treats the following as higher priority for usability:

- display
- audio/media
- networking
- Bluetooth
- storage devices that report driver problems

### Conservative behavior

The code does **not** scrape vendor sites.
The code does **not** infer vendor downloads from hardware IDs.
The code does **not** install unsigned packages.

## 6. Elevation strategy

The UI can start unelevated for discovery.
The first mutable workflow persists a resume-state file and relaunches itself with:

- the current executable path
- `Verb = "runas"`
- `--resume-state <file>`

The elevated process resumes the recommended workflow automatically.

## 7. Logging and diagnostics model

### User-facing surface

- friendly progress messages in Summary
- per-step states in the workflow list
- hardware grid for current inventory

### Technical surface

- Diagnostics tab
- JSONL log file under `%ProgramData%\jakwar\logs`

## 8. Risks and mitigations

### Risk: server role conflict

A desktop-oriented change may be inappropriate for a locked-down server role.

**Mitigation:** keep the feature and service catalog config-driven and validate on role-specific golden images.

### Risk: staged driver package quality

A bad vendor package can still be bad even when signed.

**Mitigation:** stage only approved fleet-specific packages and validate on a representative matrix first.

### Risk: Windows Update policy differences

Driver updates may be unavailable due to WSUS or policy.

**Mitigation:** keep staged packages as the primary enterprise path and use WUA fallback only when desired.

### Risk: Server Core expectations

Server Core remains limited and cannot be honestly treated like full Desktop Experience after installation.

**Mitigation:** the workflow reports this explicitly and limits itself to supported changes.

## 9. Unsupported or intentionally deferred cases

- consumer-only shell assumptions
- arbitrary vendor web downloads
- MSI-based driver package reverse engineering
- forced security weakening
- destructive role removal
- undocumented registry “tweaks” for desktopization
- claiming Desktop Experience retrofits on modern Server Core installs

## 10. Recommended production hardening before broad rollout

- code-sign the executable
- add MSI or enterprise deployment packaging
- maintain a per-fleet driver bundle
- expand the feature catalog per edition and per role
- add a role-awareness layer if the server may be AD, Hyper-V, cluster, or other sensitive workloads
