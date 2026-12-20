#!/bin/bash
# Each run owns its database and server. No reset endpoint or existing data needed.
set -eu
cd "$(dirname "$0")/.."
temp=$(mktemp -d)
cleanup() {
  if [ -n "${pid:-}" ]; then
    kill "$pid" 2>/dev/null || true
    wait "$pid" || true
  fi
  python3 -c 'import shutil,sys; shutil.rmtree(sys.argv[1])' "$temp"
}
trap cleanup EXIT
export ASPNETCORE_ENVIRONMENT=Development
export Logging__LogLevel__Default=Information
export ConnectionStrings__DefaultConnection="Data Source=$temp/test.db"
export Mail__Host="" Mail__PickupDirectory="$temp/mail"
export SeedDemo=false
if [ "${1:-}" = smoke ]; then export SeedDemo=true; fi
# CD can point this runner at a disposable extraction of the Release ZIP.
app_dir=${FASTBITE_PUBLISH_DIR:-FastBite}
dll=bin/Debug/net10.0/FastBite.dll
if [ -n "${FASTBITE_PUBLISH_DIR:-}" ]; then dll=FastBite.dll; fi
(cd "$app_dir" && exec dotnet "$dll" --urls http://127.0.0.1:0) > "$temp/server.log" 2>&1 &
pid=$!
for i in {1..300}; do
  url=$(grep -Eo 'http://127.0.0.1:[0-9]+' "$temp/server.log" | head -1)
  if [ -n "$url" ]; then break; fi
  if ! kill -0 "$pid" 2>/dev/null; then break; fi
  sleep .1
done
if [ -z "$url" ]; then cat "$temp/server.log"; exit 1; fi
case "${1:-}" in
  smoke) python3 tests/smoke.py "$url" ;;
  selenium) FASTBITE_TEST_URL="$url" dotnet test FastBite.Tests --no-restore ;;
  *) node tests/p0.cjs "$url" ;;
esac
