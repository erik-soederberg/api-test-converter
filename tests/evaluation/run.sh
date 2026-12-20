#!/usr/bin/env bash
# Measures the tool on the demo collection: once with the rules only, and several times with AI,
# because the AI can answer differently each time. The results are in artifacts/evaluation.
#
# Usage: bash tests/evaluation/run.sh <number of AI runs>
# The AI runs use Claude Code on this computer and count against your subscription.
set -euo pipefail

cd "$(dirname "$0")/../.."
ai_runs=${1:?give the number of AI runs, for example 5}
work=$PWD/artifacts/evaluation/$(date +%Y%m%d-%H%M%S)
collection=demo/collections/tickets.postman_collection.json
environment=demo/collections/environments/local.postman_environment.json
export APITEST_APIPASSWORD=demo-password APITEST_APIKEY=demo-api-key

source tests/e2e/demo-api.sh
mkdir -p "$work"

dotnet build src/ApiTestConverter.Cli -c Release --nologo -v quiet
dotnet build demo/DemoApi -c Release --nologo -v quiet

# The share of one kind of check in the report, for example "Converted by AI".
count() { sed -nE "s/^\| $2 +\| ([0-9]+) .*/\1/p" "$1/generated/conversion-report.md"; }

# measure <name> <extra options for convert>
measure() {
  local name=$1 dir=$work/$1 exit_code=0 start end
  shift
  mkdir -p "$dir"

  # The API is restarted before each step, so one run cannot affect the next. Only convert is timed.
  start_api
  start=$(date +%s%N)
  dotnet src/ApiTestConverter.Cli/bin/Release/net10.0/apitest-converter.dll \
    convert "$collection" -e "$environment" -o "$dir/generated" "$@" >"$dir/convert.txt" 2>&1 || exit_code=$?
  end=$(date +%s%N)
  stop_api
  [[ $exit_code == 0 ]] || { cat "$dir/convert.txt"; fail "convert failed in $name"; }

  # All tests once more, independent of the tool's own run. The exit code only says that some test failed.
  dotnet build "$dir/generated" --nologo -v quiet >"$dir/build.txt" || fail "the project from $name does not build"
  start_api
  dotnet test "$dir/generated" --no-build --nologo --logger "trx;LogFileName=results.trx" --results-directory "$dir" \
    >"$dir/test.txt" 2>&1 || true
  stop_api
  [[ -f $dir/results.trx ]] || fail "the tests from $name did not run"

  local passed tests tokens
  passed=$(grep -c '<UnitTestResult .*outcome="Passed"' "$dir/results.trx" || true)
  tests=$(grep -c '<UnitTestResult ' "$dir/results.trx" || true)
  tokens=$(sed -nE 's/^  AI: [0-9]+ requests, ([^,]+), ([0-9]+) input tokens \(([0-9]+) cached\), ([0-9]+) output tokens.*/\1 | \2 | \3 | \4/p' "$dir/convert.txt")

  printf '| %s | %s | %s | %s | %s/%s | %s | %s |\n' "$name" \
    "$(count "$dir" "Converted by rules")" "$(count "$dir" "Converted by AI")" "$(count "$dir" "Left as TODO")" \
    "$passed" "$tests" "${tokens:-- | - | - | -}" "$(awk -v ms=$(((end - start) / 1000000)) 'BEGIN { printf "%.1f", ms / 1000 }')" \
    | tee -a "$work/results.md"
}

printf '| Run | Rules | AI | TODO | Tests passed | Model | Input tokens | Cached | Output tokens | Seconds |\n| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |\n' \
  | tee "$work/results.md"

measure rules-only
for ((i = 1; i <= ai_runs; i++)); do
  measure "ai-$i" --ai claude-code --run
done

echo "Results: $work"
