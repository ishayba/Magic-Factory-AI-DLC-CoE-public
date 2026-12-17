<div dir="rtl" lang="he">

# פורטל "מפעל הקסם" AI-DLC CoE

‏Unified Portal AI-DLC

## מקור הפרויקט

הפרויקט התחיל כפרויקט קוד פתוח שיזם, גיבש וכתב מוביל ה-AI-DLC CoE, כדי לתת לצוותים שעובדים במתווה AI-DLC ‏(awslabs/aidlc-workflows) תמונה אחת של מה שקורה בפרויקטים: הלומדה, פס הייצור, ומדידת הזמן שבין עבודת הסוכנים להמתנה לאישור. בהמשך הוא הותאם לארגון כפורטל של מרכז המצוינות: Azure DevOps Server מקומי, IIS, ‏Entra ID ובקרות אבטחה שנוספו אחרי בדיקת חדירה (מפורטות ב-`.kiro/steering/security.md`).

מסמך הארכיטקטורה ודוחות בדיקת החדירה של ההתקנה בארגון נשמרים בריפו הפנימי, ולא בריפו הציבורי.

הקוד עצמו לא כולל נתונים, שמות או הגדרות של הארגון. אלה נקבעים בהתקנה (`appsettings`, ‏`org-map.json`, מסך הניהול).

> **איפה הקבצים:** הפורטל – `src/AidlcSync.Web/wwwroot/index.html`. הלומדה – `src/AidlcSync.Web/wwwroot/lomda/index.html` (קובץ עצמאי, בכתובת `/lomda/`). העבודה בלי שרת – `src/AidlcSync.Web/wwwroot/sw.js`.

שרת סנכרון ופורטל אחד: כל push שמשנה את `aidlc-state.md` או את `audit/` באחד הריפו ב-Azure DevOps Server מעדכן את הנתונים, והפורטל מציג את פס הייצור, ציר הזמן, איפה הזמן הולך ותמונת הנהלה.

| תיקייה | מה יש בה |
|---|---|
| `src/AidlcSync.Web` | ASP.NET Core: Web API, ‏webhook, סנכרון ברקע, אחסון JSON או Mongo, והפורטל ב-`wwwroot` |
| `tests/AidlcSync.Tests` | בדיקת golden ל-parser, ובדיקות לאחסון |
| `fixtures` | ריפו לדוגמה בפורמט AI-DLC, org-map, והפלט הנכון |
| `docs/implementation-guide.md` | **מדריך היישום צעד אחר צעד** |
| `docs/aws-deployment.md` | **פריסה ל-AWS Lambda** צעד אחר צעד |
| `deploy/aws`, `deploy/iis` | תבנית SAM, הרשאת OIDC ל-GitHub, וסקריפט ההתקנה ל-IIS |
| `docs/kiro-aidlc-setup.md` | **העלאה לריפו ועבודה עם Kiro במתווה AI-DLC** |
| `.kiro/steering/` | כללי הפרויקט לסוכנים (מוצר, טכנולוגיה, מבנה, אבטחה) |
| `tests/ui-security` | בדיקות אבטחה אוטומטיות לפורטל וללומדה (Playwright): XSS, הזרקת נוסחאות, הפניה פתוחה, CSRF |
| `src/AidlcSync.Web/wwwroot/lomda` | הלומדה (קובץ `index.html` עצמאי), בכתובת `/lomda/` |
| `THIRD-PARTY-NOTICES.md` | רכיבי צד שלישי והרישיונות שלהם |
| `docs/intent` | חבילת ה-Intent להמשך פיתוח עם AI-DLC |
| `azure-pipelines.yml` | בנייה, בדיקות ופרסום ב-Azure DevOps Server |

## עדכון הריפו מה-zip בפקודה אחת (Mac / Linux)

מורידים את ה-zip החדש ל-Downloads, ומדביקים בטרמינל:

```bash
Z=$(ls -t ~/Downloads/Magic-Factory-AI-DLC-CoE-public*.zip | head -1) && unzip -oqj "$Z" "Magic-Factory-AI-DLC-CoE/scripts/update-from-zip.sh" -d /tmp && bash /tmp/update-from-zip.sh "$Z"
```

הסקריפט לוקח את ה-zip האחרון, מעדכן את הריפו ב-`~/Projects/Magic-Factory-AI-DLC-CoE-public` (ויוצר אותו בפעם הראשונה), מציג מה השתנה ושואל לפני ההעלאה. הוא מסרב להעלות ל-GitHub חבילה פנימית (עם `docs/security`). ריפו אחר: `AIDLC_REMOTE=<כתובת> bash /tmp/update-from-zip.sh "$Z" <תיקייה>`.

## בחירת האחסון

פרמטר אחד ב-`appsettings`:

```json
"Storage": { "Provider": "Json" }    // עכשיו: קובץ אחד מאוחד ב-App_Data/portal-data.json
"Storage": { "Provider": "Mongo" }   // כשיוקצה MongoDB, עם Storage__Mongo__ConnectionString
```

## API

| נתיב | גישה |
|---|---|
| `GET /api/me`, `/login`, `/logout` | כולם (מצב ההזדהות וכניסה) |
| `GET /api/health` | לפי רמת הגישה |
| `GET /api/portal-data`, `GET /api/intents/{id}`, `GET /api/files`, `GET /api/settings/exec` | לפי רמת הגישה: אורח (אם מותר) או מזוהה |
| `POST /api/webhooks/azure-devops` | Azure DevOps, עם `X-Aidlc-Secret` |
| `POST /api/admin/resync`, `GET /api/admin/sync-log`, `PUT /api/admin/settings/{exec,links,costs}` | מורשים: `Security:AdminRole` |
| `GET/PUT /lomda/api/progress`, `GET /lomda/api/me` | משתמש מזוהה (התקדמות הלומדה) |
| `GET /lomda/api/report` | מורשים: דוח הסמכה CSV |

בקשות שמשנות מצב (POST/PUT/DELETE) חייבות כותרת `X-Aidlc-Client: 1`, חוץ מה-webhook.

## מצב

הקוד **לא קומפל** בסביבה שבה נכתב. הבנייה הראשונה ב-pipeline היא הבדיקה, ובדיקת ה-golden מוודאת שהשרת מפרק בדיוק כמו הפורטל.

</div>
