<div dir="rtl" lang="he">

# פורטל "מפעל הקסם" AI-DLC CoE – מדריך יישום צעד אחר צעד

| | |
|---|---|
| **גרסה** | 1.3 |
| **נשמר** | 8.12.2026 |
| **סביבה** | Azure DevOps Server (מקומי) · IIS · ASP.NET Core |

המדריך מסביר איך מקימים את שרת הסנכרון והפורטל אצלנו: מה צריך לבקש, מה מגדירים ב-Azure DevOps, איך מכניסים את הקוד לריפו, ואיך מתקינים על IIS. בסוף כל שלב יש בדיקה קצרה.

---

## הרצה מקומית, בלי Azure DevOps ובלי נתוני אמת

אפשר להריץ את כל המערכת במחשב פיתוח, מול ה-fixtures שבחבילה, לפני שיש גישה לריפו או לשרת:

```
cd src/AidlcSync.Web
dotnet run --launch-profile "Local (fixtures)"
```

- נפתח `http://localhost:5080`. ההגדרות ב-`appsettings.Development.json`: ‏`Source:Mode = "Folder"` (כל תת-תיקייה של `fixtures/repos` היא ריפו), אחסון JSON בקובץ נפרד, ו-`Security:Mode = "Dev"` – כל מי שנכנס מזוהה כ-dev ומורשה.
- מצב Dev פועל **רק** כש-`ASPNETCORE_ENVIRONMENT = Development`. בשרת הוא מתעלם ונופל להזדהות הרגילה.
- כדי לראות עדכון חי: עורכים קובץ `aidlc-state.md` באחת מתיקיות ה-fixtures. תוך דקה הפורטל מתעדכן, והארכיטקטורה מדגישה את הזרימה.
- אותו מצב עובד מול clone מקומי של ריפו אמיתי: משנים את `Source:FolderPath` לתיקייה שמכילה את ה-clones.

## שלב 0 – מה לבקש לפני שמתחילים

| מה | ממי | למה |
|---|---|---|
| שרת IIS לפיתוח ולבדיקות, עם ASP.NET Core Hosting Bundle בגרסה של ה-csproj | תשתיות | כאן ירוץ השרת והפורטל |
| חשבון שירות בדומיין, למשל `CORP\svc-aidlc-sync` | תשתיות / AD | זהות ה-Application Pool, וגם הזהות שקוראת מ-Azure DevOps |
| הרשאת **Read** לקוד לחשבון השירות, בכל פרויקט שמשתתף | מנהלי Azure DevOps | קריאת `aidlc/` מהריפו. בלי כתיבה |
| הרשאה להגדיר **Service Hooks** בפרויקטים (Project Administrator, או בקשה מהם) | מנהלי Azure DevOps | ה-webhook שמדווח על push |
| קבוצת AD לאנשי ה-CoE, למשל `CORP\CoE-AIDLC` | AD | גישה לסנכרון מלא וליומן |
| כתובת DNS פנימית, למשל `aidlc.corp.local`, ותעודת HTTPS | תשתיות | Azure DevOps שולח את ה-webhook לכתובת הזו |
| פתיחת תקשורת: שרת Azure DevOps → שרת IIS (HTTPS 443), ושרת IIS → Azure DevOps | רשת | webhook בכיוון אחד, קריאת API בכיוון השני |
| **בהמשך:** MongoDB, משתמש וסיסמה, מחרוזת חיבור | DBA | המעבר מקובץ JSON למונגו |

> **בדיקה:** מהשרת, בדפדפן שרץ כחשבון השירות, נפתחת הכתובת `https://<tfs>/tfs/<Collection>/<Project>/_apis/git/repositories?api-version=7.0` ומחזירה רשימת ריפו.

---

## שלב 1 – ריפו לקוד השרת

1. ב-Azure DevOps, בפרויקט של ה-CoE: **Repos ← New repository** בשם `unified-portal-aidlc`.
2. מחלצים את `Magic-Factory-AI-DLC-CoE.zip` ודוחפים את התיקייה `Magic-Factory-AI-DLC-CoE`:
   ```
   git clone https://<tfs>/tfs/<Collection>/<CoE-Project>/_git/unified-portal-aidlc
   cd unified-portal-aidlc
   (מעתיקים לכאן את תוכן התיקייה AidlcSync)
   git add . && git commit -m "Unified Portal AI-DLC: initial import" && git push
   ```
