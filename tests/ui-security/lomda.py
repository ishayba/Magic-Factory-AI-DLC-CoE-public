# בדיקות צד לקוח ללומדה
import json, sys
from playwright.sync_api import sync_playwright
URL=sys.argv[1]; OUT=sys.argv[2]; res=[]
PAY='<img src=x onerror="window.__xss=(window.__xss||0)+1">'
def rec(i,n,p,d): res.append({'id':i,'name':n,'pass':p,'detail':d})
with sync_playwright() as p:
    b=p.chromium.launch(); pg=b.new_page(); dialogs=[]; pg.on('dialog',lambda d:(dialogs.append(d.message),d.dismiss()))
    hdrs=[]
    pg.route('**/api/**', lambda r: (hdrs.append((r.request.method,r.request.headers)), r.fulfill(status=200 if r.request.url.endswith('/me') else 204, content_type='application/json', body='{"user":"t"}' if r.request.url.endswith('/me') else '')))
    pg.goto(URL); pg.wait_for_timeout(600)
    # L1: שם בתעודה
    pg.evaluate(f"state.name={json.dumps(PAY)}; state.current=flat()[flat().length-1].id; render(); if(typeof paintCert==='function') paintCert()"); pg.wait_for_timeout(200)
    n=pg.evaluate("window.__xss||0"); rec('LM-01','XSS דרך השם שבתעודה', n==0, f'הרצות סקריפט: {n}')
    # L2: מצב שמגיע מהשרת עם מזהה שלב זדוני
    pg.evaluate(f"adopt({{current:{json.dumps(PAY)},done:{{}},name:{json.dumps(PAY)}}}, 7)"); pg.wait_for_timeout(200)
    n2=pg.evaluate("window.__xss||0"); rec('LM-02','XSS דרך מצב התקדמות שמוחזר מהשרת', n2==0, f'הרצות סקריפט: {n2}')
    # L3: כותרת אנטי-CSRF
    pg.evaluate("api('progress',{method:'PUT',body:'{}'}).catch(()=>{})"); pg.wait_for_timeout(300)
    puts=[h for m,h in hdrs if m=='PUT']
    rec('LM-03','כותרת אנטי-CSRF בשמירת התקדמות', bool(puts) and all(h.get('x-aidlc-client')=='1' for h in puts), f'PUT: {len(puts)}')
    # L4: משאבים חיצוניים (גופנים) – רלוונטי לעותק השרת
    ext=pg.evaluate("[...document.querySelectorAll('link[href],script[src]')].map(e=>e.href||e.src).filter(u=>!u.startsWith(location.origin))")
    rec('LM-04','טעינת משאבים מאתרים חיצוניים', len(ext)==0, ', '.join(ext) or 'אין')
    rec('LM-05','חלונות קופצים', len(dialogs)==0, str(len(dialogs)))
    b.close()
json.dump(res,open(OUT,'w'),ensure_ascii=False,indent=1)
for r in res: print(r['id'],'PASS' if r['pass'] else 'FAIL',r['detail'])
