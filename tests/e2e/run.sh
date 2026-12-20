#!/usr/bin/env bash
# End-to-end test: demo API -> Postman collection -> generated xUnit project -> dotnet test.
# Runs without AI, so the result is the same every time and no key is needed.
#
# Usage: bash tests/e2e/run.sh     (needs the .NET SDK, curl and newman)
set -euo pipefail

cd "$(dirname "$0")/../.."
root=$PWD
work=$root/artifacts/e2e
collection=demo/collections/tickets.postman_collection.json
environment=demo/collections/environments/local.postman_environment.json
health=http://localhost:5080/api/health
api_pid=

step() { printf '\n== %s\n' "$*"; }
fail() { printf 'FAILED: %s\n' "$*" >&2; exit 1; }

stop_api() {
  if [[ -n $api_pid ]]; then
    kill "$api_pid" 2>/dev/null || true
    wait "$api_pid" 2>/dev/null || true
    api_pid=
  fi
}
trap stop_api EXIT

# The API recreates its database on start, so every start gives the same data.
start_api() {
  # Otherwise the tests could run against an old version of the API.
  if curl --silent --output /dev/null --max-time 2 "$health"; then
    fail "something is already running on port 5080; stop it first"
  fi

  (cd demo/DemoApi/bin/Release/net10.0 && exec dotnet DemoApi.dll) >>"$work/api.log" 2>&1 &
  api_pid=$!

  for _ in {1..60}; do
    if curl --silent --fail --output /dev/null --max-time 2 "$health"; then
      return
    fi
    if ! kill -0 "$api_pid" 2>/dev/null; then
      break
    fi
    sleep 0.5
  done

  cat "$work/api.log"
  fail "the demo API did not start"
}

rm -rf "$root/artifacts/e2e"
mkdir -p "$work"

step "Build the tool and the demo API"
dotnet build src/ApiTestConverter.Cli -c Release --nologo -v quiet
dotnet build demo/DemoApi -c Release --nologo -v quiet

step "Run the Postman collection with Newman"
start_api
newman run "$collection" -e "$environment" --color off || fail "the Postman collection does not pass, so the API or the collection is wrong"
stop_api

step "Convert the collection"
dotnet run --project src/ApiTestConverter.Cli -c Release --no-build -- \
  convert "$collection" -e "$environment" -o "$work/generated" | tee "$work/convert.txt"

step "Analyze must give the same report as convert"
dotnet run --project src/ApiTestConverter.Cli -c Release --no-build -- analyze "$collection" >"$work/analyze.md"
diff --strip-trailing-cr -u "$work/analyze.md" "$work/generated/conversion-report.md" || fail "analyze and convert do not agree"

step "Build the generated project"
dotnet build "$work/generated" --nologo -v quiet

step "Run the generated tests"
start_api
# The exit code is ignored here: one test is expected to fail. The comparison below decides.
APITEST_APIPASSWORD=demo-password APITEST_APIKEY=demo-api-key \
  dotnet test "$work/generated" --no-build --nologo \
  --logger "trx;LogFileName=results.trx" --results-directory "$work" || true
stop_api
[[ -f $work/results.trx ]] || fail "the generated tests did not run"

step "Compare with expected-results.txt"
{
  grep -o 'Postman checks:.*' "$work/convert.txt"
  grep '<UnitTestResult ' "$work/results.trx" \
    | sed -E 's/.* testName="([^"]*)".* outcome="([^"]*)".*/\2 \1/' \
    | LC_ALL=C sort
} >"$work/actual-results.txt"

diff --strip-trailing-cr -u tests/e2e/expected-results.txt "$work/actual-results.txt" \
  || fail "the result has changed. If the change is an improvement, update tests/e2e/expected-results.txt"
cat "$work/actual-results.txt"
echo
echo "OK: the result is the expected one."
