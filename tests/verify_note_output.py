from pathlib import Path
import zipfile,xml.etree.ElementTree as ET,json
root=Path('artifacts/compact-final/final-protocol'); ns={'m':'http://schemas.openxmlformats.org/spreadsheetml/2006/main'};results=[]
for p in root.glob('*.xlsx'):
 if 'bad-record' in p.name:continue
 with zipfile.ZipFile(p) as z:
  texts=[]
  shared=[]
  if "xl/sharedStrings.xml" in z.namelist(): shared=["".join(e.itertext()) for e in ET.fromstring(z.read("xl/sharedStrings.xml"))]
  for n in z.namelist():
   if n.startswith('xl/worksheets/sheet') and n.endswith('.xml'):
    tree=ET.fromstring(z.read(n))
    for c in tree.findall('.//m:c',ns):
     txt=''.join(c.itertext()) if c.get('t')=='inlineStr' else (shared[int(c.find('m:v',ns).text)] if c.get('t')=='s' else (c.find('m:v',ns).text or '') if c.get('t')=='str' and c.find('m:v',ns) is not None else '')
     if '人工修改[' in txt:
      assert txt.count('再次核对入住日')<=1,(p,txt)
      texts.append(txt)
  assert texts,p
  results.append({'file':p.name,'notes':texts,'passed':True})
(root/'notes-checks.json').write_text(json.dumps(results,ensure_ascii=False,indent=2),encoding='utf-8')
print(len(results),'workbooks: notes present and multiline reason not duplicated')
