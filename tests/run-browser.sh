#!/usr/bin/env bash
# Runs every browser (*.browser.cjs) and HTTP (*.http.py) check against a local panel started in Development
# with the synthetic preview fixture. No upstream service, credential or real customer data is involved.
#
#   bash tests/run-browser.sh                 run everything
#   bash tests/run-browser.sh board-page      run only the checks whose file name contains "board-page"
#
# Requires: dotnet, node with the pinned Playwright (cd tests && npm ci && npx playwright install chromium), python3.
set -uo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
port="${PANEL_TEST_PORT:-5169}"
url="http://127.0.0.1:${port}"
filter="${1:-}"
state="$(mktemp -d)"
log="${state}/panel.log"
pid=""

cleanup() {
    [ -n "${pid}" ] && kill "${pid}" 2>/dev/null && wait "${pid}" 2>/dev/null
    [ "${KEEP_STATE:-0}" = "1" ] || rm -rf "${state}"
}
trap cleanup EXIT

if curl -fsS --max-time 2 "${url}/health" >/dev/null 2>&1; then
    echo "Port ${port} already answers /health. Stop that process or set PANEL_TEST_PORT." >&2
    exit 2
fi

dotnet build "${root}/src/Sufficit.Telephony.Panel.csproj" -m:1 --nologo -v:q || exit 1

# All writable state goes to a throwaway directory, never to /var/lib.
ASPNETCORE_ENVIRONMENT=Development \
Panel__BoardRulesFile="${state}/board-rules.json" \
Panel__BoardInventoryFile="${state}/known-resources.json" \
Panel__MigrationSnapshot="${state}/migration.json" \
dotnet run --project "${root}/src/Sufficit.Telephony.Panel.csproj" --no-build --no-launch-profile --urls "${url}" >"${log}" 2>&1 &
pid=$!

for attempt in $(seq 1 60); do
    curl -fsS --max-time 2 "${url}/health" >/dev/null 2>&1 && break
    if ! kill -0 "${pid}" 2>/dev/null || [ "${attempt}" = 60 ]; then
        echo "The panel did not start. Last log lines:" >&2
        tail -n 30 "${log}" >&2
        exit 1
    fi
    sleep 1
done

# Two checks read their address from the environment; the others use the fixed default port.
export PANEL_PREVIEW_URL="${url}" PANEL_TEST_URL="${url}"
passed=0
failed=()
cd "${root}/tests"
for check in *.browser.cjs *.http.py; do
    [ -n "${filter}" ] && [[ "${check}" != *"${filter}"* ]] && continue
    case "${check}" in
        *.cjs) runner=(node "${check}") ;;
        *)     runner=(python3 "${check}") ;;
    esac
    if output="$(timeout "${PANEL_TEST_TIMEOUT:-180}" "${runner[@]}" 2>&1)"; then
        passed=$((passed + 1))
        echo "ok    ${check}"
    else
        failed+=("${check}")
        echo "FAIL  ${check}"
        echo "${output}" | tail -n 15 | sed 's/^/      /'
    fi
done

echo
echo "${passed} passed, ${#failed[@]} failed"
[ "${#failed[@]}" -eq 0 ] || { printf 'failed: %s\n' "${failed[@]}"; exit 1; }
