#!/usr/bin/env bash
# Tests the packaged tool as a user gets it: packs it, installs it in a temporary folder, and uses it
# outside the repository. The tools that are installed on the computer are not changed.
#
# Usage: bash tests/e2e/package.sh
set -euo pipefail

cd "$(dirname "$0")/../.."
root=$PWD
collection=$root/demo/collections/tickets.postman_collection.json
temp=$(mktemp -d)
trap 'rm -rf "$temp"' EXIT

dotnet pack src/ApiTestConverter.Cli -c Release --nologo -v quiet
dotnet tool install ApiTestConverter --tool-path "$temp/tools" --source "$root/artifacts/package" --no-http-cache

cd "$temp"
tools/apitest-converter --version
tools/apitest-converter analyze "$collection" >report.md
grep -E '^\| Converted by rules +\| [1-9]' report.md
tools/apitest-converter convert "$collection" -e "$root/demo/collections/environments/local.postman_environment.json" -o generated
dotnet build generated --nologo -v quiet

echo "OK: the packaged tool works."
