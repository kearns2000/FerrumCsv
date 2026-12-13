#!/usr/bin/env bash
# Build and test Ferrum.Csv. Pass extra dotnet test arguments after --.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
CONFIG="${CONFIG:-Release}"
"$ROOT/eng/dotnet.sh" build "$ROOT/Ferrum.Csv.slnx" -c "$CONFIG"
"$ROOT/eng/dotnet.sh" test "$ROOT/Ferrum.Csv.slnx" -c "$CONFIG" --no-build "$@"
