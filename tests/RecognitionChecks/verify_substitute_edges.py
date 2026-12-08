"""Additional real Office checks: capacity, corrections, resave and tampering."""
import json
from pathlib import Path
import subprocess
import sys
import zipfile
import xml.etree.ElementTree as E

exe, catalog, template, helper, fixtures, out = map(Path, sys.argv[1:])
out.mkdir(parents=True, exist_ok=True)
checks=[]
def run(name, request, error=None):
    job=out/(name+'.json');request['WorkDirectory']=str((out/name).resolve())
    job.write_text(json.dumps(request,ensure_ascii=False),encoding='utf-8')
    p=subprocess.run([str(exe.resolve()),'--worker',str(job.resolve())],capture_output=True,timeout=240,creationflags=subprocess.CREATE_NO_WINDOW)
    job.with_suffix('.stdout.txt').write_bytes(p.stdout)
    job.with_suffix('.stderr.txt').write_bytes(p.stderr)
    r=json.loads(Path(str(job)+'.result.json').read_text(encoding='utf-8-sig'))
    assert (p.returncode!=0 and error in (r.get('Error') or '')) if error else (p.returncode==0 and not r.get('Error')),(name,r)
    checks.append(name);(out/'checks.json').write_text(json.dumps(checks,ensure_ascii=False),encoding='utf-8');print('PASS',name,flush=True);return r

invoices=[run('parse-'+str(n),{'Mode':'parse','File':c['Path']})['Invoices'][0] for n,c in enumerate(json.loads(catalog.read_text(encoding='utf-8-sig'))) if not c.get('Error')]
substitutes=[dict(i,Purpose='Substitute') for i in invoices]
assert len(substitutes)>12
draft=run('inspect-correction',{'Mode':'inspect','File':str((fixtures/'manual-no-buyer.pdf').resolve())})['Draft']
values=dict(draft['Values'],Buyer=invoices[0]['Buyer'],TaxNumber=invoices[0]['TaxNumber'],Category='住宿费',Subtype='住宿',Date='2026-12-05')
corrected=run('correct',{'Mode':'correct','File':str((fixtures/'manual-no-buyer.pdf').resolve()),'ExpectedHash':draft['PdfSha256'],'ManualEdit':{'Values':values,'Reason':'替票回归：核对购方信息'}})['Invoices'][0]
corrected['Purpose']='Substitute'
items=substitutes+[corrected]
for office in ['excel','wps']:
    target=(out/(office+'-expanded.xlsx')).resolve()
    run(office+'-expand',{'Mode':'export','Office':office,'Month':'2026-12','Source':str(template.resolve()),'TypographySource':str(template.resolve()),'Target':str(target),'Invoices':items})
    history=run(office+'-read-expanded',{'Mode':'history','File':str(target)})['Invoices']
    assert len(history)==len(items) and all(i['Purpose']=='Substitute' for i in history)
    assert next(i for i in history if i['Identity']==corrected['Identity'])['Correction']==corrected['Correction']
    for save in ['excel','wps']:
        saved=(out/(office+'-saved-by-'+save+'.xlsx')).resolve()
        p=subprocess.run([str(helper.resolve()),'--office-resave',save,str(target),str(saved)],capture_output=True,timeout=180,creationflags=subprocess.CREATE_NO_WINDOW)
        assert p.returncode==0,(save,p.stderr)
        after=run(office+'-read-saved-by-'+save,{'Mode':'history','File':str(saved)})['Invoices']
        assert sorted((i['Identity'],i['Purpose'],i['Amount']) for i in after)==sorted((i['Identity'],i['Purpose'],i['Amount']) for i in items)
        assert next(i for i in after if i['Identity']==corrected['Identity'])['Correction']==corrected['Correction']
    for name,address,error in [('amount','F34','替票金额'),('payable','F35','应发金额')]:
        corrupt=(out/(office+'-bad-'+name+'.xlsx')).resolve()
        with zipfile.ZipFile(target) as source,zipfile.ZipFile(corrupt,'w',zipfile.ZIP_DEFLATED) as dest:
            for entry in source.namelist():
                data=source.read(entry)
                if entry.startswith('xl/worksheets/sheet') and entry.endswith('.xml'):
                    xml=E.fromstring(data);ns={'m':'http://schemas.openxmlformats.org/spreadsheetml/2006/main'}
                    if xml.find(".//m:c[@r='E34']",ns) is not None:
                        xml.find(f".//m:c[@r='{address}']/m:v",ns).text='0.01'
                        data=E.tostring(xml,encoding='utf-8',xml_declaration=True)
                dest.writestr(entry,data)
        run(office+'-reject-'+name,{'Mode':'history','File':str(corrupt)},error)
print('PASS edge checks',len(checks))
