---
inclusion: always
---
# Tech stack and conventions

- Server: ASP.NET Core minimal APIs, `net10.0` (net8/9 allowed), hosted in IIS (in-process). C# nullable enabled.
- Front end: two **self-contained single HTML files** – `wwwroot/index.html` (portal) and `wwwroot/lomda/index.html` (lomda).
  No frameworks, no build step, no external resources (CSP `default-src 'self'`). Keep it that way.
- Storage behind `IIntentStore`: `JsonIntentStore` (default) or `MongoIntentStore`, chosen by `Storage:Provider`.
  Any new storage need goes into the interface and **both** implementations.
- Azure DevOps Server REST api-version 7.0, auth Windows (app pool identity) or PAT.
- Auth: Entra ID (OIDC, App Role `AidlcPortal.Admin`) or Windows. `Dev` mode only in Development + loopback.
- Parser parity: `Parsing/AidlcParser.cs` must produce exactly what the portal's JavaScript parser produces.
  `tests/AidlcSync.Tests/GoldenTests.cs` against `fixtures/expected/portal-data.json` must pass before any other change is accepted.
- NuGet: exact versions + `packages.lock.json`. No new package without CoE approval.
- Comments and user-facing messages in Hebrew; identifiers in English.
- Run locally: `dotnet run --launch-profile "Local (fixtures)"` → http://localhost:5080 (Folder source, Dev auth).
