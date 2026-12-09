---
inclusion: always
---
# Security rules (from the penetration test of 9.12.2026)

Do not weaken any of these without an explicit, recorded architecture decision:

1. Output encoding: every value from repos, server or users goes through `esc()` (portal/lomda) or `textContent`. Never raw `innerHTML` with data.
2. CSV export: neutralize cells starting with `= + - @`, TAB, CR. Markdown export: encode `& < >` and `|`.
3. State-changing requests (POST/PUT/DELETE) under `/api` and `/lomda/api` require header `X-Aidlc-Client: 1` (except `/api/webhooks`). No CORS.
4. Redirects and links: local path only – starts with `/`, not `//` or `/\`; or `https://`.
5. Admin endpoints: policy `Admin` + rate limit. Validate types, ranges and lengths server-side.
6. `/api/files` returns audit files minimized by `AuditFilter`. `/api/health` details only for admins.
7. Secrets only in environment variables. Webhook secret ≥ 32 chars. Never commit `appsettings.*.local.json`, `App_Data/org-map.json`, `App_Data/portal-data*.json`.
8. Service worker: read-only allowlist, 7-day max age, cleared on logout. Never cache admin, auth, health, `/api/me` or lomda progress.
9. No external scripts, fonts or images in `wwwroot`.
10. Any new endpoint or data field: update the architecture document (data inventory, threat model) in the same change, if the repo has one.