3. **Branch policies** על `main`: Pull Request חובה, מאשר/ת אחד, ו-Build validation עם ה-pipeline משלב 2.

> **בדיקה:** הקבצים `AidlcSync.sln`, `src/`, `tests/`, `fixtures/` ו-`docs/` מופיעים בריפו.

## שלב 2 – Pipeline לבנייה ובדיקות

1. **Pipelines ← New pipeline ← Azure Repos Git ← unified-portal-aidlc ← Existing YAML** ובוחרים `azure-pipelines.yml`.
2. ה-pipeline בונה, מריץ את הבדיקות (כולל בדיקת ה-golden), ומפרסם את `drop` להתקנה.
3. ה-Agent צריך את ‎.NET SDK בגרסה של ה-csproj. ב-Agent מקומי בלי אינטרנט: מתקינים את ה-SDK מראש על המכונה, ומגדירים NuGet פנימי (Azure Artifacts) עם upstream ל-nuget.org או מראה מאושרת.

> **בדיקה:** הריצה הראשונה ירוקה. אם בדיקת ה-golden נכשלת, ההודעה מראה את השדה הראשון שלא תואם.

## שלב 3 – פיתוח המשך עם AI-DLC

הקוד הוא נקודת התחלה. את ההמשך (Polling מותאם, דוחות, מסכים) מפתחים עם AI-DLC, כמו כל פרויקט אחר:

1. בריפו: `aidlc config --harness kiro` (או `claude`) ואז `aidlc doctor`.
2. מעתיקים את מסמכי `docs/intent` ל-`aidlc/knowledge/documents/` ומריצים `/aidlc knowledge onboard`.
3. פותחים intent: `/aidlc feature <השינוי>`. ה-intent הזה עצמו יופיע בפורטל.

## שלב 4 – התקנה על IIS

1. **תיקייה:** `D:\Sites\unified-portal-aidlc`. מעתיקים אליה את ה-`drop` של ה-pipeline.
2. **Application Pool:** בשם `UnifiedPortalAidlc`, ‏.NET CLR version = **No Managed Code**, ‏Identity = `CORP\svc-aidlc-sync`.
3. **Site:** ‏Physical path לתיקייה, ‏Binding ‏HTTPS עם התעודה וה-DNS משלב 0.
4. **Authentication:** גם **Windows Authentication** וגם **Anonymous** פעילים. האפליקציה דורשת משתמש מזוהה בכל נתיב, חוץ מנתיב ה-webhook, שמאומת בסוד. (אם IIS נועל את הסעיף: `appcmd unlock config -section:system.webServer/security/authentication/windowsAuthentication` וכנ״ל ל-`anonymousAuthentication`.)
5. **הרשאות קבצים:** ל-`IIS AppPool\UnifiedPortalAidlc` (או לחשבון השירות) **Modify** על `App_Data`.
6. **סודות** – משתני סביבה של ה-Application Pool (Configuration Editor ← `system.applicationHost/applicationPools` ← environmentVariables), לא ב-appsettings:
   | משתנה | ערך |
   |---|---|
   | `Webhook__Secret` | מחרוזת אקראית ארוכה (למשל 40 תווים) |
   | `AzureDevOps__Pat` | רק אם `Auth = Pat` |
   | `Storage__Mongo__ConnectionString` | רק בשלב Mongo |
7. **appsettings.Production.json** בתיקיית האתר:
   ```json
   {
     "AzureDevOps": {
       "CollectionUrl": "https://tfs.corp.local/tfs/DefaultCollection",
       "Projects": ["פרויקט-א", "פרויקט-ב"],
       "ApiVersion": "7.0",
       "Auth": "Windows",
       "Branches": ["main", "master"]
     },
     "Storage": { "Provider": "Json" },
     "Security": { "AdminGroup": "CORP\\CoE-AIDLC" }
   }
   ```
8. **שיוך ארגוני:** מעתיקים את `App_Data/org-map.example.json` ל-`App_Data/org-map.json` וממלאים: מפתח הוא `repo/space/label`, ‏label, או שם ריפו.

