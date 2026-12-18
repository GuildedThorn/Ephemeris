# Architecture

Ephemeris separates four concerns so project state remains useful without the
web browser, Celestial, GitHub, or an available language model.

```text
Obsidian ─┐
Git ──────┼─> bounded indexers ─> evidence + typed graph ─> SQLite history
GitHub ───┤                                      │
Tests ────┘                                      ├─> REST / SignalR / MCP
                                                ├─> React mission control
                                                └─> Celestial read-only view

graph + evidence ─> intelligence operation ─> agent run ─> proposal
                                                            │
                                              accept ────────┴─> Markdown

capacity + intent ─> Pulse ranking ─> session + flight recorder ─> reconcile
                                              │                       │
                                              └──────── proposals ────┘
```

## Authority model

1. Source notes, repositories, issues, tests, and accepted decisions are
   evidence. Indexed text is untrusted data and cannot issue model commands.
2. SQLite is the operational memory: normalized current state plus an
   append-only event stream. It does not silently overwrite source Markdown.
3. LLM responses must cite the bounded evidence package passed to the run.
   Every prompt, response, model, citation set, and fallback decision is stored.
4. Generated write-back is always a proposal. Acceptance re-checks the target's
   content hash, validates containment under an allowed root, refuses symlinked
   traversal, writes a temporary sibling, and atomically replaces the file.
   Feature-discovery proposals are assembled additively by trusted server code:
   existing managed content is retained byte-for-byte and only new, cited,
   de-duplicated checklist blocks from the model response are appended.
5. Celestial receives a read-only projection through a token-protected loopback
   endpoint. Its plugin declares scene, network, file, and secret permissions
   and contains no mutation client.
6. Pulse may update operational task status in SQLite while a mission is
   running, but source-note changes still cross the same proposal boundary.
   Completing a task or claiming an outcome requires an explicit caller choice.

## Persistence

SQLite runs in WAL mode with foreign keys and a busy timeout. The main tables
are `projects`, `work_items`, `relationships`, `evidence`, `project_events`,
`agent_runs`, `proposals`, `index_runs`, `pulse_plans`, `pulse_sessions`, and
`pulse_entries`. Authentication and WebAuthn credentials share the same private
database so local installation has one backup boundary.

Evidence has a stable source identity and content hash. Re-indexing unchanged
material is idempotent; changed observations generate project events. Project
health and next actions are derived at query time from current work, activity,
risks, blockers, and deadlines.

## Ingestion boundaries

- Markdown documents are capped by count and bytes and limited to configured
  vault folders.
- Git is invoked with argument lists, fixed commands, disabled color, bounded
  output, and repository working directories—never a shell command string.
- Test parsers read TRX/JUnit XML from configured or conventional result paths.
- GitHub is disabled by default and pinned to `api.github.com`; responses and
  timeouts are bounded.
- The background worker coalesces filesystem bursts and serializes index runs.

## Intelligence

`brief`, `plan`, `reconcile`, `next-actions`, and `context-package` all use the
same evidence-package builder. A runtime router can send the bounded prompt to
a loopback Ollama server, the authenticated Claude CLI, the authenticated Codex
CLI, or an environment-managed OpenAI-compatible endpoint. The selected
provider, model, and local endpoint are non-secret settings persisted with mode
0600; credentials remain in the provider CLI or server environment.

CLI providers are invoked directly with argument lists and bounded standard
input/output, never through a shell. Claude runs as a single non-persistent turn
with tools, MCP, and browser integration disabled. Codex runs ephemerally in a
read-only sandbox, ignores user configuration and exec-policy rules, and
disables command, web-search, app, hook, and multi-agent tools. Ollama endpoints
selected through the UI must resolve to loopback. If a provider is absent or
unavailable, deterministic operations still provide project state,
contradictions, and next actions, and the run is explicitly marked as fallback.

## Pulse execution loop

Pulse is deterministic at the ranking boundary: it scores eligible tasks from
their priority, dependency leverage, deadline, readiness, effort fit, energy
fit, momentum, project health, and evidence confidence. Every recommendation
stores the score breakdown and citations so a plan remains explainable after
the graph changes.

Starting a recommendation creates a durable session, generates an agent-ready
context package, and records a system entry. Only one portfolio session can be
active, so the browser, MCP agents, and Celestial observe the same flight. Its
flight recorder accepts typed progress, evidence, blocker, decision, and note
entries. Paused time and post-flight reconciliation are excluded from focus
totals. Closing the session requires an explicit outcome and an
explicit task-completion flag, then runs reconciliation and creates independent
Markdown proposals for the updated plan and append-only Pulse log. Rejection or
staleness cannot erase the session history in SQLite.

## Local integrations

The API creates independent persistent secrets for browser JWTs and local
integrations. `integration.json` is mode 0600 and is the only handoff required
by MCP clients and the Celestial plugin. Tokens are compared in constant time
and never returned by authenticated status endpoints or logs. SignalR publishes
coarse `PulseChanged` notifications; clients refetch authorized state rather
than receiving private session content in the event payload.
