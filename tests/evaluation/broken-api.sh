#!/usr/bin/env bash
# Are the converted checks as strict as the Postman checks? Breaks copies of the demo API in different ways,
# and compares which checks fail in Postman (Newman) and in each generated project.
# Uses no AI: it tests the projects that tests/evaluation/run.sh has generated.
#
# Usage: bash tests/evaluation/broken-api.sh artifacts/evaluation/<time>
set -euo pipefail

cd "$(dirname "$0")/../.."
runs=$(cd "${1:?give a result folder from tests/evaluation/run.sh}" && pwd)
work=$runs/broken-api
parallel=4
export APITEST_APIPASSWORD=demo-password APITEST_APIKEY=demo-api-key

source tests/e2e/demo-api.sh

# name|what is wrong|sed command for Program.cs
faults=(
  "none|Nothing (control)|"
  "filter|The status filter is ignored|s/t\.Status == status/true/"
  "order|Tickets are sorted oldest first|s/OrderByDescending(t => t\.CreatedAt)/OrderBy(t => t.CreatedAt)/"
  "count|One comment is missing|s/OrderBy(c => c\.Id)\.ToListAsync/OrderBy(c => c.Id).Take(1).ToListAsync/"
  "author|Comments have no authorId|s/OrderBy(c => c\.Id)\.ToListAsync/OrderBy(c => c.Id).Select(c => new { c.Id, c.Text }).ToListAsync/"
  "role|User has an unknown role|s/Results\.Ok(user)/Results.Ok(new { user.Id, user.Name, Role = \"Boss\" })/"
  "id-type|User id is text|s/Results\.Ok(user)/Results.Ok(new { Id = user.Id.ToString(), user.Name, user.Role })/"
  "ticket|Comment is saved on the wrong ticket|s/TicketId = id,/TicketId = 1,/"
)

# Every fault has its own copy of the API, port and database, so they can run at the same time.
test_fault() {
  local name=$1 change=$2 port=$3 dir=$work/$1
  local api=$dir/api url=http://localhost:$3
  pid= # Not local: the trap below runs when the function has ended. Each fault has its own subshell.
  trap '[[ -z $pid ]] || kill "$pid" 2>/dev/null || true' EXIT

  mkdir -p "$api"
  cp Directory.Build.props demo/DemoApi/*.cs demo/DemoApi/*.csproj demo/DemoApi/appsettings.json "$api"
  if [[ -n $change ]]; then
    sed -i "$change" "$api/Program.cs"
    ! cmp -s "$api/Program.cs" demo/DemoApi/Program.cs || { echo "the change \"$name\" did nothing"; return 1; }
  fi
  dotnet build "$api" -c Release --nologo -v quiet -o "$dir/bin"

  # Restarted before each run, because the runs change the data.
  restart() {
    if [[ -n $pid ]]; then
      kill "$pid" 2>/dev/null || true
      wait "$pid" 2>/dev/null || true
    fi
    (cd "$dir/bin" && exec dotnet DemoApi.dll --urls "$url") >>"$dir/api.log" 2>&1 &
    pid=$!
    for _ in {1..60}; do
      if curl --silent --fail --output /dev/null --max-time 2 "$url/api/health"; then return; fi
      sleep 0.5
    done
    echo "the API with the fault \"$name\" did not start"
    return 1
  }

  restart
  newman run demo/collections/tickets.postman_collection.json \
    -e demo/collections/environments/local.postman_environment.json --env-var "baseUrl=$url" \
    --reporters json --reporter-json-export "$dir/postman.json" >/dev/null 2>&1 || true
  [[ -f $dir/postman.json ]] || { echo "Newman did not run"; return 1; }

  local project
  for project in "$runs"/*/generated; do
    local run
    run=$(basename "$(dirname "$project")")
    restart
    APITEST_BASEURL=$url dotnet test "$project"/bin/Debug/net10.0/*.Tests.dll \
      --logger "trx;LogFileName=$run.trx" --results-directory "$dir" >/dev/null 2>&1 || true
    [[ -f $dir/$run.trx ]] || { echo "the tests from $run did not run"; return 1; }
  done
}

rm -rf "$work"
mkdir -p "$work"

# The health check has a hard-coded URL, so the ordinary API must run too.
dotnet build demo/DemoApi -c Release --nologo -v quiet
start_api

jobs_started=()
for i in "${!faults[@]}"; do
  IFS='|' read -r name _ change <<<"${faults[$i]}"
  while (($(jobs -rp | wc -l) > parallel)); do sleep 0.2; done # One more: the ordinary API is a job too.
  (test_fault "$name" "$change" $((5100 + i))) >"$work/$name.log" 2>&1 &
  jobs_started+=("$!|$name")
done
# All jobs are waited for, also when one fails, so that no copy of the API is left running.
failed=
for job in "${jobs_started[@]}"; do
  wait "${job%%|*}" || { cat "$work/${job#*|}.log"; failed+=" ${job#*|}"; }
done
stop_api
[[ -z $failed ]] || fail "could not be tested:$failed"

printf '%s\n' "${faults[@]}" | node tests/evaluation/compare-broken-api.js "$work" | tee "$work/results.md"