> **בדיקה:** `https://aidlc.corp.local/api/health` מחזיר `"storage":"Json"`. אחרי דקה, `https://aidlc.corp.local/api/admin/sync-log` (לחברי קבוצת ה-CoE) מראה סנכרון `startup` לכל ריפו.

## שלב 5 – Service Hook ב-Azure DevOps Server

בכל פרויקט שמשתתף:

1. **Project Settings ← Service hooks ← Create subscription ← Web Hooks ← Next.**
2. **Trigger:** ‏*Code pushed*. ‏Repository: ‏*[Any]*. ‏Branch: ‏`main` (ואם יש גם `master`, יוצרים מנוי נוסף).
3. **Action:**
   - URL: `https://aidlc.corp.local/api/webhooks/azure-devops`
   - HTTP headers: `X-Aidlc-Secret:<הערך של Webhook__Secret>`
   - Resource details to send: **All**. ‏Messages to send: ‏**None**.
4. **Test** ← צריך לחזור **202**. ‏401 פירושו סוד לא תואם.
5. **Finish.**

> **בדיקה:** commit קטן ל-`aidlc-state.md` בריפו כלשהו. תוך פחות מדקה הוא מופיע ב-sync-log, והפורטל מתעדכן.

> **בלי webhook (אם אין אישור):** ב-`Trigger` מגדירים `"Webhook": false, "Polling": true, "PollMinutes": 5`. השרת בודק כל 5 דקות רק את ה-commit בראש כל ענף, ולכן הסריקה זולה.

## שלב 6 – הפורטל

הפורטל מותקן יחד עם השרת (`wwwroot/index.html`), ובו `CONFIG.syncApi = 'api/'`. נכנסים ל-`https://aidlc.corp.local/` ורואים את הנתונים מכל הריפו. מתרענן כל דקה.

קישור ישיר לתמונת ההנהלה: `https://aidlc.corp.local/#exec`.

## שלב 4א – הזדהות ורמות גישה (Entra ID)

לפורטל שלוש רמות גישה:

| רמה | מי | מה רואה ועושה | הגדרה |
|---|---|---|---|
| **אורח (אנונימי)** | כל מי שמגיע לכתובת, בלי הזדהות | צפייה בכל התצוגות. בלי מסך ניהול | `Security:AnonymousAccess = true`. ברירת המחדל: `false` |
| **מזוהה** | מי שנכנס עם Entra ID (או Windows) | צפייה בכל התצוגות | אם `Security:ViewerRole` מוגדר – רק מי שיש לו את התפקיד |
| **מורשה** | מנהלי ה-CoE ומשתמשים שקיבלו הרשאה | גם מסך הניהול: הנחות החישוב, סנכרון מלא, יומן | `Security:AdminRole` |

**הגדרה ב-Entra ID** (מנהל Entra בארגון):

1. **App registrations ← New registration** בשם `Magic Factory AI-DLC CoE`. ‏Supported account types: ‏*Single tenant*.
2. **Redirect URI** ‏(Web): `https://aidlc.corp.local/signin-oidc`. ‏Front-channel logout URL: `https://aidlc.corp.local/signout-callback-oidc`.
3. **Authentication:** מסמנים *ID tokens*.
4. **App roles ← Create app role:** ‏`AidlcPortal.Admin` (מורשים) ואם רוצים הגבלת צפייה גם `AidlcPortal.Viewer`. ‏Allowed member types: ‏*Users/Groups*.
5. **Enterprise applications ← האפליקציה ← Users and groups:** משייכים את קבוצת ה-CoE ל-`AidlcPortal.Admin`, ואת קבוצות הצופים ל-`AidlcPortal.Viewer`.
6. אם רוצים שרק משויכים ייכנסו: ‏**Properties ← Assignment required = Yes**.
7. בשרת, ב-`appsettings.Production.json`:
   ```json
   "Security": { "Mode": "EntraId", "AnonymousAccess": false, "ViewerRole": "AidlcPortal.Viewer", "AdminRole": "AidlcPortal.Admin" },
   "AzureAd": { "Instance": "https://login.microsoftonline.com/", "TenantId": "<tenant-id>", "ClientId": "<client-id>", "CallbackPath": "/signin-oidc" }
   ```
