# Demo collections: difficulties

`tickets.postman_collection.json` reproduces the problems found when converting Kalmar Municipality's Postman tests. Each request is tagged with the difficulties it contains (D1–D15). The table says what ApiTestConverter is expected to do with each one. It is used for the end-to-end test and the evaluation.

All 29 assertions pass in Postman/Newman against an API that follows the contract below.

## Difficulties

| ID | Difficulty (from Kalmar) | Request | Expected conversion |
|----|--------------------------|---------|---------------------|
| D1 | Several `pm.test` on one request became several tests, each sending its own request | Get ticket by id; Add comment to new ticket | **Rule:** one test, all checks in `Assert.Multiple` |
| D2 | Pre-request script that sets a variable | Create ticket | **Rule** for `pm.variables.set` with constants and `Date.now()`; **AI** if the value is computed in another way |
| D3 | Pre-request script that sends its own setup request (`pm.sendRequest`) | Add comment to new ticket | **AI:** setup code on a shared setup connection; must run once per test, not once per check |
| D4 | Requests that depend on variables saved by earlier requests (run order matters) | Get token → all; Create ticket → Close / Delete | **Rule** for `collectionVariables.set` from the response: the fixture sends the earlier request once, the first time a test needs its value, and tests run in Postman order |
| D5 | Line breaks: response uses `\r\n`, expected text broke when files were exported | Export ticket as text | **Rule:** compare with line breaks normalized |
| D6 | Very long expected response, hard to read | List all users | **Rule:** formatted constant, compared by content with `JsonAssert` |
| D7 | Tests pointing at the wrong environment (hard-coded URL) | Health check | **Rule:** replace with `BaseUrl`, flag it in the `analyze` report |
| D8 | Different auth per level: Basic on a request, Bearer on the collection, API key on a folder | Get token; collection; Users folder | **Rule:** `AuthHandler` set up from the collection; credentials from environment variables |
| D9 | Script logic: helper function, loop, lodash `_.every` | List open tickets | **AI** |
| D10 | `postman.setNextRequest` controls the run order | Delete created ticket | **TODO** with the original script |
| D11 | Legacy syntax: `tests[...] = ...`, `responseCode`, `responseBody` | Health check | **Rule** |
| D12 | JSON schema validation (`to.have.jsonSchema`) | Get user 3 | **AI**, or **TODO** if no schema library is used |
| D13 | Response time check | List open tickets | **Rule** |
| D14 | Header checks | List open tickets; Create ticket | **Rule** |
| D15 | Secrets stored in environments | `apiPassword`, `apiKey` (type `secret`) | **Rule:** placeholders in `appsettings`, real values from environment variables |

The environment **Demo - Test** has a different `baseUrl` (port 5081). With it selected, *Health check* still calls port 5080, which reproduces D7.

## API contract for the demo API

Base URL: `http://localhost:5080`. JSON uses camelCase (the ASP.NET Core default).

| Method | Route | Auth | Response |
|--------|-------|------|----------|
| GET | `/api/health` | none | 200, `text/plain`, `Healthy` |
| POST | `/api/auth/token` | Basic `demo` / `demo-password` | 200, `{ "access_token", "token_type": "Bearer", "expires_in": 3600 }` |
| GET | `/api/tickets?status=` | Bearer | 200, tickets filtered by status, newest `createdAt` first |
| POST | `/api/tickets` | Bearer | 201, `Location` header, the new ticket with `status: "Open"` |
| GET | `/api/tickets/{id}` | Bearer | 200, ticket |
| PATCH | `/api/tickets/{id}/status` | Bearer | 200, the updated ticket |
| DELETE | `/api/tickets/{id}` | Bearer | 204 |
| GET | `/api/tickets/{id}/export` | Bearer | 200, `text/plain`, lines ending in `\r\n` (see below) |
| GET | `/api/tickets/{id}/comments` | Bearer | 200, comments for the ticket |
| POST | `/api/tickets/{id}/comments` | Bearer | 201, the new comment including `ticketId` |
| GET | `/api/users` | Header `X-Api-Key: demo-api-key` | 200, all users |
| GET | `/api/users/{id}` | Header `X-Api-Key: demo-api-key` | 200, user |

Ticket: `{ id, title, status, createdAt, assigneeId }`. Comment: `{ id, ticketId, authorId, text, createdAt }`. User: `{ id, name, role }`.

Export format for ticket 1 (each line ends with `\r\n`):

```
Ticket 1
Title: Printer on floor 3 is jammed
Status: Open
Assignee: Lina Berg
```

### Seed data (must be exact, the tests depend on it)

Users:

| id | name | role |
|----|------|------|
| 1 | Anna Lund | Admin |
| 2 | Lina Berg | Technician |
| 3 | Omar Haddad | Technician |
| 4 | Sara Nilsson | Technician |
| 5 | Johan Ek | Requester |
| 6 | Maria Svensson | Requester |
| 7 | Ali Karimi | Requester |
| 8 | Eva Holm | Manager |

Tickets:

| id | title | status | createdAt | assigneeId |
|----|-------|--------|-----------|------------|
| 1 | Printer on floor 3 is jammed | Open | 2026-11-02T08:15:00Z | 2 |
| 2 | VPN drops every hour | Open | 2026-11-05T13:40:00Z | 3 |
| 3 | New laptop for Johan | Closed | 2026-10-20T09:00:00Z | 4 |
| 4 | Projector in room B12 has no signal | Open | 2026-11-10T07:30:00Z | 2 |
| 5 | Reset password for Maria | Closed | 2026-10-28T15:05:00Z | 3 |
| 6 | Teams camera not detected | InProgress | 2026-11-12T10:20:00Z | 4 |

Comments:

| id | ticketId | authorId | text | createdAt |
|----|----------|----------|------|-----------|
| 1 | 1 | 5 | The printer shows error E04. | 2026-11-02T08:20:00Z |
| 2 | 1 | 2 | Ordered a new fuser unit. | 2026-11-02T10:05:00Z |
| 3 | 2 | 6 | Happens on both Wi-Fi and cable. | 2026-11-05T14:00:00Z |

Ticket 1 must keep exactly two comments and status `Open`. The collection never changes it, so the collection can be run any number of times.
