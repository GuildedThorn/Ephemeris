# Ephemeris

Ephemeris is a local-first, LLM-native project memory and planning engine. It
turns an Obsidian vault, local Git repositories, GitHub activity, test results,
and past agent work into a durable, evidence-backed execution graph.

Celestial shows your universe. Ephemeris remembers where every project has
been and calculates where it should go next.

## The model

```text
Project → Goal → Milestone → Task
             ↘ Decision · Risk · Blocker · Artifact

Every claim → Evidence → note · commit · branch · issue · PR · CI · test · agent run
Every mutation → Proposal → accept · reject · stale
Capacity + intent → Pulse plan → focused session → flight recorder → reconcile
```

The web app is built for planning, review, and keyboard-heavy work. The native
Celestial plugin is a read-only spatial view:

- goals become stars;
- milestones become planets;
- tasks become orbiting bodies;
- dependencies become flight paths;
- blockers become eclipses;
- active agent runs become spacecraft;
- active Pulse missions become cyan spacecraft aimed at their current task.

## Current capabilities

- Indexes `07 Projects`, `08 Improvements`, and configured Git repositories.
- Parses typed goals, milestones, tasks, decisions, risks, blockers, artifacts,
  checklists, priorities, due dates, tags, wiki links, and GitHub links.
- Records the project graph and append-only history in SQLite with WAL enabled.
- Captures branches, working-tree state, the last 40 commits, and TRX/JUnit test
  results; GitHub issues, pull requests, and Actions are opt-in.
- Runs five evidence-cited operations: `brief`, `plan`, `reconcile`,
  `next-actions`, and `context-package`.
- Includes Pulse, a capacity-aware execution loop that ranks work by time,
  energy, leverage, urgency, readiness, momentum, and evidence confidence;
  launches a durable focus session; records progress, evidence, blockers, and
  decisions; then reconciles the outcome back into the project graph.
- Uses local Ollama models or an authenticated Claude or Codex CLI, retains
  environment-managed OpenAI-compatible endpoints, and provides useful
  deterministic fallbacks when no model is configured.
- Converts generated plans and reconciliations into exact Markdown diffs.
- Feature discovery creates additive proposals: Ephemeris preserves the managed
  plan verbatim, de-duplicates candidates against indexed work, and appends only
  new cited checklist tasks. Auto-add remains an explicit per-run choice.
- Enforces allowed-root containment, symlink refusal, SHA-256 stale checks, and
  atomic replacement before accepting a proposal.
- Exposes REST, SignalR, a streamable-HTTP MCP server, and a bounded local API
  for Celestial.
- Includes JWT-cookie auth, WebAuthn security keys, rate limits, CSP, and private
  auto-generated local credentials.

## Quick start

With Nix:

```bash
nix develop
dotnet run --project Ephemeris.csproj
```

In a second terminal:

```bash
cd frontend
bun install --frozen-lockfile
bun run dev
```

Open `https://localhost:5173`, create the owner account, and let the startup
index discover the default vault at `~/Documents/knowledge-base`. No database,
message broker, or manually generated secret is required.

Open `/pulse`, choose the time and energy you actually have, and calculate a
flight plan. Pulse explains every score, cites the evidence behind it, and does
nothing to Markdown until you explicitly accept its closing proposals.

Without Nix, install the .NET 10 SDK and Bun, then use the same commands.

Copy `.env.example` to `.env` only when you want to override paths, add
repositories, enable GitHub, or connect an LLM.

## Configuration

Environment variables use .NET's `__` separator. The most useful keys are:

| Key | Default |
|---|---|
| `Ephemeris__DataDirectory` | `~/.local/share/ephemeris` |
| `Sources__Vault__Root` | `~/Documents/knowledge-base` when present |
| `Sources__Vault__ProjectsFolder` | `07 Projects` |
| `Sources__Vault__ImprovementsFolder` | `08 Improvements` |
| `Sources__Git__Repositories__0__Path` | none |
| `Sources__GitHub__Enabled` | `false` |
| `Llm__Provider` | none; choose Ollama, Claude, or Codex in Sources |
| `Llm__Endpoint` / `Llm__Model` | provider-specific; deterministic fallback when absent |
| `WriteBack__Enabled` | `true`, still restricted to allowed roots |
| `LocalApi__BaseUrl` | `http://127.0.0.1:5232` |

See [.env.example](.env.example) and
[Resources/config.example.json](Resources/config.example.json) for complete
examples. `Jwt__Key`, `LocalApi__Token`, and provider keys are secrets; omit the
first two locally and Ephemeris generates mode-0600 credentials.