8. **רשת:** שרת ה-IIS והדפדפנים צריכים גישה ל-`login.microsoftonline.com`.

> **בלי Entra ID:** `Security:Mode = "Windows"`, ו-`AdminRole` הוא שם קבוצת AD (למשל `CORP\CoE-AIDLC`).

> **בדיקה:** בחלון גלישה בסתר, הפורטל מפנה לכניסת Entra (או מוצג כאורח, אם `AnonymousAccess` פעיל). אחרי כניסה כמורשה מופיעה הלשונית "ניהול".

## שלב 6א – מסך הניהול ותצוגת הארכיטקטורה

- **מסך "ניהול"** מופיע רק למשתמשים מורשים (`Security:AdminRole`), אחרי הזדהות. בו עורכים את הנחות החישוב של תמונת ההנהלה (עלות שעת סוכן, עלות יום עיכוב, יעד זמן לשער, T2M לפני AI-DLC לכל פרופיל), מריצים סנכרון מלא ורואים את יומן הסנכרון.
- ההנחות נשמרות בשרת דרך `PUT /api/admin/settings/exec`: בקובץ ה-JSON המאוחד (`settings.exec`) או באוסף `settings` ב-Mongo, לפי `Storage:Provider`. כל הצופים קוראים אותן מ-`GET /api/settings/exec`. נרשם מי שינה ומתי.
- **תצוגת "ארכיטקטורה"** קוראת את `GET /api/health` כל 10 שניות, ומציגה כל רכיב בירוק, כתום או אדום: Azure DevOps, ה-webhook, ה-API, התור, הסנכרון, הפירוק והאחסון. רכיב שנמצא אחרי רכיב תקול מסומן "לא מתעדכן". כשמגיע push, הזרימה מודגשת שלב אחרי שלב.

> **בדיקה:** עוצרים את ה-Application Pool לרגע – בפורטל שפתוח במחשב אחר, ה-API נצבע באדום תוך 10 שניות. מפעילים שוב – חוזר לירוק.

## שלב 6ב – התראות, מגמה, עלויות וקישור ללומדה

**התראות** (`Notifications` ב-appsettings):

| הגדרה | מה |
|---|---|
| `TeamsWebhookUrl` | ב-Teams, בערוץ של ה-CoE: ‏**Workflows ← Post to a channel when a webhook request is received**. מעתיקים את הכתובת שנוצרה |
| `SmtpHost`, `SmtpPort`, `From` | שרת הדואר הפנימי. ההזדהות בזהות ה-Application Pool |
| `CoeEmails` | מקבלי התראות התקלות, ועותק של התראות השערים |
| `GateAlerts`, `HealthAlerts`, `HealthAlertMinutes` | הפעלה, וכמה דקות תקלה עד התראה (ברירת מחדל 10) |

המאשר/ת וראש הצוות של כל פרויקט נלקחים מ-`org-map.json`: השדות `approverEmail` ו-`teamLeadEmail`. כל שער מקבל התראה אחת לכל פתיחה. יעד הזמן לשער נקבע במסך הניהול.

**מגמה:** השרת שומר תמונת מצב אחת ליום (פעילים, ממתינים, הגיעו לייצור, T2M ממוצע, % המתנה). תמונת ההנהלה מציגה אותה מ-`GET /api/trends`. הנתונים מצטברים מהיום שהשרת עולה.

**עלויות בפועל:** במסך הניהול מייבאים CSV לפי חודש, יחידה וכלי. מקורות: דוח העלויות ב-Claude Console או Usage and Cost API, ‏AWS Cost Explorer ל-Bedrock, ודוח השימוש של Kiro. תמונת ההנהלה משתמשת בעלות בפועל כשהיא קיימת.

**לומדה:** ראו שלב 6ג.

כל שינוי בהנחות, בקישורים ובעלויות נרשם בהיסטוריה: מי, מתי ומה השתנה.

## שלב 6ג – הלומדה בתיקייה `lomda`

הלומדה היא קובץ HTML עצמאי אחד, והשרת מגיש אותה מאותו אתר של הפורטל:

```
wwwroot/
  index.html          ← הפורטל
  lomda/
    index.html        ← הלומדה (קובץ עצמאי)
```

