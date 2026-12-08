"""Single-sheet, frozen-header, no-footer-insertion real Office regression."""
from pathlib import Path
import json, subprocess, sys, zipfile
from lxml import etree as E

exe, baseline, catalog, typography, output=map(Path,sys.argv[1:]);output.mkdir(parents=True,exist_ok=True)
ns={'m':'http://schemas.openxmlformats.org/spreadsheetml/2006/main'}
N='{'+ns['m']+'}'
results=[]
def work(name,data):
    job=output/(name+'.json');data['WorkDirectory']=str((output/name).resolve());job.write_text(json.dumps(data),encoding='utf-8')
    p=subprocess.run([str(exe.resolve()),'--worker',str(job.resolve())],capture_output=True,timeout=240,creationflags=subprocess.CREATE_NO_WINDOW)
    job.with_suffix('.stderr.txt').write_bytes(p.stderr)
    r=json.loads(Path(str(job)+'.result.json').read_text(encoding='utf-8-sig'));assert p.returncode==0,(name,r)
    return r
def part(z):
    w=E.fromstring(z.read('xl/workbook.xml'));sheet=next(s for s in w.find(N+'sheets') if s.get('name')=='已开票')
    rid=sheet.get('{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id')
    r=E.fromstring(z.read('xl/_rels/workbook.xml.rels'));target=next(s.get('Target') for s in r if s.get('Id')==rid)
    return target.lstrip('/') if target.startswith('/') else 'xl/'+target
source=output/'legacy-footer-blank.xlsx'
with zipfile.ZipFile(baseline) as z,zipfile.ZipFile(source,'w',zipfile.ZIP_DEFLATED) as dest:
    active=part(z)
    for entry in z.namelist():
        data=z.read(entry)
        if entry==active:
            x=E.fromstring(data);rows=x.find(N+'sheetData')
            for row in rows:
                for cell in list(row):
                    if cell.get('r') in ['E34','F34','E35','F35','A36']:row.remove(cell)
            strings=[ ''.join(e.itertext()) for e in E.fromstring(z.read('xl/sharedStrings.xml'))] if 'xl/sharedStrings.xml' in z.namelist() else []
            def value(c):
                v=c.find(N+'v')
                return strings[int(v.text)] if c.get('t')=='s' else ''.join(c.itertext())
            total=int(next(c.get('r')[1:] for c in x.findall('.//m:c',ns) if c.get('r','').startswith('A') and value(c)=='总计'))
            marker=str(total+3)
            row=next((r for r in rows if r.get('r')==marker),None)
            if row is None:row=E.SubElement(rows,N+'row',r=marker)
            for c in list(row):
                if c.get('r')=='A'+marker:row.remove(c)
            c=E.SubElement(row,N+'c',r='A'+marker,t='inlineStr');E.SubElement(E.SubElement(c,N+'is'),N+'t').text='KEEP_BELOW_FOOTER'
            def column(cell):
                value=0
                for letter in cell.get('r').rstrip('0123456789'):value=value*26+ord(letter)-64
                return value
            row[:]=sorted(row,key=column)
            rows[:]=sorted(rows,key=lambda r:int(r.get('r')))
            data=E.tostring(x,encoding='utf-8',xml_declaration=True)
        dest.writestr(entry,data)
cases=[c for c in json.loads(catalog.read_text(encoding='utf-8-sig')) if not c.get('Error')][:2]
invoices=[work('parse-'+str(i),{'Mode':'parse','File':c['Path']})['Invoices'][0] for i,c in enumerate(cases)]
invoices[1]['Purpose']='Substitute'
for office in ['excel','wps']:
    target=(output/(office+'.xlsx')).resolve()
    common={'Mode':'export','Office':office,'Month':'2026-12','TypographySource':str(typography.resolve()),'Invoices':invoices}
    work(office,dict(common,Source=str(source.resolve()),Target=str(target)))
    for name,file in [(office,target)]:
        with zipfile.ZipFile(file) as z:
            w=E.fromstring(z.read('xl/workbook.xml'));assert [s.get('name') for s in w.find(N+'sheets')]==['已开票'],'导出包含多余sheet'
            x=E.fromstring(z.read(part(z)));pane=x.find('.//m:pane',ns)
            assert pane is not None and pane.get('state') in ['frozen','frozenSplit'] and float(pane.get('ySplit','0'))==1 and float(pane.get('xSplit','0'))==0,'首行未冻结'
            cells={c.get('r'):c for c in x.findall('.//m:sheetData/m:row/m:c',ns)}
            strings=[''.join(e.itertext()) for e in E.fromstring(z.read('xl/sharedStrings.xml'))] if 'xl/sharedStrings.xml' in z.namelist() else []
            marker=cells['A36'];marker_text=strings[int(marker.find(N+'v').text)] if marker.get('t')=='s' else ''.join(marker.itertext())
            assert marker_text.strip()=='KEEP_BELOW_FOOTER','总计后插入行导致下方内容被移动'
            styles=E.fromstring(z.read('xl/styles.xml'));xf=list(styles.find(N+'cellXfs'));fills=list(styles.find(N+'fills'))
            for row in [34,35]:
                for col in 'ABCDEF':
                    c=cells.get(f'{col}{row}');idx=int(c.get('s','0')) if c is not None else 0
                    pattern=fills[int(xf[idx].get('fillId','0'))].find(N+'patternFill')
                    assert pattern is None or pattern.get('patternType') in [None,'none'],'底部两行仍有背景填充'
        print('PASS',name,'single-sheet/freeze/no-insert/no-fill',flush=True);results.append(name)
    history=work(office+'-read',{'Mode':'history','File':str(target)})['Invoices']
    appended=(output/(office+'-append.xlsx')).resolve();work(office+'-append',dict(common,Source=str(target),Target=str(appended),NewWorkbook=False,Invoices=history))
    reread=work(office+'-append-read',{'Mode':'history','File':str(appended)})['Invoices'];assert len(reread)==2
(output/'checks.json').write_text(json.dumps(results),encoding='utf-8')
