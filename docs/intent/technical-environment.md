<div dir="rtl" lang="he">

# Technical Environment: AidlcSync

## פלטפורמה

- **שפה ו-runtime:** C#, ASP.NET Core על גרסת ה-LTS העדכנית של ‎.NET שמותקנת בשרתי הארגון (נכון לכתיבה: ‎.NET 10). Minimal APIs.
- **אירוח:** IIS בגרסה העדכנית, ‏ASP.NET Core Hosting Bundle, ‏in-process, ‏Application Pool בלי Managed Code.
- **הזדהות:** Windows Authentication (Negotiate) ל-API. ה-webhook פתוח ל-anonymous רק בנתיב שלו, ומאומת בסוד.
- **עבודה ברקע:** `BackgroundService` + `System.Threading.Channels` לתור עיבוד. משימה לילית לסנכרון מלא.
- **בדיקות:** xUnit. ה-golden ב-`fixtures/expected/portal-data.json`.

## Azure DevOps

| נושא | בחירה |
|---|---|
| Trigger | Service Hook ← Web Hooks ← *Code pushed*, על הענף הראשי. כתובת: `https://<server>/aidlc-sync/api/webhooks/azure-devops`. כותרת `X-Aidlc-Secret` עם הסוד. |
| חלופה | Polling ב-Pushes API (`_apis/git/repositories/{repo}/pushes?searchCriteria.fromDate=…`), כשאין גישה מ-Azure DevOps לשרת. |
| קבצים שהשתנו | `GET {org}/{project}/_apis/git/repositories/{repoId}/commits/{commitId}/changes` |
| תוכן קובץ | `GET …/items?path={path}&versionDescriptor.version={commitId}&versionDescriptor.versionType=commit&includeContent=true` |
| סריקה מלאה | `GET …/items?scopePath=/aidlc&recursionLevel=Full&versionDescriptor.version={branch}` |
| גרסת API | בהגדרה, `AzureDevOps:ApiVersion` (ברירת מחדל `7.1`). |
| הזדהות | PAT עם Code (Read), או Service Principal / Managed Identity של Entra (ב-Azure DevOps Services). ב-Azure DevOps Server אפשר גם Windows auth. |

> **הוחלט (8.12.2026):** Azure DevOps Server מקומי. ה-webhook נשלח בתוך הרשת לשרת ה-IIS. כתובת ה-Collection: `https://<tfs>/tfs/<Collection>`, ‏api-version ‏`7.0`, הזדהות Windows (חשבון השירות של ה-Application Pool) או PAT.

## הגדרות (appsettings.json, בלי סודות)

```json
{
  "AzureDevOps": {
    "CollectionUrl": "https://tfs.corp.local/tfs/DefaultCollection",
    "Projects": ["<project-a>", "<project-b>"],
    "ApiVersion": "7.0",
    "Auth": "Windows"
  },
  "Trigger": { "Webhook": true, "Polling": false, "PollMinutes": 5, "NightlyResyncHour": 2 },
  "Git": { "Branches": ["refs/heads/main", "refs/heads/master"] },
  "Storage": {
    "Provider": "Json",
    "Json": { "Path": "App_Data/portal-data.json", "RawFolder": "App_Data/raw" },
    "Mongo": { "Database": "aidlc" }
  },
  "OrgMap": { "Path": "App_Data/org-map.json" },
  "Security": { "AdminGroup": "CORP\\CoE-AIDLC" }
}
```

סודות: `AzureDevOps:Pat`, ‏`Webhook:Secret`, ‏`Storage:Mongo:ConnectionString`.

## מבנה פתרון מוצע

```
AidlcSync.sln
├── src/AidlcSync.Core        # Parser, מודלים, IIntentStore, OrgMap – בלי תלות ב-ASP.NET
├── src/AidlcSync.Storage     # JsonIntentStore, MongoIntentStore
├── src/AidlcSync.AzureDevOps # לקוח REST, Webhook payload, Polling
├── src/AidlcSync.Web         # Minimal API, BackgroundService, web.config
└── tests/AidlcSync.Tests     # golden, ספקי אחסון, webhook
```

`AidlcSync.Core` חייב לעבור את בדיקת ה-golden בלי רשת ובלי אחסון.

</div>