| מה | איך |
|---|---|
| כתובת | `https://aidlc.corp.local/lomda/` (עם `/` בסוף) |
| עדכון גרסה | מחליפים את `wwwroot/lomda/index.html` בקובץ החדש. אין צורך בבנייה, בפרסום מחדש או ב-Recycle |
| קישור מהפורטל | אוטומטי. כששדה "כתובת הלומדה" במסך הניהול ריק, הפורטל מקשר ל-`lomda/`. ממלאים אותו רק אם הלומדה מותקנת במקום אחר |
| התקדמות | נשמרת בשרת, באותו אחסון של הפורטל (JSON או MongoDB), במפתח `lomda/<SHA-256 של שם המשתמש>`. הלומד ממשיך מכל מכשיר אחרי התחברות |
| גישה | רק משתמש מזוהה שומר התקדמות. אורח (אם `AnonymousAccess` פעיל) לומד, וההתקדמות נשמרת רק בדפדפן שלו |
| דוח הסמכה | `GET /lomda/api/report` – ‏CSV למנהלי CoE בלבד (משתמש, שם בתעודה, תפקיד, שלבים, סיום, עדכון אחרון). במסך הניהול: "הורדת דוח ההסמכה" |
| גופנים | בעותק שבשרת אין גופנים חיצוניים (מדיניות CSP). הלומדה משתמשת ב-Segoe UI / Arial |

**API של הלומדה** (יחסי לתיקייה, לכן הלומדה פונה ל-`api/`):

| נתיב | מה |
|---|---|
| `GET /lomda/api/me` | שם המשתמש המחובר |
| `GET /lomda/api/progress` | ההתקדמות השמורה (204 אם אין) |
| `PUT /lomda/api/progress` | שמירה, עם `baseRevision`. אם מכשיר אחר שמר בינתיים – ‏409 עם הגרסה העדכנית, והלומדה ממזגת. עד 64KB, ועד 60 שמירות בדקה |
| `GET /lomda/api/report` | דוח ההסמכה (מנהלים) |

> **בדיקה:** פותחים `/lomda/` בשני דפדפנים עם אותו משתמש, מסיימים שלב באחד, ובשני רואים "ההתקדמות שוחזרה" אחרי רענון.

> **הלומדה הישנה (`AidlcLomda.Server`)** כבר לא נדרשת. אם היא מותקנת, אפשר להשאיר אותה עד שכל הלומדים עוברים, ואז להסיר.

## שלב 6ד – בקרות אבטחה

נוספו בעקבות בדיקת החדירה. מה צריך להגדיר בהתקנה:

| הגדרה | מה |
|---|---|
| `Webhook__Secret` | **לפחות 32 תווים**. אחרת השרת לא עולה (או `Trigger:Webhook=false`) |
| `Security:FrameAncestors` | רק אם הפורטל מוטמע ב-iframe, למשל בדף SharePoint: `["https://corp.sharepoint.com"]`. אחרת ריק |
| `Security:Hsts` | `true` (ברירת מחדל). כבו רק אם האתר עדיין ב-HTTP |
| כותרת `X-Aidlc-Client: 1` | כל בקשה שמשנה מצב ב-`/api` וב-`/lomda/api` חייבת אותה (הגנת CSRF). הפורטל והלומדה שולחים אותה. סקריפט חיצוני שקורא ל-API צריך להוסיף אותה |
| חבילות NuGet | גרסאות נעולות, וקובץ `packages.lock.json` נוצר ב-restore הראשון. מכניסים אותו לריפו |
| MongoDB | מחרוזת חיבור עם `tls=true` ומשתמש עם `readWrite` רק על המסד `aidlc` |

## שלב 6ה – תמונת ההנהלה: ספים ורענון

- **ספי התובנות** במסך הניהול, תחת "ספי התובנות": משקל ההמתנה (ברירת מחדל 40%), שיעור דחיות (10%), שער איטי בפאזה (24 שעות), ומינימום שערים ל"בלי דחיות" (3). נשמרים יחד עם ההנחות, עם היסטוריה.
- **רענון:** הנתונים, ההנחות, הספים, העלויות והקישורים נקראים מחדש כל דקה. אם מנהל באמצע עריכה, ההגדרות שלו לא נדרסות.
- מעל "מה מעכב" ו"מה כבר עובד" מופיעה שורה: מתי חושבו התובנות, מאיזה נתונים, ומתי עודכנו ההנחות.
- **גרסה:** ליד שם הפורטל, בקטן – גרסת הפורטל וגרסת השרת (`<Version>` ב-csproj).

