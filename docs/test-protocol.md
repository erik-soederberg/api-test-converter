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
| Collection | [restful-booker.postman_collection.json](https://github.com/qasimmahmood95/postman-api-automation/blob/e5099ed0c43ea12b8204a02cb956a56e010075d9/collections/restful-booker.postman_collection.json) | [Conduit.postman_collection.json](https://github.com/err0r500/go-realworld-clean/blob/137f16f344f03dc4e3c8b5096b7b5593b234f508/api/Conduit.postman_collection.json) | |
| Environment | [production.postman_environment.json](https://github.com/qasimmahmood95/postman-api-automation/blob/e5099ed0c43ea12b8204a02cb956a56e010075d9/environments/production.postman_environment.json) | [Conduit.postman_environment.json](https://github.com/err0r500/go-realworld-clean/blob/137f16f344f03dc4e3c8b5096b7b5593b234f508/api/Conduit.postman_environment.json) | |

To download a file, open its link and choose "Download raw file". The links go to a fixed commit, so the test can
be repeated with the same files. Build C before you test A and B, and without looking at the rules or at [DIFFICULTIES.md](../demo/collections/DIFFICULTIES.md).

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

Date: 20 December 2026 (A)\
Version: `0.1.0+a36c693e474eba8aab13a6caccbafc0da7655ec6`

| | A | B | C |
| --- | --- | --- | --- |
| Newman: assertions passed / failed | 57 / 0 | | |
| Checks in the report | 57 | | |
| Converted by rules | 26 (46 %) | | |
| Left as TODO, rules only | 31 (54 %) | | |
| Builds without changes (yes/no) | yes | | |
| Tests passed / failed, rules only | 9 / 6 | | |
| Converted by AI | 12 (21 %) | | not tested |
| Left as TODO, with AI | 19 (33 %) | | not tested |
| Tests passed / failed, with AI | 8 / 7 | | not tested |
| Checks read by hand / too weak or wrong | | | |
| Minutes from empty folder to first test run | | | |

### A: what the first result shows

Newman and the report count the same number of checks, 57, so no check is lost without being reported.

| Why a check is left as TODO | Checks |
| --- | --- |
| The same check of the response time, run for each of the 15 requests. Its name is a template string | 15 |
| Compares with saved values, or has several conditions | 7 |
| JSON schema | 6 |
| Saves a variable | 2 |
| Loop | 1 |

All six failed tests have the same cause. The pre-request script that creates the test data is a TODO, so
`Create Booking with Dynamic Test Data` sends a booking without values and gets 400. The other five need the id of
that booking, and say so in their error message.

With AI, 15 requests took 6 minutes and 44 seconds, 181,028 input tokens (117,711 cached) and 42,174 output tokens.
The project built. The AI converted 12 of the 31 checks that were left:

| Why a check is still TODO with AI | Checks |
| --- | --- |
| The response time. The AI may only use the exact name of a check, and this name is computed when the script runs | 15 |
| JSON schema that is read from a collection variable. The AI is not given the value, although it is in the collection | 4 |

Fewer tests pass with AI than without, 8 instead of 9. The main cause is in the tool: `Create Booking with Dynamic
Test Data` is sent once by the fixture, and for such requests the tool does not send the pre-request script to the AI.
The booking still has no values, so the same six tests fail. The seventh, `Get Booking IDs Includes New Booking`, now
also looks for the new booking, as in Postman, and it does not exist.

When problem 8 was fixed, a second cause of the six failures was found behind it: a missing `Accept` header (problem 12).

Steps 6 and 8 were run by Claude Code with the commands above. The other steps were run by hand.

## Problems found

One row for each problem, also for small ones such as an unclear sentence.

| No. | Collection | Step | What happened | What I expected | Type (tool, guide, collection, API) | Fixed in |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | A | Before 1 | The guide sets environment variables only in PowerShell. I used Git Bash | Commands for both terminals | guide | |
| 2 | A | 4 | `convert` says 25 TODO comments, but the report lists 34 parts. One comment can cover several checks | The same number, or an explanation | tool | |
| 3 | A | 3 | 15 checks are called "(name computed by the script)" and 22 have the reason "Not recognized by the rules" | To see which check it is and why it was not converted | tool | |
| 4 | A | Before 1 | It was not clear why the folder should be outside the repository | A reason in the protocol | guide | |
| 5 | A | Before 1 | The collection had to be downloaded with commands | A file to download | guide | This protocol |
| 6 | A | 6 and 7 | The commands look complicated: long options, and a password to set by hand with `export` before the tests | To be told the exact next command, and a simpler way to give the password | tool, guide | |
| 7 | A | 7 | Nothing was shown for almost seven minutes while the AI worked | To see how far it has come | tool | |
| 8 | A | 7 | The pre-request script of a request that is sent once by the fixture is never sent to the AI. The tests that need it fail | The AI converts it | tool | Next version |
| 9 | A | 7 | The report says "The AI did not convert it either" about that script, but the AI was never asked | The real reason | tool | Next version |
| 10 | A | 7 | The AI is not given the value of a variable that holds a JSON schema, so 4 checks are left | The schema is sent with the script | tool | Next version |
| 11 | A | 7 | The AI cannot convert a check whose name is computed, so the same check is left 15 times | The check is converted once, for all requests | tool | Next version |
| 12 | A | After the fix of 8 | The API answers 418 to `Create Booking`. Postman sends `Accept: */*` with every request, and the generated project does not | The requests work as in Postman | tool | Next version |

## After fixes

Date: 23 December 2026 (A)\
Version: `0.2.0+5c401a34e409c3f38407baa3bfed289d85838c40`

| | A | B | C |
| --- | --- | --- | --- |
| Converted by rules | 41 (72 %) | | |
| Left as TODO, rules only | 16 (28 %) | | |
| Tests passed / failed, rules only | 9 / 6 | | |
| Converted by AI | 16 (28 %) | | not tested |
| Tests passed / failed, with AI | 15 / 0 | | not tested |

### A: what changed

| | 0.1.0 | 0.2.0 |
| --- | --- | --- |
| Checks converted by rules | 26 | 41 |
| Checks converted by AI | 12 | 16 |
| Checks left as TODO, with AI | 19 | 0 |
| Requests that the AI was asked about | 15 | 7 |
| Input tokens (of which cached) | 181,028 (117,711) | 50,353 (29,946) |
| Output tokens | 42,174 | 12,049 |
| Time with AI | 6 min 44 s | 1 min 58 s |
| Tests passed / failed, with AI | 8 / 7 | 15 / 0 |

Without AI, the same six tests still fail: the pre-request script that creates the test data needs the AI. With AI,
every test passes. One TODO is left in the code: the script can read values from a Newman data file, which xUnit
does not have, so the converted setup always uses the values that the script uses without such a file.

The code from the AI was read by hand. It uses `Assert.Equal` and the project's assertions, and no functions that
imitate JavaScript. The four schemas from the variable are written as one assertion per field. The date format
`yyyy-MM-dd` is checked too, which may be stricter than Postman's schema validator. The AI code has not yet been
tested against a broken API, as the demo collection was.
