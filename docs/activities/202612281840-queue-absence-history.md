# Activity: why an extension did not ring (2026-12-28)

- Behavior and sources: `docs/monitoring-ownership.md`, section "Why an extension did not ring".
- New: `QueueAbsence.cs`, `ExtensionNames.cs`, `QueueBoardAccess.Absences`, `EndpointQueueAbsences.razor`,
  the Queues tab in the extension details, the optional call time and extension names in call diagnostics.
- No change in the controller or the database: the events exist since `sufficit-ari` 0.21.22.
- Validation with the preview fixture and pinned siblings: 53 .NET tests and 31 browser and HTTP checks,
  including the new `tests/queue-absence.browser.cjs` (desktop and 360 px).
- Pending: publication on eveo-apps and a check with real data in an authenticated session.
