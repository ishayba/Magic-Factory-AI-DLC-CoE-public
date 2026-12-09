<div dir="rtl" lang="he">

# כללי פירוק

**המימוש המחייב** הוא קוד ה-JavaScript בפורטל: `reference/aidlc-production-line.html`, הפונקציות `parseState`, ‏`parseAudit`, ‏`buildIntent`, וטבלאות `PHASES` ו-`STAGES`. קובץ ה-golden נוצר מהן. המימוש ב-C# מעביר אותן אחד לאחד. הכללים כאן הם תקציר.

## aidlc-state.md

| מה | תבנית |
|---|---|
| סעיף | `^##\s+(.+?)\s*$` |
| כותרת פאזה (בתוך Stage Progress) | `^###\s+(\w+)\s+PHASE\s*$` (בלי תלות ברישיות) |
| שדה | `^\s*-\s+\*\*(.+?)\*\*\s*:\s*(.*)$` |
| שלב (רק בסעיף Stage Progress) | `^\s*-\s+\[( \|-\|\?\|R\|x\|X\|S)\]\s+([a-z0-9-]+)\s*(?:[—–-]+\s*(EXECUTE\|SKIP))?` ; `X`=`x`; בלי EXECUTE/SKIP = EXECUTE |
| מקור של ערך | `^(.*?)\s*\(((?:from\|set by)\s.+)\)\s*$` ← `{value, source}` |

- חיפוש שדות סלחני: לפי ביטוי, לא לפי שם מדויק. Status: `^status$`; ‏Last Updated: `last updated`; ‏Guard Policy: `guard policy` ואז `change control` (שם ישן).
- שדות לא מוכרים – מתעלמים. שדה ריק – ערך תקין.

## audit/*.md

- רשומה מתחילה ב-`## …` או נגמרת ב-`---`. שדה: `^\*\*(.+?)\*\*\s*:\s*(.*)$`.
- רשומה תקפה = יש `Timestamp` שניתן לפרש, ו-`Event`. כל קובצי ה-audit של ה-intent מאוחדים וממוינים לפי זמן.

## גזירות עיקריות

- **סטטוס:** `Completed` אם יש `WORKFLOW_COMPLETED`, או שכל שלבי EXECUTE ב-`x`/`S`. `running` = לא Completed, ולא מכיל park/archiv.
- **פאזה:** ערך מ-Phase Progress; בלעדיו – נגזר מהתיבות. `display`: ‏`done`/`active`/`pending`/`skip`; פאזה פעילה עם שלב `?` ← `wait`, עם `R` ← `rev`.
- **זמני פאזה:** `PHASE_STARTED`/`PHASE_VERIFIED` (או `PHASE_COMPLETED`); בלעדיהם – מהשלבים.
- **שלב ממתין:** תיבה `?`; ‏`gateOpenedAt` = ה-`STAGE_AWAITING_APPROVAL` האחרון שלא נסגר.
- **מקטעים:** עבודת סוכן מ-`STAGE_STARTED`/`STAGE_REVISING` עד `STAGE_AWAITING_APPROVAL`/`STAGE_COMPLETED`; המתנה מ-`STAGE_AWAITING_APPROVAL` עד `GATE_APPROVED`/`GATE_REJECTED`. פתוח ← `end: null`, ‏`open: true`, ומחושב עד `asOf`.
- **שם תצוגה:** מ-org-map; אחרת מה-label בלי התאריך, כל מילה באות גדולה, וקיצורים (api, ui, ux, crm, hr, ci, db) באותיות גדולות.

## זמן ייחוס

כל חישוב "עד עכשיו" משתמש ב-`asOf` אחד לכל ריצה. בבדיקת ה-golden: `asOf = 2026-10-16T12:00:00Z`.

</div>
