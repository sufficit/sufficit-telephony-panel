# Engineering review

**Reviewed:** 2026-12-27, `main` at `013fb56`, version 0.35.0.
**Implemented:** 2026-12-27, in the working tree on top of that commit. Not deployed.

A review of architecture, code organization and engineering practice, followed by the
implementation of most of its findings. This document records what was checked, what
is solid and must be preserved, what changed, and what is still open.

It is about **how the project is built**. What remains to validate in the product
(queues, audio, Whisper, load) stays in
[Known gaps and ordered next work](system-overview.md#known-gaps-and-ordered-next-work).

## Status

| # | Finding | Status |
| --- | --- | --- |
| 1 | [No continuous integration](#1-no-continuous-integration) | Done, first run pending |
| 2 | [Package with a high-severity advisory](#2-package-with-a-high-severity-advisory) | Done |
| 3 | [The build depends on sibling checkouts](#3-the-build-depends-on-sibling-checkouts) | Pinned; packages still open |
| 4 | [`Program.cs` held everything](#4-programcs-held-everything) | Done |
| 5 | [`LiveOperations` is too large](#5-liveoperations-is-too-large) | Done |
| 6 | [Home-made test runner](#6-home-made-test-runner) | Done |
| 7 | [Service addresses in code](#7-service-addresses-in-code) | Done |
| 8 | [No enforced style](#8-no-enforced-style) | Configured; reformat open |
| 9 | [Duplicated supervision flow](#9-duplicated-supervision-flow) | Done |
| 10 | [Portuguese text in exceptions](#10-portuguese-text-in-exceptions) | Done |
| 11 | [Smaller items](#11-smaller-items) | Done, one check pending |

## Verification

| Check | Before | After |
| --- | --- | --- |
| Unit checks | 1957 assertions, one process, stops at first failure | 63 xUnit facts, all pass |
| Browser and HTTP checks | 29 files, run by hand one at a time | 32 files, one command, all pass |
| Build warnings | `NU1903` (high) | none |
| Siblings | whatever is checked out | `siblings.lock.json`, verified |

```sh
dotnet test tests/Panel.Tests.csproj
bash tests/run-browser.sh
python3 tools/siblings.py check
```

Not verified here: the GitHub workflow has not run (nothing was pushed), and the
support chat was not exercised under the new Content-Security-Policy because the
Development fixture has no chat credentials. See [What needs a decision or a check](#what-needs-a-decision-or-a-check).

## The project in brief

- Blazor Server on .NET 10, about 20,000 lines.
- Page routes: `/`, `/board`, `/queues`, `/infrastructure`, `/migration`.
- No database of its own. State lives in JSON files (`board-rules.json`,
  `known-resources.json`, encrypted sessions) and in memory.
- Upstream: Identity (OIDC and permissions), the Endpoints API, metrics
  (VictoriaMetrics) and telemetry over gRPC on a Unix socket, with SignalR as legacy.

| Folder | Content |
| --- | --- |
| `src/Hosting` | Service registration, authentication, endpoints, headers, rate limits |
| `src/Operations` | Projections, policies, upstream access, file stores |
| `src/Pages` | Razor pages and components |
| `src/Security` | Sessions, impersonation, display pairing, support chat |
| `src/Monitoring` | PBX node metrics |
| `tests` | `*Checks` classes run by xUnit, browser checks, HTTP checks |
| `tools` | Board rule import, sibling pinning |
| `deploy` | systemd unit, nginx, release and provisioning scripts |

## Strengths to preserve

- **Authorization is re-checked at every step.** `OperationsAccess` reads the current
  permissions before and after each upstream call, and re-reads the customer's
  catalogue before any supervision action. A selection made on screen is never
  authority.
- **It fails closed.** Identity down, a malformed answer, a duplicated series or a
  stale sample deny access or hide the value. A missing value never becomes zero.
- **Careful sessions.** `__Host-` cookie, tokens only on the server, PKCE, antiforgery
  on sign-out and on leaving impersonation, validated `returnUrl`, and a timeout and
  size ceiling on every `HttpClient`.
- **Correct file writes.** `BoardRuleStore` writes a private temporary file, forces it
  to disk, renames it and uses a revision to detect a concurrent edit.
- **Logic is separate from the screen.** Projections, grouping and policies are plain
  classes in `src/Operations`, which is what makes them testable without a browser.
- **User-safe errors.** `PanelDiagnostics` shows a curated message and a reference,
  and logs the category, never the exception text.
- **Releases roll back by themselves.** `deploy/release-panel.py` switches the link,
  probes `/health` and returns to the previous release when the probe fails.
- **One canonical document.** `docs/system-overview.md` wins over dated reports, and
  code comments explain why, often with the date of the incident.

## Findings

### 1. No continuous integration

**Was.** `.github/` held only agent instructions. The browser checks had no
`package.json`, no pinned Playwright and no command to run them all.

**Now.**
- `.github/workflows/ci.yml` runs on a GitHub-hosted runner, like the other public
  repositories (the self-hosted `linux-general` runners are not offered to public
  repositories), with the siblings checked out side by side. It verifies the sibling lock, builds
  the solution in Release, runs the unit checks, the deployment script checks and the
  browser checks.
- `tests/run-browser.sh` builds the panel, starts it in Development on port 5169 with
  all writable state in a temporary directory, runs every `*.browser.cjs` and
  `*.http.py`, prints one line per file and stops the panel. A name fragment as the
  first argument runs a subset.
- `tests/package.json` and `package-lock.json` pin Playwright 1.66.1.

The workflow runs on push to `main` and on manual dispatch only. The repository is
public and the runner can read private siblings, so pull requests from forks must
never start it.

### 2. Package with a high-severity advisory

**Was.** `Microsoft.Bcl.Cryptography` 10.0.2
([GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)) arrived
through `Microsoft.IdentityModel.Tokens` 8.19.2, which the OpenID Connect package
still references in its latest 10.0 service release.

**Now.** OpenID Connect and SignalR client are on 10.0.16 and
`Microsoft.Bcl.Cryptography` is referenced directly at 10.0.16. Remove the direct
reference once the IdentityModel packages stop pinning the old version.
`Directory.Build.props` turns `NU1901`–`NU1904` into build errors, for direct and
transitive packages, so the next advisory stops the build.

### 3. The build depends on sibling checkouts

**Was.** Five siblings are compiled into the release by relative path
(`sufficit-blazor-ui`, `sufficit-ami-events`, `sufficit-identity-client`,
`sufficit-telephony-panel-core`, and three linked files from `sufficit-base`). The
test project also compiles files from `sufficit-endpoints` and `sufficit-standard`.
Nothing recorded which commits a release was built with. During this work two of the
siblings moved to new commits on the build machine while the panel was untouched.

**Now.** `siblings.lock.json` records the commit of each sibling.
`tools/siblings.py check` fails unless every sibling is at its pinned commit with no
change to tracked files; `update` rewrites the lock after testing against new
commits; `list` feeds the CI checkouts. Run `check` before every release build.

**Still open.** Consuming the siblings as versioned packages would remove the
relative paths. It needs a feed and a publishing step in each sibling, so it was left
out. The linked `sufficit-base` files are contract copies and should come from that
package when it happens.

### 4. `Program.cs` held everything

**Was.** 448 lines: service registration, OIDC, headers, automatic sign-in and every
endpoint. Impersonation and display pairing built their identities inline, out of
reach of the unit checks.

**Now.** `Program.cs` is about 50 lines of composition. The parts live in
`src/Hosting`:

| File | Content |
| --- | --- |
| `PanelServiceRegistration` | Services, bounded HTTP clients, stores |
| `PanelAuthenticationRegistration` | Session cookie, OIDC, policies, forwarded headers |
| `SecurityHeaders` | Response headers and Content-Security-Policy |
| `PanelRateLimits` | Limits for anonymous endpoints |
| `LoginEndpoints` | `/login`, `/logout`, `/support/denied`, automatic sign-in |
| `ImpersonationEndpoints` | `/impersonate`, `/impersonate/exit` |
| `DisplayEndpoints` | `/display`, `/display/status`, `/display/complete`, `/api/display/pair` |

The identities are now built by pure methods (`PanelImpersonation.PersonIdentity`,
`WithoutSessionHandle`, `PersonProperties`, `DisplayPairing.Identity`, `Properties`)
and `SessionIdentityChecks` asserts their claims: no role is ever copied, the acting
manager is recorded, an impersonation session cannot be renewed.

Behaviour is unchanged; the code was moved, not rewritten.

### 5. `LiveOperations` is too large

**Was.** A 54 KB code-behind and a 36 KB `.razor`, with URL synchronization, customer
selection, tile classification, inventory, supervision and hang-up in one component
and about 150 private members. `QueueDistribution.razor` (36 KB) and `Home.razor`
(25 KB) follow the same path.

**Now.** The code-behind went from 54 KB to 24 KB and keeps view state, filters, inventory
and event forwarding:
- `LiveObservationSession` holds the selected company or portfolio and everything read
  for it: permissions, catalogue, observation, queues and their errors. It owns the
  loading sequence, the polling step and the version that discards late answers. It reads
  through `ILiveObservationSource` and tells the page what happened through
  `ILiveObservationView`; the markup only reads the state.
- `ChannelActions` holds supervision and hang-up: the pending confirmation, the request
  being sent, its result and the reasons that block an action. `ChannelActionScope` is
  what the page shows and may do at that moment.
- `BoardTilePipeline` holds the three memoized steps from catalogue and observation
  to tiles (raw, classified, grouped).
- `BoardTileFilter` holds state, activity and text matching and the final ordering.
- `BoardUrlWriter` holds the address bar synchronization: requested during an event,
  written once after the render, own navigations ignored.
- `SupportChat.Blocked` builds the support request, naming exactly the missing grant.
- The Development-only preview fixture (20 KB) moved to `LiveOperations.Demo.cs`. It
  is still a partial of the component; it was separated, not redesigned.

`LiveObservationSessionChecks`, `ChannelActionsChecks`, `BoardTilePipelineChecks`,
`BoardUrlWriterChecks` and `SupportRequestChecks` cover the extracted classes without a
browser, including a selection overtaken by another one and a permission revoked while
polling.

`Home` and `QueueDistribution` followed, also without a change for the user:
- `Home` is only the shell: access, areas, header, theme and language. `PanelLocation`
  answers which area an address names.
- "Infrastructure and history" is its own component, `InfrastructurePage`. Its state lives
  in `InfrastructureMonitor`, owned by the shell because the alert sound and the readings
  must outlive the area. `HistoryChart` holds the chart geometry and `PbxMetricsPreview`
  the development fixture.
- `QueueDistributionSession` holds the reading sequence, the queue in focus and what the
  card derives from the last read; `DistributionFormat` writes the values. The component
  keeps the address, the polling and the view state.
- The markup of `QueueDistribution.razor` stays in one file: its scoped stylesheet is shared
  by all sections and would have to be split with it.

`PanelLocationChecks`, `HistoryChartChecks`, `InfrastructureMonitorChecks` and
`QueueDistributionSessionChecks` cover them.

### 6. Home-made test runner

**Was.** `tests/Program.cs` called each class with `Check(bool, message)` in sequence.
The first failure threw and ended the run. No filter, no report.

**Now.** The test project is an xUnit project. `tests/PanelChecks.cs` has one fact per
`*Checks` class, so a failure in one subject no longer hides the others, and
`dotnet test --filter DisplayName~Supervision` runs a subset. The session and metrics
checks that lived loose in `Program.cs` are now `SessionChecks` and
`PbxNodeMetricsChecks`.

A fact still stops at the first broken assertion of its subject. Splitting the large
`*Checks` classes into several facts is worthwhile where a subject fails often; it was
not done wholesale to keep this change reviewable.

### 7. Service addresses in code

**Was.** The metrics VPN address, the Identity authority, the Endpoints base address,
the SignalR hub URL and the origins allowed to frame the board were literals.

**Now.** `PanelOptions` binds them from the `Panel` section, with the production
values as defaults, so an empty configuration behaves as before. `Validate()` runs at
start and names the offending key.

| Key under `Panel` | Default |
| --- | --- |
| `IdentityAuthority` | `https://identity.sufficit.com.br/` |
| `EndpointsBaseAddress` | `https://endpoints.sufficit.com.br/` |
| `EventsHubUrl` | the legacy hub on `eveo-apps` |
| `BlazorBaseAddress` | `https://blazor.sufficit.com.br` |
| `MetricsConnectAddress` | the private metrics address; empty uses DNS |
| `FrameAncestors` | the four Hermes and chat origins, space separated |

Only `https` addresses are accepted. `Panel:Display:Authority` and
`Panel:Impersonation:Authority` still override the authority for those two flows.

One literal remains outside this repository: `sufficit-identity-client` hard-codes
the UserInfo address in `CurrentAuthorizationClient`.

### 8. No enforced style

**Was.** No solution file, `.editorconfig`, `Directory.Build.props` or analyzers.

**Now.** `Sufficit.Telephony.Panel.slnx` lists the three projects of this repository.
`.editorconfig` states the conventions and `Directory.Build.props` enables the .NET
analyzers at the latest level. The build has no warnings.

**Still open.** `dotnet format whitespace --verify-no-changes` reports 1,879 lines.
The reformat was deliberately not run here: it would bury the logic changes of this
work in a whitespace diff. Run it alone, in one commit with no other change, then add
the verification to the workflow.

### 9. Duplicated supervision flow

**Was.** `Monitor`, `MonitorPrefix` and `MonitorSharedPrefix` each repeated the mode
check, the per-session gate, the 15-second cooldown, the supervisor lookup and the
request to the PBX.

**Now.** `OperationsAccess.Supervise` is the only place that originates supervision.
Each entry point supplies its own authorization and a function that resolves and
re-authorizes the target. The cooldown still starts only after the target was
confirmed, so a refused request never consumes it.

One ordering changed: the supervisor's extension is now read before the catalogue in
all three paths, so a manager without a preferred extension gets that answer first.

### 10. Portuguese text in exceptions

**The review was partly wrong here.** The panel already translates: `PanelText` maps
English keys to Portuguese, and `PanelText.Observed` maps a Portuguese literal back.
User-visible failures go through `PanelDiagnostics`. What was actually inconsistent:
31 exception messages were written in Portuguese inside the code, and 11 of them had
no dictionary entry, so an English-language user saw Portuguese.

**Now.** Every exception message in `src` is an English key. The 11 missing entries
were added to `Localization/Portuguese.json`. Screens are unchanged for Portuguese
users.

### 11. Smaller items

- **Content-Security-Policy.** Every response now carries one complete policy:
  scripts only from the panel and, when the support chat is configured, from the chat
  origin; images also from the landing pages service (product icons); no framing
  except the Hermes embed. The framework's own second `frame-ancestors 'self'` header
  is disabled so the policy is stated once. `content-policy.browser.cjs` loads every
  preview page and fails on any violation; it caught the product icons before this
  was finished.
- **Rate limit.** `/display` and `/api/display/pair` allow 30 requests per minute per
  address and answer 429 beyond that.
- **Unused tool.** `.config/dotnet-tools.json` pinned `dotnet-ef` 6.0.4 in a project
  without Entity Framework. Removed.
- **Old plans.** The three root `PLAN-*.md` files moved to `docs/activities/`.
- **Single host.** Rules, inventory and sessions are on local disk; pairings and
  caches are in memory. This is a documented choice. It rules out running two
  instances at once and must be revisited before any redundancy plan.

## What needs a decision or a check

1. **CI access to private siblings.** Each of the four private siblings has a
   read-only deploy key, stored here as a `SIBLING_KEY_*` secret. A new private
   sibling needs its own key and secret.
2. **Support chat under the new policy.** The policy allows the chat origin for
   scripts, frames and images. Open the chat once on a staging or production build,
   on the denied-access page and inside the panel, before relying on it.
3. **Whitespace reformat** (item 8) as a dedicated commit.
4. **Sibling packages** (item 3) when a feed is available.

## Out of scope

- Visual design and interaction: see `DESIGN.md` and
  `docs/PLAN-FRONTEND-REORGANIZACAO.md`.
- Production behaviour, load and availability.
- The sibling repositories, beyond how the panel consumes them.
