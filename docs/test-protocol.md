# Test protocol: the tool on collections it was not built for

The demo collection was written together with the rules, so a good result there says little about other
collections. Here the installed tool is tested on three more, by a person who follows the
[user guide](../README.md#user-guide).

## Rules for the test

1. Install the tool from the guide. Do not use `dotnet run`.
2. Write down the first result for each collection **before** anything in the tool is changed.
3. Do not edit the collections or the generated code. If you must edit something to continue, write down what.
4. If the guide is not enough, write that down before you look in the code or ask someone.
5. After fixes, test again with a new version and fill in the "After" table. Keep the first result.

## The collections

| | A: Restful Booker | B: Conduit (RealWorld) | C: Own collection |
| --- | --- | --- | --- |
| Why | Modern scripts, small enough to read by hand | Many checks in the older `tests["..."] = ` style | Made like a normal user would, in Postman |
| Requests | 15 | 31 | 5 to 10 |
| Checks in the scripts | 42, and 1 that runs for every request | 393 | |
| API | Public practice API | Must run locally, see below | |
| Licence | MIT | MIT | Own |
| Source | [qasimmahmood95/postman-api-automation](https://github.com/qasimmahmood95/postman-api-automation/tree/e5099ed0c43ea12b8204a02cb956a56e010075d9) | [err0r500/go-realworld-clean](https://github.com/err0r500/go-realworld-clean/tree/137f16f344f03dc4e3c8b5096b7b5593b234f508) | |
| Collection | `collections/restful-booker.postman_collection.json` | `api/Conduit.postman_collection.json` | |
| Environment | `environments/production.postman_environment.json` | `api/Conduit.postman_environment.json` | |

The links go to a fixed commit, so the test can be repeated with the same files. Build C before you test A and B,
and without looking at the rules or at [DIFFICULTIES.md](../demo/collections/DIFFICULTIES.md).

### The API for B

The environment file points to an old public address, so change `apiUrl` in a copy of it to the local API. This is
the only allowed edit. It has not been tested yet that the API in the repository starts and gives a good result in
Newman. If it does not, do steps 1, 3, 4, 5 and 7, and write "not run" for the tests.

## Steps for each collection

Use an empty folder outside the repository. Replace the file names with the real ones.

| Step | Command | Write down |
| --- | --- | --- |
| 1. Version | `apitest-converter --version` | The whole line |
| 2. Postman's result | `newman run collection.json -e environment.json` | Assertions: passed and failed |
| 3. Analyze | `apitest-converter analyze collection.json` | Checks converted by rules, and the reasons for the rest |
| 4. Convert | `apitest-converter convert collection.json -e environment.json -o Rules` | Checks converted and left as TODO |
| 5. Build | `dotnet build Rules` | Errors and warnings |
| 6. Run | `dotnet test Rules` | Tests passed and failed |
| 7. Convert with AI (A and B only) | `apitest-converter convert collection.json -e environment.json -o WithAi --ai claude-code` | Checks converted by AI and left as TODO, seconds |
| 8. Run | `dotnet test WithAi` | Tests passed and failed |

Set the environment variables that step 4 lists before step 6. If a check fails in Newman too, the fault is not in
the conversion. A check that passes in Newman but fails in the generated project must be explained.

Read at least five converted checks in each project and compare them with the Postman scripts. A test can pass
because it checks too little.

## First result

Date:
Version:

| | A | B | C |
| --- | --- | --- | --- |
| Newman: assertions passed / failed | | | |
| Checks in the report | | | |
| Converted by rules | | | |
| Left as TODO, rules only | | | |
| Builds without changes (yes/no) | | | |
| Tests passed / failed, rules only | | | |
| Converted by AI | | | not tested |
| Left as TODO, with AI | | | not tested |
| Tests passed / failed, with AI | | | not tested |
| Checks read by hand / too weak or wrong | | | |
| Minutes from empty folder to first test run | | | |

## Problems found

One row for each problem, also for small ones such as an unclear sentence.

| No. | Collection | Step | What happened | What I expected | Type (tool, guide, collection, API) | Fixed in |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | | | | | | |

## After fixes

Date:
Version:

| | A | B | C |
| --- | --- | --- | --- |
| Converted by rules | | | |
| Left as TODO, rules only | | | |
| Tests passed / failed, rules only | | | |
| Converted by AI | | | not tested |
| Tests passed / failed, with AI | | | not tested |
