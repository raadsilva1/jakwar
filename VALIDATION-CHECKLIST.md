# validation checklist

Use this checklist on **Windows Server 2022** and **Windows Server 2025**.

## Preflight

- [ ] Fresh snapshot or VM checkpoint exists
- [ ] Tested edition recorded (Standard or Datacenter)
- [ ] Install type recorded (Desktop Experience or Server Core)
- [ ] Internet connectivity state recorded
- [ ] Windows Update policy state recorded
- [ ] `%ProgramData%\jakwar\drivers` contents recorded

## Discovery validation

- [ ] App starts normally without elevation
- [ ] Product name is detected correctly
- [ ] Edition is detected correctly
- [ ] Installation type is detected correctly
- [ ] Free-space reading is sensible
- [ ] Pending reboot state is reported correctly
- [ ] Hardware list loads
- [ ] Devices with known missing drivers are shown as needing attention

## Elevation validation

- [ ] Applying the recommended plan triggers UAC when not already elevated
- [ ] Elevated relaunch resumes the workflow automatically
- [ ] Resume-state file is removed after successful completion

## Feature validation

- [ ] Unsupported features are skipped cleanly
- [ ] `Wireless-Networking` only installs when available and not already installed
- [ ] `Server-Media-Foundation` only installs when available and not already installed
- [ ] Post-install verification reflects the real feature state
- [ ] Pending reboot created by feature servicing is reported honestly in later runs

## Service validation

- [ ] `wlansvc` is only touched when present and relevant
- [ ] `AudioEndpointBuilder` is only touched when present and relevant
- [ ] `Audiosrv` is only touched when present and relevant
- [ ] Startup mode verification matches actual service state

## Hardware and driver validation

- [ ] Inventory refresh after servicing still works
- [ ] Staged INF packages install through `pnputil`
- [ ] Post-install rescan removes Code 28 when the package is correct
- [ ] Unresolved devices remain unresolved honestly when no valid source exists
- [ ] Generic Microsoft driver hints are advisory only and do not block completion

## Windows Update driver fallback

- [ ] Disabled by default in config
- [ ] When enabled, driver search works in an environment that allows it
- [ ] When policy blocks it, the app reports that honestly
- [ ] Post-install verification still depends on rescan, not WUA success code alone

## Final summary validation

- [ ] Summary clearly lists what changed
- [ ] Summary clearly lists what remains unresolved
- [ ] Summary clearly states if reboot is pending or recommended
- [ ] Diagnostics tab contains enough detail for support staff
- [ ] JSONL log contains structured entries for the run
