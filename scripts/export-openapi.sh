#!/usr/bin/env bash
set -euo pipefail

repo_root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
port=${WANETRA_OPENAPI_PORT:-5180}
ready_attempts=240
ready_interval_seconds=1
work_dir=$(mktemp -d)
api_pid=

cleanup() {
  if [[ -n "$api_pid" ]]; then
    pkill -P "$api_pid" 2>/dev/null || true
    kill "$api_pid" 2>/dev/null || true
    wait "$api_pid" 2>/dev/null || true
  fi
  rm -rf "$work_dir"
}
trap cleanup EXIT

WANETRA_DATA_PATH="$work_dir/data" WANETRA_AUTH=disabled ASPNETCORE_URLS="http://127.0.0.1:$port" \
  dotnet run --project "$repo_root/backend/Wanetra.Api" --no-launch-profile >"$work_dir/api.log" 2>&1 &
api_pid=$!

ready=false
for _ in $(seq 1 "$ready_attempts"); do
  if curl --fail --silent "http://127.0.0.1:$port/health" >/dev/null 2>&1; then
    ready=true
    break
  fi
  if ! kill -0 "$api_pid" 2>/dev/null; then
    cat "$work_dir/api.log" >&2
    exit 1
  fi
  sleep "$ready_interval_seconds"
done
if [[ "$ready" != true ]]; then
  cat "$work_dir/api.log" >&2
  echo "The API did not become ready on port $port." >&2
  exit 1
fi

mkdir -p "$repo_root/openapi"
curl --fail --silent --show-error "http://127.0.0.1:$port/openapi/v1.json" \
  | jq 'del(.servers)' >"$repo_root/openapi/v1.json"
echo "Wrote $repo_root/openapi/v1.json"
