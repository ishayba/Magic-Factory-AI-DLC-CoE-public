---
inclusion: always
---
# Product: "מפעל הקסם" AI-DLC CoE (Unified Portal AI-DLC)

Internal portal of the AI-DLC Center of Excellence. It reads `aidlc-state.md` and `audit/*.md`
from every repo in Azure DevOps Server (on-prem), and shows: production line, timeline, where time goes,
executive view (T2M, blockers, benefits, costs, trends), live architecture health, admin, and the AI-DLC lomda.

- Users: developers, team leads, senior management (read); CoE admins (edit settings).
- UI language: Hebrew, RTL, WCAG 2.1 AA (Israeli standard IS 5568). Every user-facing string in Hebrew.
- Read-only toward Azure DevOps. Never writes to repos. Never sends code or data to AI services.
- Every page and export carries the data classification line from `CONFIG.notice`: "לשימוש פנימי בלבד · אין להוציא מהארגון". It marks the organization's data, not ownership of the code.
- Do not add copyright notices ("©", "כל הזכויות שמורות") to code, pages, exports or docs.
- Money and time figures in the executive view are estimates and must be labeled "הערכה".
- Source of truth for requirements: `docs/intent/requirements.md`. Architecture document and PT reports: in the organization's internal repo only (`docs/architecture.md`, `docs/security/`), when present.
