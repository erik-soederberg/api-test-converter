# Starts and stops the demo API. Used by the end-to-end test and the evaluation, with "source".
# The caller sets $work, the folder for the log.

health=http://localhost:5080/api/health
api_pid=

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
