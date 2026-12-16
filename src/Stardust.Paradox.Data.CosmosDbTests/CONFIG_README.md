# Live Cosmos DB Tests

These integration tests execute against a real Cosmos DB Gremlin account using Gremlin.Net 3.4.10. The existing project targets .NET Core 2.1, so that runtime is required. No test is skipped when configuration or connectivity is missing: the run fails explicitly.

## Local configuration

Create `cosmos.connection.local.json` beside the test project:

```json
{
  "CosmosDb": {
    "ConnectionString": "AccountEndpoint=https://YOUR-ACCOUNT.documents.azure.com:443/;AccountKey=YOUR-KEY;ApiKind=Gremlin;",
    "Database": "paradox-live-tests"
  }
}
```

The file is ignored by Git, copied into the test output directory, and never copied by publishing. It is the only credential source used by the live suite; the older `appsettings` files are not used. All Gremlin and document-client connections use the same local settings. The Gremlin hostname is derived from the connection string's document endpoint.

Verify before staging changes:

```powershell
git check-ignore -v src\Stardust.Paradox.Data.CosmosDbTests\cosmos.connection.local.json
```

Never commit this file or include it in shared logs/artifacts. Rotate any key shared in chat or otherwise disclosed. Use a dedicated test account, not production.

## Isolation and cleanup

The collection fixture creates the configured database if needed and a new graph named `live-tests-<random GUID>` with partition key `/pk`. Graph creation can incur Cosmos throughput charges. Tests run serially against that graph, and each legacy test seeds its own data rather than depending on another test's execution order. Existing graphs are never used or cleared.

The fixture deletes only the graph it successfully created, including after test failures. The dedicated database remains. If the test process is forcibly terminated, inspect the dedicated test database for leftover `live-tests-*` graphs and remove only the graph belonging to that interrupted run.

Tree and parallel-save tests propagate errors instead of swallowing exceptions. Null-property regression tests cover vertices, typed edges, dynamic properties, mixed updates, repeated assignments, and parameterized/non-parameterized queries, with fresh-context reloads and server-side checks that removed properties are absent.

## Run

Run the `Stardust.Paradox.Data.CosmosDbTests` project in Visual Studio Test Explorer, or from the repository root:

```powershell
dotnet test src\Stardust.Paradox.Data.CosmosDbTests\Stardust.Paradox.Data.CosmosDbTests.csproj
```
