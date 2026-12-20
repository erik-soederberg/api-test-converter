# Results on the demo collection

Measured on 20 December 2026 with commit `7c951f1`, Claude Code 2.1.316 and the model `claude-opus-5-5`.

The demo collection has 12 requests and 29 checks. It is built from the difficulties found in Kalmar's
collections (see [DIFFICULTIES.md](../demo/collections/DIFFICULTIES.md)).

## Rules only, and rules with AI

| | Rules only | Rules + AI (5 runs) |
| --- | --- | --- |
| Checks converted by rules | 25 of 29 (86 %) | 25 of 29 (86 %) |
| Checks converted by AI | 0 | 4 of 29 (14 %) in every run |
| Checks left as TODO | 4 | 0 in every run |
| Other parts left as TODO | 2 | 1 in every run (`setNextRequest`) |
| Generated tests that pass | 11 of 12 | 12 of 12 in every run |

The test that fails with rules only is `Add comment to new ticket`. Its checks are converted, but a script
that sends a request of its own, to create the ticket, is not.

## Each run

| Run | Rules | AI | TODO | Tests passed | Input tokens | Of which cached | Output tokens | Seconds |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Rules only | 25 | 0 | 4 | 11/12 | - | - | - | 0.4 |
| AI 1 | 25 | 4 | 0 | 12/12 | 22,411 | 12,177 | 4,060 | 49.8 |
| AI 2 | 25 | 4 | 0 | 12/12 | 22,409 | 19,979 | 2,524 | 37.6 |
| AI 3 | 25 | 4 | 0 | 12/12 | 22,404 | 19,979 | 2,083 | 33.5 |
| AI 4 | 25 | 4 | 0 | 12/12 | 22,406 | 19,979 | 2,750 | 38.6 |
| AI 5 | 25 | 4 | 0 | 12/12 | 22,413 | 19,979 | 2,471 | 37.4 |
| AI, mean | 25 | 4 | 0 | 12/12 | 22,409 | 18,419 | 2,778 | 39.4 |

The AI is asked about 4 of the 12 requests. The seconds are for the whole `convert` command. With AI that
includes building the project and running its tests, so the two times are not directly comparable.

## Are the converted checks as strict as in Postman?

A test that passes can still check too little. Therefore the demo API was broken in seven ways, one at a time,
and the checks that failed in Postman (Newman) were compared with those that failed in each generated project.
The faults were chosen to be found by the parts that the AI converts.

| Fault in the API | Check that fails in Postman | Same checks fail, rules + AI |
| --- | --- | --- |
| None (control) | None | 5 of 5 runs |
| The status filter is ignored | Only open tickets | 5 of 5 runs |
| Tickets are sorted oldest first | Sorted newest first | 5 of 5 runs |
| One comment is missing | Ticket 1 has two comments with authors | 5 of 5 runs |
| Comments have no `authorId` | Ticket 1 has two comments with authors | 5 of 5 runs |
| User has an unknown role | User matches schema | 5 of 5 runs |
| User id is text instead of a number | User matches schema | 5 of 5 runs |
| Comment is saved on the wrong ticket | Comment belongs to the setup ticket; Ticket 1 has two comments with authors | 5 of 5 runs |

With rules only, the result differs from Postman for every row: the checks that find these faults are TODO, and
`Add comment to new ticket` fails even when the API is correct.

## Each difficulty

| ID | Difficulty | Result |
| --- | --- | --- |
| D1 | Several checks on one request | Rule |
| D2 | Pre-request script that sets a variable | Rule |
| D3 | Pre-request script that sends its own request | AI |
| D4 | Variables saved by earlier requests | Rule |
| D5 | Line breaks in expected text | Rule |
| D6 | Very long expected response | Rule |
| D7 | Hard-coded URL | Flagged in the report, not replaced |
| D8 | Different auth per level | Rule |
| D9 | Script logic: helper function, loop, lodash | AI |
| D10 | `setNextRequest` controls the run order | TODO |
| D11 | Legacy syntax | Rule |
| D12 | JSON schema validation | AI |
| D13 | Response time | Rule |
| D14 | Headers | Rule |
| D15 | Secrets in environments | Rule |

## First analysis (draft)

- The rules convert most checks, always in the same way and without cost. What they leave is script logic.
- The AI converted the rest in every run. The code differed between the runs, but not what it checks.
  The first run, for example, has a much longer date comparison than the others.
- Counting converted checks is not enough. With rules only, all checks of `Add comment to new ticket` are
  converted, and the test still fails because the setup is missing.

## What the results do not show

- **How the tool works on other collections.** The demo collection was made together with the tool, from
  difficulties that were already known. The share for another collection can be much lower.
- **How often the AI is wrong.** Five runs of the same four requests show that the result is stable here.
  They are too few to give an error rate, and no answer needed a second attempt as far as the token counts show.
- **All kinds of faults.** Only seven faults were tried, and they were chosen with knowledge of how the tool works.
- **What it costs through the API.** The runs used a Claude subscription.

## How to repeat it

```bash
bash tests/evaluation/run.sh 5                               # Converts and runs the tests. Uses AI
bash tests/evaluation/broken-api.sh artifacts/evaluation/<time>   # Compares with Postman. Uses no AI
```

The scripts need the .NET SDK, curl, Newman and, for the AI runs, Claude Code with a signed-in account.
The AI can answer differently the next time, so the numbers can change.