### Choosing an LLM provider

Open **Sources → LLM provider**, choose one of the following, then select
**Save provider** or **Check connection**:

- **Ollama** calls the selected model through a loopback-only endpoint. Start
  Ollama and enter an installed model name first.
- **Claude CLI** reuses the login belonging to the account running Ephemeris.
  Each request is a one-turn, non-persistent invocation with tools, MCP, and
  browser integration disabled.
- **Codex CLI** reuses its CLI login and runs each request ephemerally with a
  read-only sandbox. User configuration and exec-policy rules are ignored, and
  command, web-search, app, hook, and multi-agent tools are disabled.
- **Environment configuration** clears the UI override and returns control to
  `Llm__Provider` or the legacy `Llm__Endpoint` / `Llm__Model` settings.

The UI stores only the provider, model, and local endpoint in
`llm-provider.json` inside the private Ephemeris data directory; it does not
store provider credentials. Selecting **Deterministic fallback** disables model
calls. If a configured provider fails, the intelligence run is recorded as a
fallback and generated write-back still remains a reviewable proposal.

## MCP for coding agents

On startup Ephemeris writes:

```text
~/.local/share/ephemeris/integration.json
```

The private descriptor contains the local MCP URL and bearer token. Configure a
streamable-HTTP MCP client with that URL/token. Available tools are:

| Tool | Effect |
|---|---|
| `project_list` | portfolio health and next actions |
| `project_graph` | typed project graph and evidence |
| `project_brief` | cited executive brief |
| `project_plan` | cited plan plus Markdown proposal |
| `project_reconcile` | notes/code/tests disagreement analysis plus proposal |
| `project_next_actions` | ranked, executable next actions |
| `project_context_package` | self-contained coding-agent handoff |
| `decision_record` | durable decision with rationale |
| `proposal_list` | pending write-back proposals |
| `proposal_accept` / `proposal_reject` | guarded human review boundary |
| `pulse_status` | active mission, recent outcomes, streak, and focus minutes |
| `pulse_plan` | ranked work for a time, energy, mode, and optional direction |
| `pulse_start` | launch a recommendation with a coding-agent context package |
| `pulse_log` | record progress, evidence, blockers, decisions, or notes |
| `pulse_pause` / `pulse_resume` | control the active focus session |
| `pulse_complete` | confirm outcome, update state, reconcile, and draft logs |
| `pulse_abandon` | close an unproductive session without inventing progress |

MCP mutation tools use the same server-side proposal safety checks as the UI.

## Celestial plugin

The native source lives in
[`integrations/Celestial.Ephemeris`](integrations/Celestial.Ephemeris). It builds
against Celestial's real `IRuntimePlugin` and workspace contracts and makes no
mutation calls. An active Pulse session appears as a cyan spacecraft flying
toward the selected task; pausing it changes its treatment in place.

```bash
./scripts/package-celestial-plugin.sh
```

The script creates a hash-bound package in
`dist/celestial.integration.ephemeris` and prints Celestial's trust hash and
permission mask. Follow the integration README for installation and admission
settings.

## Development

```bash
dotnet build Ephemeris.csproj -p:SkipFrontendBuild=true
dotnet test Tests/Ephemeris.Tests.csproj

cd frontend
bun run lint
bun run test
bun run build
```

The integration suite uses temporary SQLite databases and vaults; Docker is not
required. It exercises auth, project graph CRUD, deterministic intelligence,
the complete Pulse plan/start/log/finish lifecycle, proposal
acceptance/write-back, MCP authorization/tool discovery, and SPA routing.

## Repository map

```text
Controllers/       authenticated REST + Celestial snapshot endpoints
Indexing/          Markdown, Git, GitHub, test-result ingestion
Mcp/               streamable-HTTP JSON-RPC MCP tools
Models/            graph, evidence, history, proposals, agent runs, Pulse
Services/          SQLite store, intelligence, Pulse, proposals, credentials
frontend/          React mission control and project workspaces
integrations/      native read-only Celestial plugin
Tests/             unit and full-pipeline integration tests
```

Read [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the trust boundaries and
data flow.

## Deployment

- `nix build .#default` builds the API and frontend reproducibly.
- The flake exports both `nixosModules.default` and the recommended
  `homeManagerModules.default` user service.
- `docker build -t ephemeris .` produces a non-root image with `/data` as the
  SQLite/credential volume. Mount vault and repository paths explicitly when
  enabling index or write-back access.

Ephemeris is MIT licensed.
