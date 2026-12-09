<div dir="rtl" lang="he">

# דרישות: AidlcSync

## דרישות פונקציונליות

| מזהה | דרישה | קריטריון קבלה |
|---|---|---|
| FR-1 | **זיהוי שינוי ב-Webhook.** מקבל Service Hook מסוג *Code pushed* (`git.push`) מ-Azure DevOps. | בקשה עם סוד לא נכון נדחית ב-401. בקשה תקינה מחזירה 202 תוך פחות משנייה, והעיבוד רץ ברקע. |
| FR-2 | **זיהוי שינוי ב-Polling** (חלופה כשאין גישה מ-Azure DevOps לשרת). כל `Trigger:PollMinutes` קורא את ה-pushes החדשים מאז הסקירה הקודמת. | ניתן להפעיל Webhook, Polling או שניהם בהגדרה. אותו push לא מעובד פעמיים. |
| FR-3 | **סינון.** מעבד רק ענפים שב-`Git:Branches` (ברירת מחדל: הענף הראשי), ורק קבצים שתואמים `aidlc/spaces/*/intents/*/aidlc-state.md` או `.../audit/*.md`. | push בלי קבצים כאלה לא נוגע באחסון. |
| FR-4 | **קריאה.** לכל commit ב-push, קורא את רשימת הקבצים שהשתנו ואת התוכן שלהם בגרסת ה-commit. אם קובץ audit השתנה, קורא את כל קובצי ה-audit של אותו intent. | קריאה בלבד. אין שום קריאת API שכותבת ל-Azure DevOps. |
| FR-5 | **פירוק.** לפי `parsing-rules.md`. | על `fixtures/repos` עם `fixtures/org-map.json` ו-`asOf` של ה-fixtures, הפלט זהה ל-`fixtures/expected/portal-data.json` (השוואת JSON, בלי תלות בסדר מפתחות). |
| FR-6 | **שמירה.** upsert של רשומה לכל intent לפי `id` = `repo/space/label`. שומר גם את הטקסט המקורי של הקבצים, כדי לפרק מחדש אחרי שינוי parser. | הרצה חוזרת של אותו push לא משנה את התוצאה (אידמפוטנטי). |
| FR-7 | **ספק אחסון בהגדרה.** `Storage:Provider` = `Json` או `Mongo`. ממשק אחד (`IIntentStore`) לשניהם. | אותה חבילת בדיקות עוברת על שני הספקים. מעבר בין הספקים לא דורש שינוי קוד. |
| FR-8 | **ספק JSON.** קובץ אחד מאוחד ב-`Storage:Json:Path`, במבנה של `data-contract.md`. כתיבה אטומית (קובץ זמני ואז החלפה), כותב יחיד בכל רגע. | קריאה מקבילה בזמן כתיבה תמיד מקבלת קובץ שלם ותקין. |
| FR-9 | **ספק Mongo.** אוספים `intents`, `rawFiles`, `syncLog`. אינדקסים לפי `data-contract.md`. | אותו API מחזיר אותה תשובה כמו בספק JSON. |
| FR-10 | **סנכרון מלא.** `POST /api/admin/resync` ומשימה לילית: סורקת את כל הריפו בפרויקטים שב-`AzureDevOps:Projects` ומתקנת פערים. | אחרי מחיקת האחסון, resync משחזר אותו במלואו. |
| FR-11 | **שיוך ארגוני.** קורא `org-map.json` (צוות, יחידה, מאשר, שם תצוגה) לפי `id`, אחר כך `label`, אחר כך `repo`. | intent בלי שיוך מקבל "לא ממופה". |
| FR-12 | **API לפורטל** (קריאה בלבד): `GET /api/portal-data` (כל ה-intents), `GET /api/intents/{id}`, `GET /api/files` (הקבצים המקוריים, לפורטל הקיים), `GET /api/health`. | הפורטל טוען את הנתונים דרך מקור "שרת הסנכרון". |
| FR-13 | **יומן סנכרון.** כל עיבוד נרשם: push, intents שעודכנו, שגיאות פירוק עם נתיב הקובץ. `GET /api/admin/sync-log`. | קובץ פגום לא עוצר את שאר ה-push; השגיאה מופיעה ביומן. |

## דרישות לא פונקציונליות

| מזהה | דרישה |
|---|---|
| NFR-1 | עיכוב מ-push עד עדכון: עד 60 שניות ב-Webhook. |
| NFR-2 | היקף: עד 200 ריפו, 2,000 intents, 50 pushes בדקה בשיא. |
| NFR-3 | אבטחה: Windows Authentication לכל ה-API חוץ מ-webhook; webhook מאומת בסוד משותף. סודות (PAT, סוד webhook, מחרוזת חיבור) ב-User Secrets / משתני סביבה / Key Vault, לעולם לא ב-appsettings שנשמר ב-Git. |
| NFR-4 | הרשאות Azure DevOps: Code (Read) בלבד. |
| NFR-5 | `/api/admin/*` רק לקבוצת AD שב-`Security:AdminGroup`. |
| NFR-6 | לוגים מובנים (ILogger), בלי תוכן קבצים ובלי סודות. |
| NFR-7 | בדיקות: יחידה ל-parser מול ה-golden; אינטגרציה לספקי האחסון; בדיקת webhook עם payload לדוגמה. |

## מחוץ להיקף בשלב 1

- כתיבה ל-Azure DevOps או לקבצי AI-DLC.
- ממשק משתמש חדש (הפורטל קיים).
- מדדי שערים אוטומטיים (חיישנים): שמות האירועים ב-audit לא אומתו.

</div>
