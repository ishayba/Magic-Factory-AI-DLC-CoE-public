<div dir="rtl" lang="he">

# העלאה לריפו ועבודה עם Kiro במתווה AI-DLC

## 1. מה נכנס לריפו

מעלים את **תוכן** התיקייה `Magic-Factory-AI-DLC-CoE` מה-zip, כמו שהיא:

| נתיב | למה |
|---|---|
| `src/`, `tests/`, `AidlcSync.sln` | הקוד |
| `fixtures/` | נתוני בדיקה ו-golden |
| `docs/` | מדריך יישום, ארכיטקטורה, דוחות אבטחה, חבילת ה-Intent, המסמך הזה |
| `.kiro/steering/` | הכללים של הפרויקט לסוכנים: מוצר, טכנולוגיה, מבנה, אבטחה. Kiro טוען אותם בכל שיחה |
| `.gitignore`, `azure-pipelines.yml`, `README.md`, `THIRD-PARTY-NOTICES.md` | |

**לא מעלים:** `Magic-Factory-AI-DLC-CoE.html` (עותק נוח לצפייה מקומית; המקור הוא `wwwroot/index.html`), קובצי zip, ‏`AidlcLomda.Server` (הוחלף), ‏`aidlc-sync-intent` (כפול ל-`docs/intent`), ‏`App_Data/org-map.json` ו-`portal-data.json` אמיתיים, וכל קובץ עם סוד.

> **ריפו ציבורי:** בריפו הזה אין מסמך ארכיטקטורה ודוחות בדיקת חדירה – הם נשמרים בריפו הפנימי של הארגון. לא מעלים לכאן הגדרות, `org-map.json` או נתוני סנכרון אמיתיים.

## 2. פעם אחת: ריפו והתקנת AI-DLC

```powershell
# 1. ריפו ריק ב-Azure DevOps Server, למשל aidlc-portal
git clone https://<ado>/<collection>/<project>/_git/aidlc-portal
cd aidlc-portal
# 2. מעתיקים לכאן את תוכן Magic-Factory-AI-DLC-CoE (כולל .kiro ו-.gitignore)
# 3. התקנת AI-DLC (פעם אחת למחשב)
irm https://github.com/awslabs/aidlc-workflows/releases/latest/download/install.ps1 | iex
#    בלי גישה לאינטרנט: מורידים את קובצי ה-release בבית/מתיקייה משותפת ומריצים:  & $installer -From <תיקיית release> -Offline
# 4. חיבור הפרויקט ל-Kiro IDE
aidlc config --harness kiro-ide
aidlc doctor
# 5. commit ראשון
git add -A
git commit -m "Magic Factory AI-DLC CoE 1.3 + AI-DLC workspace"
git push
```

`aidlc config` מוסיף ל-`.kiro/` את הסוכנים, ה-hooks וה-steering של AI-DLC, ויוצר את התיקייה `aidlc/` ואת `AGENTS.md`. **הקבצים שלנו ב-`.kiro/steering` נשארים לצדם.** מכניסים לריפו את כל `.kiro/` ואת `aidlc/` (חוץ מהקבצים המקומיים שב-`.gitignore`), כך שכל מי שמושך את הריפו עובד עם אותם כללים ורואה את אותו state ו-audit.

> גרסת AI-DLC בזמן הכתיבה: 2.11.x. ‏Kiro IDE ‏1.1.70 ומעלה. אם הפקודות שונות בגרסה שלכם – לפי `aidlc --help` ותיעוד ה-release.

> **Trust Folder:** כש-Kiro שואל, מאשרים רק אחרי שבדקתם את `.kiro/hooks` – ה-hooks מריצים פקודות.

## 3. בסיס הידע של הסוכנים

מעתיקים את קובצי ה-md מ-`docs/intent/` לתיקיית הידע של ה-space (לפי חבילת ה-Intent: `aidlc/knowledge/documents/`, או הנתיב ש-`aidlc doctor` מציג), ומריצים `/aidlc knowledge onboard`. בריפו הפנימי מומלץ להוסיף גם את מסמך הארכיטקטורה ואת דוח בדיקת החדירה שאחרי התיקון.

## 4. ה-Intent הראשון

הקוד כבר קיים, ולכן זו עבודה על קוד קיים (brownfield): AI-DLC יתחיל ב-Reverse Engineering ויכיר את הקוד לפני שמשנה אותו.

ב-Kiro בוחרים בסוכן **aidlc** ומדביקים:

```
/aidlc ייצוב AidlcSync לגרסה 1.3 בסביבת הבדיקות:
1. לקמפל את הפתרון ב-.NET 8/10 ולתקן שגיאות קומפילציה, בלי לשנות התנהגות.
2. בדיקת ה-golden (tests/AidlcSync.Tests) עוברת.
3. להריץ מקומית עם "Local (fixtures)" ולוודא שהפורטל והלומדה עובדים מול השרת.
4. לאמת מול שרת רץ את בקרות האבטחה שב-.kiro/steering/security.md (כותרות, CSRF, הפניות, הגבלת קצב, צמצום audit) ולתעד תוצאות.
כללים: .kiro/steering/*.md, בעיקר security.md. לא להוסיף חבילות. לעדכן את מסמך הארכיטקטורה (בריפו הפנימי) על כל שינוי בממשק או במידע.
```

בשערי האישור: מוביל ה-CoE מאשר דרישות ותכנון, ארכיטקט/ית הגנת מידע מאשר/ת כל שינוי בבקרות האבטחה.

## 5. הפורטל מודד את עצמו

התיקייה `aidlc/` של הריפו הזה היא intent אמיתי של AI-DLC. כשהשרת מחובר ל-Azure DevOps, ‏`aidlc-portal` מופיע בפס הייצור כמו כל פרויקט אחר – כולל זמני הסוכן, ההמתנה לאישור והדחיות. זו גם הבדיקה הראשונה מול נתוני אמת (בקלוג 8.1).

`fixtures/repos/**/aidlc` לא נספר: השרת קורא רק את `/aidlc` שבשורש כל ריפו.

## 6. Pipeline

`azure-pipelines.yml` בונה, מריץ את בדיקת ה-golden ומפרסם. מגדירים אותו פעם אחת ב-Pipelines ← New ← Existing YAML, וב-Branch policy של `main` דורשים שיעבור לפני מיזוג.

---

<sub>מרכז המצוינות למאיצי פיתוח AI-DLC CoE · העלאה לריפו ועבודה עם Kiro · 9.12.2026</sub>

</div>
