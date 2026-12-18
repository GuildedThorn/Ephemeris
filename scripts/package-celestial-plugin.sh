#!/usr/bin/env bash
set -euo pipefail

EPHEMERIS_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PLUGIN_ROOT="$EPHEMERIS_ROOT/integrations/Celestial.Ephemeris"
CELESTIAL_PROJECT="${CELESTIAL_PROJECT:-$EPHEMERIS_ROOT/../vr-brain-rewrite/VrBrain.csproj}"
PACKAGE_ROOT="${EPHEMERIS_PLUGIN_PACKAGE:-$EPHEMERIS_ROOT/dist/celestial.integration.ephemeris}"

dotnet build "$PLUGIN_ROOT/Celestial.Ephemeris.csproj" \
  -c Release \
  -p:CelestialProject="$CELESTIAL_PROJECT"

mkdir -p "$PACKAGE_ROOT"
ASSEMBLY="$PLUGIN_ROOT/.godot/mono/temp/bin/Release/Celestial.Ephemeris.dll"
if [[ ! -f "$ASSEMBLY" ]]; then
  echo "Plugin assembly was not produced at $ASSEMBLY" >&2
  exit 1
fi
cp "$ASSEMBLY" "$PACKAGE_ROOT/Celestial.Ephemeris.dll"
ASSEMBLY_HASH="$(sha256sum "$ASSEMBLY" | cut -d ' ' -f 1)"
sed "s/__SHA256__/$ASSEMBLY_HASH/" \
  "$PLUGIN_ROOT/plugin.template.json" > "$PACKAGE_ROOT/plugin.json"

echo "Celestial plugin package: $PACKAGE_ROOT"
echo "SHA-256: $ASSEMBLY_HASH"
echo "Permission mask: 141"
