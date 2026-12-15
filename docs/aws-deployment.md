<div dir="rtl" lang="he">

# פריסה ל-AWS Lambda – צעד אחר צעד

הפורטל רץ ב-AWS בלי שרת קבוע: Lambda מאחורי API Gateway, תור SQS לסנכרון, תזמון ב-EventBridge, ואחסון ב-MongoDB Atlas. אותה חבילה רצה גם ב-IIS (`deploy/iis/install.ps1`); כל בנייה ב-GitHub בודקת את שני המסלולים.

```
GitHub (push) ──webhook──► API Gateway ──► Lambda web ──► SQS ──► Lambda jobs ──► MongoDB Atlas
                                 ▲                                    ▲
                        דפדפן (פורטל + לומדה)             EventBridge: כל 5 דקות + לילי
```

## מה צריך פעם אחת

| # | מה | איפה | זמן |
|---|---|---|---|
| 1 | חשבון AWS חדש, MFA למשתמש הראשי, אזור `eu-central-1` | aws.amazon.com | 15 דק' |
| 2 | אשכול M0 חינמי ב-MongoDB Atlas על AWS באותו אזור, משתמש למסד, וגישת רשת `0.0.0.0/0` (Lambda בלי כתובת קבועה) | cloud.mongodb.com | 10 דק' |
| 3 | הרשאת פריסה בלי מפתחות: CloudFormation ← Create stack ← העלאת `deploy/aws/github-oidc.yaml` | קונסול AWS | 5 דק' |
| 4 | משתנים וסודות ב-GitHub (הטבלה למטה) | ריפו ← Settings ← Secrets and variables ← Actions | 5 דק' |
| 5 | Actions ← **Deploy to AWS** ← Run workflow | GitHub | 5 דק' |

## משתנים וסודות ב-GitHub

| סוג | שם | ערך |
|---|---|---|
| Variable | `AWS_ROLE_ARN` | `DeployRoleArn` מה-Outputs של שלב 3 |
| Variable | `AWS_CFN_EXEC_ROLE_ARN` | `CfnExecRoleArn` מה-Outputs של שלב 3 |
| Variable | `AWS_REGION` | `eu-central-1` |
| Variable | `AIDLC_SOURCE_MODE` | `Folder` (נתוני דוגמה) או `GitHub` |
| Variable | `AIDLC_GITHUB_REPO` | `ishayba/Magic-Factory-AI-DLC-CoE-public` (כש-GitHub) |
| Variable | `AIDLC_ALERT_EMAIL` | המייל להתראת תקציב |
| Variable | `AWS_DEPLOY_ON_PUSH` | `true` כדי לפרוס אוטומטית בכל push ל-main |
| Secret | `MONGO_CONNECTION_STRING` | `mongodb+srv://…` מ-Atlas |
| Secret | `WEBHOOK_SECRET` | 32 תווים אקראיים לפחות (לחיבור GitHub) |
| Secret | `AIDLC_GITHUB_TOKEN` | אופציונלי: אסימון קריאה בלבד. בלעדיו – מגבלה של 60 קריאות בשעה |

## חיבור ה-webhook של GitHub (יחידה A8)

ריפו ← Settings ← Webhooks ← Add webhook:
- **Payload URL:** `GitHubWebhookUrl` מסיכום הפריסה
- **Content type:** `application/json`
- **Secret:** אותו `WEBHOOK_SECRET`
- **Events:** Just the push event

אחרי השמירה GitHub שולח `ping`, והוא אמור לקבל ✓ ירוק.

## אבטחה ועלות

- הסודות נשמרים ב-GitHub Secrets ומועברים כפרמטרים מוסתרים (NoEcho) למשתני הסביבה של Lambda, שמוצפנים ב-AWS.
- ל-GitHub אין מפתחות AWS: הוא מקבל תפקיד זמני דרך OIDC, ורק מה-main של הריפו הזה.
- הכתובת ציבורית, עם צפייה בלי התחברות ונתוני דוגמה או קוד ציבורי בלבד. מסך הניהול חסום עד שמגדירים Entra ID (יחידה A9).
- תעבורה נמוכה: Lambda, SQS, EventBridge ו-API Gateway לפי שימוש; התראת התקציב שולחת מייל ב-80% מהסכום.

</div>
