<div dir="rtl" lang="he">

# חבילת Intent: מנוע הסנכרון AidlcSync

חבילה לפיתוח המנוע עם AI-DLC (Kiro או Claude Code). היא מכילה את מה שהסוכנים צריכים כדי להגיע ל-Construction בלי לנחש.

| קובץ | מה יש בו |
|---|---|
| `intent.md` | הטקסט לפתיחת העבודה ב-`/aidlc feature` |
| `requirements.md` | דרישות פונקציונליות ולא פונקציונליות, עם קריטריוני קבלה |
| `technical-environment.md` | ‎.NET, ‏IIS, ‏Azure DevOps, הגדרות ומבנה הפתרון |
| `data-contract.md` | הקובץ המאוחד, האוספים ב-Mongo וה-API |
| `parsing-rules.md` | כללי הפירוק |
| `reference/aidlc-production-line.html` | הפורטל: המימוש המחייב של ה-parser ב-JavaScript |
| `fixtures/repos/` | שלושה ריפו לדוגמה, עשרה intents, בפורמט של AI-DLC |
| `fixtures/org-map.json` | שיוך לצוות, יחידה ומאשר |
| `fixtures/expected/portal-data.json` | הפלט הנכון (golden) לבדיקות |

## איך משתמשים

1. יוצרים ריפו חדש ב-Azure DevOps, למשל `aidlc-sync`, ומעתיקים אליו את התיקייה.
2. מעתיקים את חמשת קובצי ה-md ל-`aidlc/knowledge/documents/` ומריצים `/aidlc knowledge onboard`, כדי שהסוכנים יצטטו מהם.
3. פותחים עבודה עם הטקסט שב-`intent.md`.
4. בשער של Requirements Analysis בודקים שכל FR מ-`requirements.md` נכנס.
5. ב-Build and Test, בדיקת ה-golden חייבת לעבור לפני כל דבר אחר.

## לפני שמתחילים: מה לברר

- Azure DevOps Services (ענן) או Server (מקומי)? קובע אם webhook אפשרי או שמתחילים ב-Polling.
- מי מאשר PAT (או Service Principal) עם Code (Read) לכל הפרויקטים.
- כתובת ושרת IIS לסביבת הפיתוח והבדיקות.
- קובצי state ו-audit אמיתיים מהפיילוט, להוספה ל-fixtures.

## חיבור הפורטל

בפורטל (גרסה 0.7) יש מקור נתונים "שרת הסנכרון". מגדירים `CONFIG.syncApi` לכתובת ה-API (למשל `/aidlc-sync/api/`), והפורטל טוען ממנו בהפעלה ומתרענן כל דקה.

---

<sub>מרכז המצוינות למאיצי פיתוח AI-DLC CoE · חבילת Intent לסנכרון · 8.12.2026</sub>

</div>
