<div dir="rtl" lang="he">

# חוזה הנתונים

## ספק JSON (שלב 1): קובץ אחד מאוחד

`App_Data/portal-data.json` – בדיוק המבנה של `fixtures/expected/portal-data.json`:

```json
{
  "schemaVersion": 1,
  "asOf": "2026-10-16T12:00:00Z",
  "source": "azure-devops",
  "intents": [ { "id": "repo/space/label", "...": "ראו את קובץ ה-golden" } ]
}
```

- `asOf` = זמן הכתיבה האחרונה. ערכים "פתוחים" (המתנה, עבודה) נשמרים עם `end: null`; הלקוח מחשב עד עכשיו.
- הקבצים המקוריים נשמרים בנפרד ב-`App_Data/raw/<repo>/<space>/<label>/…`, כדי לפרק מחדש.
- כתיבה: לקובץ זמני באותה תיקייה, ואז `File.Move(…, overwrite: true)`.

## ספק Mongo (שלב 2): אותו מודל, שלושה אוספים

| אוסף | מסמך | אינדקסים |
|---|---|---|
| `intents` | רשומת intent אחת, כמו ב-JSON (`_id` = `id`) | `status`, ‏`lifecyclePhase`, ‏`org.team`, ‏`lastUpdated` |
| `rawFiles` | `{_id: path, intentId, commitId, text, syncedAt}` | `intentId` |
| `syncLog` | `{at, trigger, repo, pushId, intentsUpdated[], errors[]}` | `at` (TTL 90 יום) |

`GET /api/portal-data` מחזיר את אותו JSON בשני הספקים.

## API

| נתיב | תשובה |
|---|---|
| `GET /api/portal-data` | המסמך המאוחד |
| `GET /api/intents/{id}` | intent אחד |
| `GET /api/files` | `[{path, text}]` – הקבצים המקוריים, לפורטל הקיים (הוא מפרק בעצמו) |
| `GET /api/health` | מצב, ספק האחסון, זמן סנכרון אחרון |
| `POST /api/webhooks/azure-devops` | Service Hook (סוד בכותרת) |
| `POST /api/admin/resync`, `GET /api/admin/sync-log` | למנהלים בלבד |

</div>
