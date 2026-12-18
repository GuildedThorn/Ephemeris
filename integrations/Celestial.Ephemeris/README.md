# Celestial × Ephemeris

This is the read-only native Celestial workspace plugin for Ephemeris. It
loads the private descriptor Ephemeris writes to its data directory, talks only
to the descriptor's loopback HTTP endpoint, and renders each project as a
selectable solar system.

- goals are stars;
- milestones are planets;
- tasks are orbiting bodies;
- dependencies and blockers are flight paths;
- blockers receive an eclipse treatment;
- recent agent runs appear as spacecraft;
- the active Pulse mission appears as a cyan spacecraft aimed at its work item
  (or gray while paused).

Selecting a body shows its status, progress, deadline, source location, and
relationships. The project inspector shows the suggested next action, recent
decisions, evidence ledger, and live Pulse mission status. The plugin contains
no mutation calls; Pulse control remains in Ephemeris or an authorized MCP
client.

Build and package from an environment with the Godot .NET SDK:

```bash
./scripts/package-celestial-plugin.sh
```

Copy the generated `dist/celestial.integration.ephemeris` directory under
Celestial's `user://plugins/`, then add these admission settings:

```ini
[plugins]
celestial.integration.ephemeris.enabled=true

[plugin_trust]
celestial.integration.ephemeris.sha256="<hash printed by the package script>"

[plugin_permissions]
celestial.integration.ephemeris=141
```

The default descriptor is
`~/.local/share/ephemeris/integration.json`. Override it with
`EPHEMERIS_INTEGRATION_DESCRIPTOR` or Celestial's
`ephemeris.integration_descriptor` setting.
