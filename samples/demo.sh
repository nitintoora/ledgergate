#!/usr/bin/env bash
# End-to-end demo with no Azure needed: mock Azure OpenAI -> Ledgergate -> OpenAI Python SDK.
# Run from the repository root:  ./samples/demo.sh
# Exits non-zero if the sample fails or the gateway did not write one audit event per call.
set -euo pipefail

cd "$(dirname "$0")/.."
GATEWAY_PORT="${GATEWAY_PORT:-8080}"
MOCK_PORT="${MOCK_PORT:-5100}"
WORK="$(mktemp -d)"
PIDS=()

cleanup() {
  for pid in "${PIDS[@]}"; do kill "$pid" 2>/dev/null || true; done
  rm -rf "$WORK"
}
trap cleanup EXIT

wait_for() {
  local url="$1" name="$2"
  for _ in $(seq 1 60); do
    if curl -s -o /dev/null "$url"; then return 0; fi
    sleep 0.5
  done
  echo "$name did not start; its output was:" >&2
  cat "$WORK/$name.log" >&2
  exit 1
}

echo "==> Building"
dotnet build --configuration Release --nologo --verbosity quiet

echo "==> Starting the mock Azure OpenAI on port $MOCK_PORT"
MOCK_API_KEY=demo-upstream-key \
  dotnet tools/MockAzureOpenAI/bin/Release/net10.0/MockAzureOpenAI.dll --urls "http://127.0.0.1:$MOCK_PORT" \
  > "$WORK/mock.log" 2>&1 &
PIDS+=($!)
wait_for "http://127.0.0.1:$MOCK_PORT/" mock

echo "==> Starting Ledgergate on port $GATEWAY_PORT"
Ledgergate__Upstream__Endpoint="http://127.0.0.1:$MOCK_PORT/" \
Ledgergate__Upstream__ApiKey=demo-upstream-key \
Logging__LogLevel__Default=Warning \
  dotnet src/Ledgergate.Gateway/bin/Release/net10.0/Ledgergate.Gateway.dll --urls "http://127.0.0.1:$GATEWAY_PORT" \
  > "$WORK/gateway.log" 2>&1 &
PIDS+=($!)
wait_for "http://127.0.0.1:$GATEWAY_PORT/healthz" gateway

echo "==> Installing the OpenAI Python SDK"
python3 -m venv "$WORK/venv"
"$WORK/venv/bin/pip" install --quiet --disable-pip-version-check -r samples/python/requirements.txt

echo "==> Running samples/python/chat.py"
echo
LEDGERGATE_URL="http://127.0.0.1:$GATEWAY_PORT/v1" "$WORK/venv/bin/python" samples/python/chat.py
sleep 1

echo "==> Audit events written by Ledgergate (one per call)"
grep '^{"eventId"' "$WORK/gateway.log" || true
count="$(grep -c '^{"eventId"' "$WORK/gateway.log" || true)"

if [ "$count" -ne 3 ]; then
  echo "Expected 3 audit events, found $count. Gateway output:" >&2
  cat "$WORK/gateway.log" >&2
  exit 1
fi
if grep -q demo-upstream-key "$WORK/gateway.log"; then
  echo "The upstream key appeared in the gateway output." >&2
  exit 1
fi
echo
echo "OK: 3 calls, 3 audit events, upstream key not in the output."
