# ApiTestConverter

![CI](https://github.com/erik-soederberg/api-test-converter/actions/workflows/ci.yml/badge.svg)

Converts a Postman collection into an xUnit project in C#. Rules convert everything with a clear structure.
AI can convert the scripts that the rules cannot handle, if you ask for it. What is still left becomes a TODO
comment with the original script, so nothing is lost.

- [User guide](#user-guide)
- [For developers](#for-developers)

## User guide

### What you need

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- A Postman collection, exported as a file (Collection v2.1), and preferably its environment
- Only for AI: [Claude Code](https://claude.com/claude-code), signed in to your account, or access to Anthropic's API

### 1. Install

The tool is not published, so it is built from this repository. Run in the repository folder:

```powershell
dotnet pack src/ApiTestConverter.Cli -c Release
dotnet tool install --global ApiTestConverter --source ./artifacts/package
```

Open a new terminal and check that it works:

```powershell
apitest-converter --version
```

To update, run `dotnet tool uninstall --global ApiTestConverter` and then the two commands above again.

### 2. Export from Postman

Export the collection and the environment as JSON files. Put them in an empty folder and open a terminal there.
The examples below call them `my-collection.json` and `my-environment.json`.

The files can contain passwords. Do not commit them to Git before you have checked.

### 3. See what can be converted

```powershell
apitest-converter analyze my-collection.json
```

This shows how many checks the rules can convert, and why the rest cannot be converted. It writes no files,
sends nothing to the API and uses no AI.

### 4. Convert

```powershell
apitest-converter convert my-collection.json -e my-environment.json -o MyTests
```

The folder `MyTests` is now an xUnit project. Read `MyTests/conversion-report.md` to see what is left to do.

The command also lists the environment variables to set before you run the tests. Secrets are never written to
the project.

### 5. Run the tests

Set the variables that the command listed, for example:

```powershell
$env:APITEST_APIPASSWORD = "the password"
dotnet test MyTests
```

The tests send real requests to the API in your environment, and can create, change and delete data there,
just as the collection does in Postman.

A test can fail for three reasons: the API is wrong, a variable is missing, or a script before the request was
not converted. The report shows the last kind as "Pre-request script" under "Left as TODO".

### 6. Let AI convert the rest

```powershell
apitest-converter convert my-collection.json -e my-environment.json -o MyTests-ai --ai claude-code
```

The AI is only asked about requests where the rules left something. The answers are built, and one that does not
build is tried once more. If it still fails it stays as TODO.

Add `--run` to also run the tests, so that answers that build but do not work are found. Set the environment
variables first, and only use it against an API where the requests may be sent.

Code from the AI is marked with `// Converted by AI. Review it against the Postman script.` Read it before you trust it.

**What is sent to the AI:** the scripts that were not converted, and the generated test. Credentials that the tool
recognizes are masked, but other test data, such as names, is not. Values of variables are not sent, except a JSON
schema that a script reads from a variable that is not secret. With `--run`, parts of the API's responses can be
sent too. Do not use AI if the collection holds data that must not leave your organization.

### Options for convert

| Option                     | Meaning                                                                  |
| -------------------------- | ------------------------------------------------------------------------ |
| `-e`, `--environment`      | Environment file. Repeat for more; the first one is the default          |
| `-o`, `--output`           | Output folder                                                            |
| `--force`                  | Write into the output folder even if it is not empty. Replaces files with the same name |
| `--ai claude-code`         | Use Claude Code on this computer, with your subscription                 |
| `--ai api`                 | Use Anthropic's API, paid per use. Sign in with `ant auth login` or set `ANTHROPIC_API_KEY` |
| `--run`                    | With `--ai`: also run the tests                                          |
| `--model`                  | With `--ai`: choose the Claude model                                     |

To run the tests against another environment, convert with several `-e` and set `APITEST_ENVIRONMENT` to one of
the names that the command lists.

### What is not supported

- Reading directly from Postman: only exported files
- OAuth 2.0: only Basic, Bearer and API key
- File uploads in the request body
- `setNextRequest`: the tests always run in the collection's order
- Replacing hard-coded URLs: they are flagged in the report under "To look at"

### Try it with the demo

The repository has a demo API and a collection for it. Start the API in one terminal, in the repository folder:

```powershell
dotnet run --project demo/DemoApi
```

Then, in another terminal in the same folder:

```powershell
apitest-converter convert demo/collections/tickets.postman_collection.json -e demo/collections/environments/local.postman_environment.json -o artifacts/demo
$env:APITEST_APIPASSWORD = "demo-password"
$env:APITEST_APIKEY = "demo-api-key"
dotnet test artifacts/demo
```

11 of 12 tests pass. `Add_comment_to_new_ticket` fails, because it needs a ticket that a script creates, and the
rules cannot convert that script. With `--ai claude-code`, all 12 have passed in our [measurements](docs/results.md).

## For developers

```
ApiTestConverter/
├─ .github/workflows/         CI: builds and tests everything on every push to main and pull request
├─ demo/                      Test material, not part of the tool
│  ├─ DemoApi/                A demo ticket API (tickets, users, comments) with SQLite
│  └─ collections/            Postman collection with the difficulties from Kalmar, and environments
├─ docs/                      Results of the evaluation
├─ src/                       The tool
│  ├─ ApiTestConverter.Core/  All logic
│  │  ├─ Model/               The neutral model: TestSuite, TestGroup, TestRequest
│  │  ├─ Sources/             Readers that turn a source format into the model
│  │  ├─ Rules/               Convert Postman scripts without AI
│  │  ├─ Generation/          Writes the xUnit project
│  │  ├─ Ai/                  Asks the AI about the rest, builds, runs and retries
│  │  └─ Reporting/           The conversion report
│  └─ ApiTestConverter.Cli/   The command-line tool (apitest-converter)
└─ tests/
   ├─ ApiTestConverter.Tests/ Unit tests for Core
   ├─ e2e/                    The whole flow against the demo API, and the packaged tool
   └─ evaluation/             The measurements in docs/results.md
```

```bash
dotnet test                  # Unit tests
bash tests/e2e/run.sh        # The whole flow. Needs curl and Newman, and port 5080 free
bash tests/e2e/package.sh    # Installs and tries the packaged tool in a temporary folder
```
