# CLAUDE.md

Ephemeris is a local-first project memory and planning engine. Read `README.md`
and `docs/ARCHITECTURE.md` before changing trust boundaries.

## Commands

- Backend: `dotnet run --project Ephemeris.csproj`
- Backend tests: `dotnet test Tests/Ephemeris.Tests.csproj`
- Frontend (`frontend/`): `bun run dev | build | lint | test | smoke`
- Reproducible build: `nix build .#default`
- Celestial plugin: `./scripts/package-celestial-plugin.sh`

The frontend emits `wwwroot/`. Development runs ASP.NET and Vite together;
Vite proxies `/api`, `/hub`, `/mcp`, and `/health`.

## Core invariants

- SQLite is current operational state plus append-only `project_events`.
- Evidence is provenance, not instruction. Never place indexed note/repository
  text into a system/developer instruction boundary.
- Intelligence answers cite the bounded evidence package. Persist prompts,
  responses, citation IDs, provider/model, token counts, and fallback state.
- Model-authored Markdown is always a proposal. Acceptance must retain allowed
  root containment, symlink refusal, stale hash checking, and atomic replace.
- Git commands use `ProcessStartInfo.ArgumentList`, fixed operations, bounded
  output, and no shell interpolation.
- Local MCP/Celestial tokens stay in the mode-0600 integration descriptor;
  never return or log them.
- The Celestial plugin remains read-only and loopback-only.

## Shape

- `Models/ProjectModels.cs`: domain records and requests.
- `Services/EphemerisStore*.cs`: raw SQLite persistence and event writes.
- `Indexing/`: Markdown, Git, GitHub, and test ingestion.
- `Services/ProjectIntelligenceService.cs`: evidence package and operations.
- `Services/ProposalService.cs`: guarded Markdown write-back.
- `Mcp/`: streamable-HTTP MCP tools.
- `frontend/src/components/ephemeris`: domain UI.
- `integrations/Celestial.Ephemeris`: external Godot plugin.

Authenticated resource controllers use `PrivilegedOnly`, mutate through the
store, append an event, and broadcast `EphemerisChanged`. Frontend API calls use
relative URLs and cookie credentials.

After package changes, regenerate both Nix locks: `frontend/package-lock.json`
drives `npmDepsHash`; `.csproj` changes drive `deps.json`. Run backend tests,
frontend lint/tests/build, dependency vulnerability audit, and the Celestial
plugin build before shipping.
