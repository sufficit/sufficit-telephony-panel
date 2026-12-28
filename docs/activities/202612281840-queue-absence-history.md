# Activity: why an extension did not ring (2026-12-28)

- Behavior and sources: `docs/monitoring-ownership.md`, section "Why an extension did not ring".
- New: `QueueAbsence.cs`, `ExtensionNames.cs`, `QueueBoardAccess.Absences`, `EndpointQueueAbsences.razor`,
  the Queues tab in the extension details, the optional call time and extension names in call diagnostics.
- No change in the controller or the database: the events exist since `sufficit-ari` 0.21.22.
- Validation with the preview fixture and pinned siblings: 53 .NET tests and 31 browser and HTTP checks,
  including the new `tests/queue-absence.browser.cjs` (desktop and 360 px).
- Published on eveo-apps as `queue-absence-20261228-f6e11e7` (18:47), after CI passed; previous release
  `hosting-20261228-591a280`. It also carries `4426ace` (collector stream), already on main. All files
  matched by SHA-256, `appsettings.json` unchanged, health and board 200, anonymous API 401.
- The history route of eveo-alpha-voip was read on the host with the panel's own read-only key.
- Pending: open the Queues tab in an authenticated session.
