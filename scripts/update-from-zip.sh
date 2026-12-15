#!/bin/bash
# עדכון ריפו מתוך ה-zip האחרון, בלי לחלץ ידנית.
# שימוש:  update-from-zip.sh <zip> [תיקיית הריפו]
#   ברירת מחדל לתיקייה: ~/Projects/Magic-Factory-AI-DLC-CoE-public
#   ברירת מחדל לריפו:   AIDLC_REMOTE, או הריפו הציבורי ב-GitHub
# תואם ל-bash 3.2 של macOS.
set -euo pipefail

ZIP="${1:?צריך להעביר נתיב לקובץ zip}"
REPO="${2:-$HOME/Projects/Magic-Factory-AI-DLC-CoE-public}"
REMOTE="${AIDLC_REMOTE:-https://github.com/ishayba/Magic-Factory-AI-DLC-CoE-public.git}"
TOP="Magic-Factory-AI-DLC-CoE"

say()  { printf '\n\033[1m%s\033[0m\n' "$*"; }
fail() { printf '\n\033[31m✗ %s\033[0m\n' "$*" >&2; exit 1; }

[ -f "$ZIP" ] || fail "לא נמצא הקובץ: $ZIP"
command -v git >/dev/null || fail "git לא מותקן. הרץ: xcode-select --install"

# 1. חילוץ לתיקייה זמנית
TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT
unzip -q "$ZIP" -d "$TMP"
SRC="$TMP/$TOP"
[ -d "$SRC" ] || fail "ב-zip אין תיקייה בשם $TOP"
say "חבילה: $(basename "$ZIP")"

# 2. הגנה: חבילה פנימית לא עולה לריפו ב-GitHub
case "$REMOTE" in
  *github.com*)
    if [ -e "$SRC/docs/security" ] || [ -e "$SRC/docs/architecture.md" ]; then
      fail "זו החבילה הפנימית (יש בה docs/security או docs/architecture.md). לריפו ב-GitHub מעלים רק את החבילה הציבורית."
    fi ;;
esac

# 3. תיקיית הריפו: קיימת ושייכת לריפו הנכון, או חדשה
if [ -d "$REPO/.git" ]; then
  ORIGIN="$(git -C "$REPO" remote get-url origin 2>/dev/null || true)"
  [ "$ORIGIN" = "$REMOTE" ] || fail "התיקייה $REPO מחוברת ל-'$ORIGIN' ולא ל-$REMOTE. לא נוגע בה."
  say "מושך עדכונים מ-GitHub..."
  git -C "$REPO" fetch -q origin
  if git -C "$REPO" rev-parse -q --verify origin/main >/dev/null; then
    git -C "$REPO" checkout -q main 2>/dev/null || git -C "$REPO" checkout -q -b main origin/main
    git -C "$REPO" merge -q --ff-only origin/main || fail "יש בתיקייה שינויים שלא ב-GitHub. פתור ידנית ואז הרץ שוב."
  fi
elif [ -e "$REPO" ] && [ -n "$(ls -A "$REPO" 2>/dev/null)" ]; then
  fail "התיקייה $REPO קיימת ואינה ריפו. בחר תיקייה אחרת או רוקן אותה."
else
  say "יוצר תיקייה ומוריד את הריפו: $REPO"
  mkdir -p "$(dirname "$REPO")"
  git clone -q "$REMOTE" "$REPO" 2>/dev/null || { mkdir -p "$REPO"; git -C "$REPO" init -q; git -C "$REPO" remote add origin "$REMOTE"; }
  git -C "$REPO" rev-parse -q --verify HEAD >/dev/null || git -C "$REPO" checkout -q -b main 2>/dev/null || true
fi

# 4. החלפת התוכן: הכול חוץ מ-.git נמחק ומועתק מחדש (כך גם קבצים שירדו מהחבילה יורדים מהריפו)
cd "$REPO"
find . -mindepth 1 -maxdepth 1 ! -name .git -exec rm -rf {} +
cp -R "$SRC"/. .

git add -A
if git diff --cached --quiet; then
  say "✓ אין שינויים – הריפו כבר מעודכן."
  exit 0
fi

say "שינויים שיעלו:"
git diff --cached --stat | tail -25

git config user.name  >/dev/null || fail "חסר שם ל-git. הרץ: git config --global user.name \"השם שלך\""
git config user.email >/dev/null || fail "חסר מייל ל-git. הרץ: git config --global user.email \"המייל שלך\""

if [ "${AIDLC_YES:-}" = "1" ]; then OK=y; else
  printf '\nלהעלות ל-GitHub? (y/N) '
  read -r OK < /dev/tty || OK=""
fi
case "$OK" in y|Y|yes|כן) ;; *) say "בוטל. השינויים מוכנים ב-$REPO ולא עלו."; exit 0 ;; esac

git commit -q -m "Update from $(basename "$ZIP") ($(date '+%Y-%m-%d %H:%M'))"
git push -u origin main
say "✓ עלה. הבנייה תתחיל ב-Actions: ${REMOTE%.git}/actions"
