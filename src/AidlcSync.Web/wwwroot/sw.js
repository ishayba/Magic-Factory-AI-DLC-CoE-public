// פורטל "מפעל הקסם" AI-DLC CoE · Service Worker לעבודה בלי שרת (קריאה בלבד)
//
// מה הוא עושה:
//   1. שומר במכשיר את קובצי הפורטל והלומדה, כדי שייפתחו גם כשהשרת לא זמין.
//   2. שומר את התשובה האחרונה של נתיבי הקריאה שהפורטל צריך (רשימה סגורה), ומגיש אותה
//      רק כשהשרת לא עונה או מחזיר 5xx. התשובה מסומנת בכותרת X-Aidlc-Offline עם זמן השמירה.
// מה הוא לא עושה:
//   - לא שומר נתיבי ניהול, הזדהות, health, ‏/api/me או התקדמות לומדה.
//   - לא מגיש עותק ישן כשהשרת עונה (גם 401/403 עוברים כמו שהם).
//   - לא מגיש עותק שנשמר לפני יותר מ-MAX_AGE_DAYS.
const VERSION = 'aidlc-1.3';
const SHELL = `${VERSION}-shell`, DATA = `${VERSION}-data`;
const MAX_AGE_DAYS = 7;
const BASE = new URL('./', self.location).pathname;           // תומך גם בהתקנה בתיקייה וירטואלית
const SHELL_URLS = ['', 'index.html', 'lomda/', 'lomda/index.html'].map(p => BASE + p);
const DATA_PATHS = ['api/files', 'api/settings/exec', 'api/settings/links', 'api/settings/costs', 'api/trends'].map(p => BASE + p);

self.addEventListener('install', e => {
  e.waitUntil(caches.open(SHELL).then(c => Promise.all(SHELL_URLS.map(u =>
    fetch(u, { credentials: 'include', redirect: 'manual' }).then(r => r.ok && r.type === 'basic' ? c.put(u, r) : null).catch(() => null)))));
  self.skipWaiting();
});

self.addEventListener('activate', e => {
  e.waitUntil(caches.keys().then(keys => Promise.all(keys.filter(k => k.startsWith('aidlc-') && !k.startsWith(VERSION)).map(k => caches.delete(k))))
    .then(() => self.clients.claim()));
});

// הפורטל שולח 'clear' בהתנתקות או כשמצב אופליין כבוי
self.addEventListener('message', e => {
  if (e.data === 'clear') e.waitUntil(caches.keys().then(keys => Promise.all(keys.filter(k => k.startsWith('aidlc-')).map(k => caches.delete(k)))));
});

self.addEventListener('fetch', e => {
  const req = e.request, url = new URL(req.url);
  if (req.method !== 'GET' || url.origin !== self.location.origin) return;
  const isShell = req.mode === 'navigate' && SHELL_URLS.includes(url.pathname);
  const isData = DATA_PATHS.includes(url.pathname);
  if (!isShell && !isData) return;                                   // כל השאר – ישירות לשרת, בלי מגע
  e.respondWith(networkFirst(req, isShell ? SHELL : DATA, url.pathname));
});

async function networkFirst(req, cacheName, key) {
  const cache = await caches.open(cacheName);
  try {
    const res = await fetch(req);
    if (res.status >= 500) throw new Error('HTTP ' + res.status);  // השרת או IIS בתקלה – כמו אין שרת
    if (res.ok && res.type === 'basic') {
      const copy = res.clone(), headers = new Headers(copy.headers);
      headers.set('X-Aidlc-Cached-At', new Date().toISOString());
      cache.put(key, new Response(await copy.blob(), { status: copy.status, statusText: copy.statusText, headers }));
    }
    return res;                                                      // כולל 401/403/הפניה לכניסה – כמו שהם
  } catch (err) {
    const hit = await cache.match(key);
    if (!hit) throw err;
    const at = hit.headers.get('X-Aidlc-Cached-At');
    if (at && Date.now() - Date.parse(at) > MAX_AGE_DAYS * 864e5) { cache.delete(key); throw err; }
    const headers = new Headers(hit.headers); headers.set('X-Aidlc-Offline', at || '');
    return new Response(await hit.blob(), { status: 200, headers });
  }
}
