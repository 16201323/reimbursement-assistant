from pathlib import Path
import json,zipfile,subprocess
from lxml import etree as ET
r=Path.cwd();base=r/'artifacts/compact-final/multiline'; ns='http://schemas.openxmlformats.org/spreadsheetml/2006/main';q=lambda s:'{'+ns+'}'+s
results=[]
for office in ['excel','wps']:
 for kind in ['rich','formula']:
  source=base/(office+'-corrected.xlsx'); seed=base/(office+'-'+kind+'-seed.xlsx')
  with zipfile.ZipFile(source) as zin,zipfile.ZipFile(seed,'w',zipfile.ZIP_DEFLATED) as zout:
   for name in zin.namelist():
    data=zin.read(name)
    if name.startswith('xl/worksheets/sheet') and name.endswith('.xml'):
     tree=ET.fromstring(data)
     for c in tree.iter(q('c')):
      if '人工修改[' not in ''.join(c.itertext()):continue
      for child in list(c):c.remove(child)
      if kind=='rich':
       c.set('t','inlineStr');i=ET.SubElement(c,q('is'));rr=ET.SubElement(i,q('r'));ET.SubElement(ET.SubElement(rr,q('rPr')),q('b'));ET.SubElement(rr,q('t')).text='原有备注'
      else:c.set('t','str');ET.SubElement(c,q('f')).text='"原有备注"';ET.SubElement(c,q('v')).text='原有备注'
     data=ET.tostring(tree,encoding='utf-8',xml_declaration=True)
    zout.writestr(name,data)
  req=json.loads((base/(office+'-append.json')).read_text(encoding='utf-8'));req['Source']=str(seed);req['Target']=str(base/(office+'-'+kind+'-result.xlsx'));req['WorkDirectory']=str(base/(office+'-'+kind+'-work'))
  job=base/(office+'-'+kind+'-job.json');job.write_text(json.dumps(req),encoding='utf-8');p=subprocess.run([str(r/'artifacts/release/preview/ReimbursementAssistant-0.2.10-win-x64.exe'),'--worker',str(job)],capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW,timeout=120)
  assert p.returncode==0,Path(str(job)+'.result.json').read_text(encoding='utf-8-sig')
  with zipfile.ZipFile(req['Target']) as z:
   xmls=[ET.fromstring(z.read(n)) for n in z.namelist() if n.startswith('xl/worksheets/sheet') and n.endswith('.xml')]
   notes=[c for x in xmls for c in x.iter(q('c')) if '原有备注' in ''.join(c.itertext())]
   assert notes
   assert any(c.find(q('f')) is not None for c in notes) if kind=='formula' else any(c.find('.//'+q('b')) is not None for c in notes)
  results.append(dict(office=office,kind=kind,passed=True));print(results[-1],flush=True)
(base/'preserved-notes.json').write_text(json.dumps(results,indent=2))