## שלב 6ו – עבודה כשהשרת לא זמין (Service Worker)

`wwwroot/sw.js` שומר במכשיר את הפורטל, הלומדה והנתונים האחרונים. כשהשרת או IIS בתקלה, הפורטל נפתח במצב "לא מקוון · נתונים מ-…", לקריאה בלבד.

| מה | איך |
|---|---|
| דרישות | HTTPS (או localhost). לא פועל בקובץ מקומי |
| כיבוי | `offline:false` ב-`CONFIG` של `wwwroot/index.html`. בכניסה הבאה העותק נמחק |
| מחיקה | אוטומטית בלחיצה על "התנתקות", ואחרי 7 ימים |
| עדכון גרסה | בכל שינוי ב-`sw.js` מעלים את `VERSION` בראש הקובץ, כדי שהעותקים הישנים יימחקו |
| לומדה | נפתחת גם בלי שרת; ההתקדמות נשמרת בדפדפן ונשלחת כשהשרת חוזר |
| אבטחה | החלטה D-7 במסמך הארכיטקטורה. בתחנות משותפות בלי הפרדת פרופילים – לשקול כיבוי |

## שלב 7 – מעבר ל-MongoDB

1. ה-DBA יוצר מסד `aidlc` ומשתמש עם `readWrite` עליו.
2. ב-Application Pool: `Storage__Mongo__ConnectionString`.
3. ב-`appsettings.Production.json`: `"Storage": { "Provider": "Mongo", "Mongo": { "Database": "aidlc" } }`.
4. Recycle ל-Application Pool. השרת עולה, מריץ סנכרון `startup` מלא וממלא את Mongo מ-Azure DevOps. אין צורך להעביר את קובץ ה-JSON.

> **בדיקה:** `/api/health` מחזיר `"storage":"Mongo"`, ו-`/api/portal-data` מחזיר אותו מספר intents כמו קודם.

## שלב 8 – תפעול

| מה | איך |
|---|---|
| סנכרון מלא ידני | `POST /api/admin/resync` (חברי קבוצת ה-CoE) |
| סנכרון לילי | אוטומטי, בשעה `Trigger:NightlyResyncHour` |
| יומן | `GET /api/admin/sync-log?take=100`, ולוגים של IIS/ASP.NET Core |
| גיבוי | שלב JSON: `App_Data/portal-data.json`. שלב Mongo: גיבוי המסד. בשני המקרים אפשר לשחזר מ-Azure DevOps בסנכרון מלא |
| ריפו חדש | אוטומטי, אם הוא בפרויקט שב-`Projects`. פרויקט חדש: מוסיפים ל-`Projects` ויוצרים Service Hook |
| שדרוג AI-DLC | להריץ את בדיקת ה-golden עם קבצים מהגרסה החדשה לפני העדכון |

---

## מה עוד לא נבדק

- הקוד נכתב ל-ASP.NET Core ונבדק לוגית מול ה-golden, אבל **לא קומפל ולא הורץ** בסביבת הכתיבה (אין בה ‎.NET). הריצה הראשונה של ה-pipeline בשלב 2 היא הבדיקה.
- גרסת ה-API של Azure DevOps Server: ‏`7.0` מתאים ל-Azure DevOps Server 2022. אם השרת אצלכם בגרסה אחרת, משנים את `ApiVersion`.
- בדיקת החדירה כללה בדיקות דינמיות בצד הלקוח (`tests/ui-security`) וסקירת קוד בצד השרת. **בדיקה דינמית של השרת** (OWASP ZAP או Burp מול סביבת בדיקות) נדרשת אחרי הבנייה הראשונה.
- מבנה קובצי ה-state וה-audit נבדק מול התיעוד ונתוני דוגמה. צריך להוסיף קבצים אמיתיים מהפיילוט ל-`fixtures`.

---

<sub>מרכז המצוינות למאיצי פיתוח AI-DLC CoE · Unified Portal AI-DLC · מדריך יישום · גרסה 1.5 · נשמר 9.12.2026</sub>

</div>
