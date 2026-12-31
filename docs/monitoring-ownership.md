# Telephony monitoring ownership

## Purpose: a wall screen, not a management tool

The Panel is **monitoring only**. It is designed for customers to leave running on a
television in their call-center rooms, so that a manager can tell the health of
their own scope (queues, extensions, waiting callers, who is answering) **just by
looking at it**, without clicking, scrolling or reading long text.

Rules that follow from this purpose:

- **Management lives in Sufficit Blazor.** Creating or editing queues, members,
  penalties, destinations, SIP settings, work shifts (turnos), schedules and any
  other configuration belongs to Blazor. The Panel may link to the Blazor editor;
  it never hosts a form that changes configuration.
- **Glanceable first.** The screen shows state through cards, colors, icons and
  motion that are readable from across the room. Text is short; numbers carry
  units; the most important signal is the most prominent.
- **Controls stay out of the way.** Filters and actions are collapsed in popovers
  or expansion panels; the default view is the full-screen monitor. Filters are
  URL-backed so a TV can be bookmarked to one scope.
- **Unattended and long-running.** The page keeps itself current (polling or
  streaming), survives reconnects without user action, and never needs a click to
  recover. Stale or missing data must look different from live zero.
- **Scoped to the viewer.** A manager sees only the scope they are authorized for;
  the Panel never widens it.
- The only actions allowed are supervision (Listen/Whisper) after explicit
  confirmation, as described in [Board supervision](board-supervision.md).

