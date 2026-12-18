#!/usr/bin/env bash
set -euo pipefail

repo_root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
ready_attempts=240
ready_interval_seconds=1
work_dir=$(mktemp -d)
api_pid=
staged=

cleanup() {
  if [[ -n "$api_pid" ]]; then
    pkill -P "$api_pid" 2>/dev/null || true
    kill "$api_pid" 2>/dev/null || true
    wait "$api_pid" 2>/dev/null || true
  fi
  if [[ -n "$staged" ]]; then
    rm -f "$staged"
  fi
  rm -rf "$work_dir"
}
trap cleanup EXIT

WANETRA_DATA_PATH="$work_dir/data" WANETRA_AUTH=disabled ASPNETCORE_URLS="http://127.0.0.1:0" \
  dotnet run --project "$repo_root/backend/Wanetra.Api" --no-launch-profile >"$work_dir/api.log" 2>&1 &
api_pid=$!

base_url=
for _ in $(seq 1 "$ready_attempts"); do
  port=$(sed -n 's|.*Now listening on: http://127\.0\.0\.1:\([0-9]*\).*|\1|p' "$work_dir/api.log" | tail -1)
  if [[ -n "$port" ]] && curl --fail --silent "http://127.0.0.1:$port/health" >/dev/null 2>&1; then
    base_url="http://127.0.0.1:$port"
    break
  fi
  if ! kill -0 "$api_pid" 2>/dev/null; then
    cat "$work_dir/api.log" >&2
    exit 1
  fi
  sleep "$ready_interval_seconds"
done
if [[ -z "$base_url" ]]; then
  cat "$work_dir/api.log" >&2
  echo "The API did not become ready." >&2
  exit 1
fi

document="$work_dir/v1.json"
curl --fail --silent --show-error "$base_url/openapi/v1.json" --output "$document"
jq --exit-status 'has("paths") and (.paths | length > 0)' "$document" >/dev/null
jq --exit-status 'del(.servers)' "$document" >"$work_dir/v1.normalized.json"

target_dir="$repo_root/openapi"
mkdir -p "$target_dir"
staged=$(mktemp "$target_dir/.v1.json.XXXXXX")
cp "$work_dir/v1.normalized.json" "$staged"
mv "$staged" "$target_dir/v1.json"
staged=
echo "Wrote $target_dir/v1.json"
