<div dir="rtl" lang="he">

# Intent: מנוע סנכרון AI-DLC לפורטל

> את הטקסט שבמסגרת מדביקים אחרי `/aidlc feature` (או בוחרים `enterprise` אם המערכת מסווגת). שאר הקבצים בתיקייה הם החומר שהסוכנים צריכים לקרוא לפני Inception.

```
Build "AidlcSync": an ASP.NET Core service hosted on IIS that keeps a central,
always-current copy of AI-DLC progress for every repository in our Azure DevOps.

Whenever aidlc-state.md or any file under audit/ changes in any repo
(path pattern: aidlc/spaces/*/intents/*/), the service reads the changed files
(read-only), parses them, and stores one normalized record per intent.

Storage is pluggable by configuration: phase 1 writes a single unified JSON file
(Storage:Provider = "Json"); when MongoDB is provisioned we switch the parameter to
"Mongo" with no code change. Both providers must pass the same tests.

The service exposes a read-only API for the "AI-DLC Portal" (an existing HTML page).
Parsing must match the golden output in fixtures/expected/portal-data.json exactly.

Read first: requirements.md, technical-environment.md, data-contract.md,
parsing-rules.md, fixtures/.
```

## הקשר לסוכנים

- **מי צורך:** פורטל AI-DLC (קובץ HTML אחד, ראו `aidlc-production-line.html`). היום הוא קורא קבצים מתיקייה בדפדפן; אחרי המנוע הוא יקרא מה-API.
- **מקור האמת:** Git ב-Azure DevOps. המנוע אף פעם לא כותב לריפו.
- **הצלחה:** push של שינוי ב-`aidlc-state.md` מופיע בפורטל תוך דקה (webhook) או תוך מרווח הסקירה (polling), והפלט זהה לקובץ ה-golden.

</div>
