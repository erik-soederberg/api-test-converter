# ApiTestConverter

![CI](https://github.com/erik-soederberg/api-test-converter/actions/workflows/ci.yml/badge.svg)

## Repository structure

```
ApiTestConverter/
├─ .github/workflows/         CI: builds and tests everything on every push and pull request
├─ demo/                      Test material, not part of the tool
│  ├─ DemoApi/                A demo ticket API (tickets, users, comments) with SQLite
│  └─ collections/            Postman collections with the difficulties from Kalmar, and environments
├─ src/                       The tool
│  ├─ ApiTestConverter.Core/  All logic
│  │  ├─ Model/               The neutral model: TestSuite, TestGroup, TestRequest
│  │  └─ Sources/             Readers that turn a source format into the model
│  │     └─ Postman/          Reader for Postman collections (v2.1) and environments
│  └─ ApiTestConverter.Cli/   The command-line tool (apitest-convert)
└─ tests/
   └─ ApiTestConverter.Tests/ Unit tests for Core
      └─ Postman/             Tests for the Postman reader
```

| File                    | Purpose                                                                |
| ----------------------- | ---------------------------------------------------------------------- |
| `ApiTestConverter.slnx` | Lists all projects, so `dotnet build` builds everything at once        |
| `Directory.Build.props` | Shared settings for all projects, for example warnings as errors in CI |
| `global.json`           | Pins the .NET SDK version (10)                                         |
| `.editorconfig`         | Code style rules                                                       |
| `.gitignore`            | Files Git ignores, such as `bin/`, `obj/` and `*.db`                   |
| `.gitattributes`        | Stores line endings as LF in the repository                            |

Planned: `Core/Rules/` translates Postman checks into xUnit assertions, and `Core/Generation/` writes the xUnit project.
