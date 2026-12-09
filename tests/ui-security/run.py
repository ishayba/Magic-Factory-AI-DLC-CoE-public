# בדיקות אבטחה דינמיות לפורטל (צד לקוח). פלט: JSON עם תוצאה לכל בדיקה.
import json, sys, os
from playwright.sync_api import sync_playwright
URL=sys.argv[1]; OUT=sys.argv[2]
PAY='<img src=x onerror="window.__xss=(window.__xss||0)+1">'
res=[]
def rec(id,name,passed,detail): res.append({'id':id,'name':name,'pass':passed,'detail':detail})
with sync_playwright() as p:
    b=p.chromium.launch(); c=b.new_context(accept_downloads=True); pg=c.new_page()
    dialogs=[]; pg.on('dialog',lambda d:(dialogs.append(d.message),d.dismiss()))
    pg.goto(URL); pg.wait_for_timeout(400)
    # T1: XSS דרך תוכן קבצי AI-DLC ושמות תיקיות
    state=pg.evaluate("sampleFiles(SAMPLE[0],Date.now(),5).stateMd")
    bad=state.replace('- **Scope**: feature', f'- **Scope**: {PAY}').replace('- **Project Type**: Greenfield', f'- **Project Type**: {PAY}').replace('- **Guard Policy**: strict', f'- **Guard Policy**: {PAY}').replace('- **Current Stage**: approval-handoff','- **Current Stage**: '+PAY)
    audit=pg.evaluate("sampleFiles(SAMPLE[0],Date.now(),5).auditMd").replace('**Stage**: intent-capture','**Stage**: '+PAY,1)
    label='261001-'+PAY.replace('/','')
    pg.evaluate("([s,a,l])=>ingest([{path:'evil/aidlc/spaces/default/intents/'+l+'/aidlc-state.md',text:s},{path:'evil/aidlc/spaces/default/intents/'+l+'/audit/x.md',text:a}],'folder')",[bad,audit,label])
    for v in ['line','time','where','exec','arch','admin']:
        pg.evaluate(f"setView('{v}')"); pg.wait_for_timeout(150)
    pg.evaluate("app.open.add(app.intents[0].id); renderTable()"); pg.wait_for_timeout(200)
    n=pg.evaluate("window.__xss||0")
    rec('PT-01','XSS מתוכן aidlc-state.md, audit ושם תיקיית intent', n==0, f'הרצות סקריפט: {n}')
    # T2: קישור ללומדה עם javascript:
    pg.evaluate("setView('admin')"); pg.fill('#lkLomda','javascript:window.__js=1'); pg.click('#lkSave'); pg.wait_for_timeout(100)
    href=pg.evaluate("document.getElementById('lomdaLink').hidden ? null : document.getElementById('lomdaLink').getAttribute('href')")
    rec('PT-02','הזרקת javascript: לקישור הלומדה', href is None or not str(href).lower().startswith('javascript'), f'href={href}')
    # T3: XSS דרך שם קובץ עלויות / שדה source
    pg.evaluate(f"COSTS={{rows:[{{month:'2026-11',unit:'x',tool:'y',amountIls:10}}],source:{json.dumps(PAY)}}}; setView('exec'); renderExec()"); pg.wait_for_timeout(200)
    n3=pg.evaluate("window.__xss||0")-n
    rec('PT-03','XSS מאוחסן דרך שם קובץ העלויות (source)', n3==0, f'הרצות סקריפט: {n3}')
    # T4: CSV injection בייצוא
    pg.evaluate("loadSample(); app.intents[0].title='=HYPERLINK(\"http://evil\",\"x\")'; render()")
    csv=None
    try:
        with pg.expect_download(timeout=4000) as dl:
            pg.evaluate("document.getElementById('expCsv').click()")
        csv=open(dl.value.path(),encoding='utf-8-sig').read()
    except Exception as e:
        csv=pg.evaluate("window.__lastExport||''")
    bad_cell = any(line.split(',')[0].strip('"').startswith(('=','+','-','@')) for line in (csv or '').splitlines()[1:])
    rec('PT-04','הזרקת נוסחאות (CSV Injection) בייצוא לאקסל', (csv is not None and csv!='') and not bad_cell, 'תא שמתחיל ב-= נמצא בקובץ' if bad_cell else ('לא ניתן היה ללכוד את הקובץ' if not csv else 'תאים מנוטרלים'))
    # T5: HTML בייצוא Markdown
    md=None
    try:
        with pg.expect_download(timeout=4000) as dl:
            pg.evaluate("app.intents[0].title='<script>alert(1)</script>'; document.getElementById('expMd').click()")
        md=open(dl.value.path(),encoding='utf-8-sig').read()
    except Exception: md=''
    rec('PT-05','HTML גולמי בקובץ Markdown המיוצא', md!='' and '<script>' not in md, 'נמצא <script> בקובץ' if '<script>' in (md or '') else ('לא נלכד' if not md else 'מנוטרל'))
    # T6: נתונים חיצוניים ב-localStorage (הנחות) לא מריצים קוד
    pg.evaluate("COSTS={rows:[]}; window.__xss=0"); pg.evaluate(f"EX.updatedBy={json.dumps(PAY)}; EX.updatedAt=new Date().toISOString(); renderExec()"); pg.wait_for_timeout(100)
    n6=pg.evaluate("window.__xss||0")
    rec('PT-06','XSS דרך שדות "עודכן על ידי" בהנחות', n6==0, f'הרצות סקריפט: {n6}')
    # T8: הפניה פתוחה דרך קישור הלומדה (//host)
    pg.evaluate("setView('admin')"); pg.fill('#lkLomda','//evil.example/x'); pg.click('#lkSave'); pg.wait_for_timeout(100)
    h8=pg.evaluate("document.getElementById('lomdaLink').hidden ? null : document.getElementById('lomdaLink').getAttribute('href')")
    rec('PT-08','הפניה פתוחה (Open Redirect) בקישור הלומדה: //host', h8 is None or not str(h8).startswith('//'), f'href={h8}')
    # T9: כותרת אנטי-CSRF בקריאות לשרת
    hdrs=[]
    pg.route('**/api/**', lambda r: (hdrs.append(r.request.headers), r.fulfill(status=200, content_type='application/json', body='{}')))
    pg.evaluate("apiJson('admin/settings/links',{method:'PUT',body:'{}'}).catch(()=>{})"); pg.wait_for_timeout(300)
    has=bool(hdrs) and all(h.get('x-aidlc-client')=='1' for h in hdrs)
    rec('PT-09','כותרת אנטי-CSRF (X-Aidlc-Client) בבקשות שמשנות מצב', has, f'בקשות שנלכדו: {len(hdrs)}, עם כותרת: {sum(1 for h in hdrs if h.get("x-aidlc-client")=="1")}')
    # T10: תאים שמתחילים ב-+ / @ / - בייצוא
    pg.evaluate("loadSample(); app.intents[0].title='@SUM(1+1)'; app.intents[1].title='+1+1'; render()")
    csv2=''
    try:
        with pg.expect_download(timeout=4000) as dl:
            pg.evaluate("document.getElementById('expCsv').click()")
        csv2=open(dl.value.path(),encoding='utf-8-sig').read()
    except Exception: pass
    bad2=[l for l in csv2.splitlines()[1:] if l.split(',')[0].strip('"')[:1] in ('=','+','-','@')]
    rec('PT-10','הזרקת נוסחאות בתווים + ו-@', bool(csv2) and not bad2, f'תאים חשודים: {len(bad2)}')
    rec('PT-07','חלונות קופצים (alert/confirm) שהופעלו בזמן הבדיקות', len(dialogs)==0, f'{len(dialogs)}')
    b.close()
json.dump(res,open(OUT,'w'),ensure_ascii=False,indent=1)
for r in res: print(r['id'], 'PASS' if r['pass'] else 'FAIL', r['detail'])
