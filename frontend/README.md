# Ephemeris frontend

React 19, TypeScript, Vite, Tailwind CSS, React Flow, SignalR, and
`react-markdown` power the local mission-control interface.

```bash
bun install --frozen-lockfile
bun run dev       # https://localhost:5173, proxies to ASP.NET on :7101
bun run test
bun run lint
bun run build     # emits ../wwwroot
```

Authenticated routes are code-split: dashboard, Pulse mission control,
projects, project workspace, proposal review, sources, and settings. Pulse
combines capacity planning, explainable recommendation cards, an agent context
package, live flight recorder, and an explicit close/reconcile flow. Backend
types and calls live under `src/backend`; reusable domain UI lives under
`src/components/ephemeris`.
