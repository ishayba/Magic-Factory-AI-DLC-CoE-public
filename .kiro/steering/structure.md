---
inclusion: always
---
# Repository structure

| Path | Purpose |
|---|---|
| `src/AidlcSync.Web/Program.cs` | configuration, auth, policies, all endpoints |
| `src/AidlcSync.Web/Parsing/` | AI-DLC parser (C# port) and org map |
| `src/AidlcSync.Web/Storage/` | `IIntentStore`, JSON and Mongo implementations |
| `src/AidlcSync.Web/Sync/` | queue, worker, Azure DevOps and Folder sync |
| `src/AidlcSync.Web/Ops/` | notifications (Teams/SMTP), daily trends, gate alerts |
| `src/AidlcSync.Web/Health/` | live component health |
| `src/AidlcSync.Web/Security/` | security headers/CSP/CSRF, audit minimization, Dev auth |
| `src/AidlcSync.Web/Lomda/` | lomda progress API and certification report |
| `src/AidlcSync.Web/wwwroot/` | portal, lomda, service worker |
| `tests/AidlcSync.Tests/` | golden and storage tests |
| `fixtures/` | sample repos in AI-DLC format + expected output. **Test data – never edit `expected/` by hand** |
| `docs/` | implementation guide, architecture, security reports, intent package |
| `aidlc/` | **this project's own AI-DLC workspace** (state, audit, artifacts). Managed by the AI-DLC runtime |

The sync engine reads only `/aidlc` at the repo root, so `fixtures/repos/**/aidlc` is never synced as real data.