When a request mixes monitoring and management (for example "configure shifts per
queue and show metrics per shift"), split it: configuration goes to Blazor, the
Panel only displays the resulting metrics.

Sufficit Telephony Panel owns user-facing telephony observation. Sufficit Blazor
owns configuration and management: queues, members, destinations and SIP settings.
Do not add live telephony widgets, AMI/event subscriptions or diagnostic history
back to Blazor. Billing and business call records are not part of this migration.

## Routes

| Panel route | Responsibility |
| --- | --- |
| `/board` | Dedicated mosaic only; details remain overlays or separate tabs |
| `/?tab=extensions` | Observed endpoints/extensions |
| `/?tab=channels` | Individual channels; not necessarily distinct calls |
| `/?tab=events` | Latest observed event per resource, not a complete raw AMI log |
| `/queues` | Private ACD queue stages, agent presence and registration diagnostics |
| `/?area=infrastructure` | Existing PBX metrics and bounded infrastructure history |

Legacy `/pages/telephony/monitor/*` links on Blazor redirect to fixed Panel routes.
Only bounded `contextid`, `queueid`, `node` and `q` presentation filters are copied;
legacy `context`, `nodeid` and `filter` are translated. Credentials and return URLs
are never forwarded. Manager authorization is rechecked by Panel.

## Queue diagnostics

The default `/queues` overview contains one queue list and one registration list
across all configured authorized sources. It has no per-server/context sections or
required source selection. Context and server are optional filters, and source
provenance is disclosed only in diagnostics and individual history entries.

Matching stable resource identities within a context share a presentation row;
different contexts are never merged merely because display names match. Source
readings remain distinct evidence internally. Current queue workload is combined,
not replica capacity. Counts show a lower bound when a relevant source is missing,
and dashes if no fresh observation exists. Cross-server call legs are not claimed
as globally unique callers. Conflicting fresh registration states are labeled
Different readings instead of inventing globally available agents.

Contact/history rows combine source-tagged observations in reverse chronological
order. Retention is per source, not a new shared journal. This presentation change
does not expand which identities are configured for collection, alter permissions,
or move management away from Blazor. Collection health stays in one collapsed
diagnostics section rather than duplicating the full operational screen per source.

`/queues` supports optional `contextid`, `node`, `queueid` and `q` filters. Changing
monitoring area preserves context/node/text filters. A node filter limits observed
sources, never where a queue may run. Configured node IDs remain available even
when a source cannot produce a snapshot. English is the default; Portuguese and
theme preferences follow the existing local browser settings.

Snapshots use server-only read credentials, context/node shape validation, a
4 MiB response bound, shared two-second cache and five-second UI refresh. Current
agent readings expire after 15 seconds; stale/unavailable readings are not shown
as available agents. Expanded contact/history details stay open during refresh.

### Extensions on the queue page

The controller leaves extensions out of the reading of every company
(`includeAgents: false`), and the panel reads all companies at once. The page therefore
asks for the extensions of one company only: the selected one, or the owner of the
selected queue. Without either it asks for a choice instead of showing an empty list.

Few extensions are watched by the queues' own presence. For the others the state comes
from the registered devices, the same evidence as the extension board: PJSIP contacts
and the legacy SIP collection. "Registered" is not availability, so the summary counts
registered extensions unless every listed extension is watched. "No registration found"
appears only when every source answered; otherwise the state stays "No current data".

A queue can have members of another company. They are the ones missing from the
company's catalogue. Managers get their registration from the owner; other users cannot
read the owner, so the state stays "No current data".

The search also matches extension names, with or without accents. Names are read per
company, so a search in every company asks for a choice first.

### Live reading indicator

The chip beside the title tells a quiet moment from a stopped page. "Live" means every
voice server of the node filter has a current reading (at most 20 seconds old), "Partial"
names the ones without it, "Not updating" shows the last reading known. The seconds are
those of the server furthest behind and keep growing between readings. The page retries by
itself after a failure; only an expired access waits for a new sign-in. The queue
distribution has its own interval and is not measured by this chip.

### Why an extension did not ring

Queues do not call an extension without a registered device (`sufficit-ari`,
`docs/contracts/agent-reachability.md`). Two places explain it, both read on demand:

- Board, extension details, **Queues** tab: periods without a registered device in the
  last seven days, per voice node. Source: `calls/{endpointId}/events`. Times show when a
  queue noticed the change, so a change without calls appears only on the next call. A
  controller restart can lose a return; the PJSIP contacts tab shows the current state.
- `/queues`, call diagnostics: the call timeline lists the extensions that were not
  called and the reason. The optional call time reads 30 minutes before and after any
  moment of the last seven days. Extensions appear by number and description.

The history is a bounded journal of **observed changes**, not exact SIP REGISTER
message times. Each identity keeps at most 20 changes over seven days. Contact IP,
Via IP, declared User-Agent and expiry may be absent. User-Agent is self-declared;
it does not verify a hardware model. No historical records can be reconstructed
before collection began. No recording or call audio is stored by these diagnostics.

Google now supplies history for approved Sufficit extensions6001/6007 through an
isolated private snapshot facade; Eveo/Apoint each supply four test identities.
Coverage is explicit, not every PBX endpoint. Google remains on its original0.9.0
controller without restart or dispatch changes. The facade merges diagnostic agents
without altering its queue snapshot. SIP registration may differ from PJSIP aliases:
6007 was observed registered using chan_sip, with a declared CiscoCP8941 User-Agent.
Unknown busy state is not equivalent to available. Missing registration evidence
for6001 remains unknown, not a fabricated offline state.

For legacy SIP, contact IP is the peer's current socket address; expiry/Via may be
absent. Its internal scheduler identifier is NOT renewal evidence and is excluded
from history. Only observed state/IP/device changes are retained; identical SIP
renewals cannot be reconstructed. PJSIP expiration changes remain observable.

## Service boundaries

Blazor no longer loads or exports EventsPanel settings or starts its event services.
Its former settings URL returns 404. Explicit SIP configuration reload remains a
one-shot authenticated management command with a 15-second cancellation budget,
normal TLS validation, no reconnect loop and no status subscription. It must never
run automatically when opening the configuration page.

Deployment order is Panel first, then Blazor legacy redirects. Roll back the Panel
release pointer if its health fails; source configuration is independently managed.
The additional lab source drop-in is `deploy/70-acd-labs.conf`. Never publish its
private key contents. No Google/Asterisk restart is required for this migration.

The Google registration collector was retired on 13 December 2026. The Panel
reads queue sources 1 (EVEO), 2 (Apoint) and 3 (EVEO Alpha). Leave source 0
reserved for the retired configuration. Deploy `deploy/90-google-global-queue.conf`
to filter out old Google settings. The earlier Google registration installer
and its drop-in are historical. Keep the canonical endpoint registration feed
enabled independently.

## Canonical PJSIP endpoint registration

The board requests `byDevice=true` to display phone and WebRTC registrations independently, including when both use the same AOR on the same PBX. Numeric titles and active login aliases resolve to the owner's phone identity. A WebRTC login resolves to the owner's browser identity.

The operations board reads `telephony/panel/endpoint-presence` using the authenticated user's token, with authorization checked before and after the API read. Scoped views and portfolios read their authorized companies; the global registration snapshot requires a manager. Only active dynamic contacts associated with the endpoint's proven tenant qualify, regardless of the legacy `tech_pjsip` flag: every legacy SIP extension also has a canonical PJSIP GUID identity.

The API card catalogue includes canonical PJSIP/WSS aliases using exact endpoint identities within the same company. Registration snapshots supply idle realtime contacts that may not emit an initial AMI event. The panel caches them for ten seconds and rejects evidence older than fifteen seconds or past contact expiry. They remain separate from the shared AMI stream, preserve independent AMI reachability/device evidence and never create channels or imply that the phone is free or reachable.

[Delivery evidence](activities/202611191805-pjsip-endpoint-presence.md).
