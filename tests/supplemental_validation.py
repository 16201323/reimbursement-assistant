import pathlib,json,zipfile,subprocess,hashlib
R=pathlib.Path.cwd(); O=R/'artifacts/full-validation-20261207'; E=R/'artifacts/release/preview/ReimbursementAssistant-0.2.9-win-x64.exe'; pdf=R/'artifacts/recognition-checks/manual-stay.pdf'; rows=[]
def call(name,req):
 j=O/(name+'.json'); req['WorkDirectory']=str(O/name); j.write_text(json.dumps(req),encoding='utf-8'); p=subprocess.run([str(E),'--worker',str(j)],creationflags=subprocess.CREATE_NO_WINDOW,timeout=60); return p.returncode,json.loads(pathlib.Path(str(j)+'.result.json').read_text(encoding='utf-8-sig'))
with zipfile.ZipFile(O/'inner.zip','w') as z:z.write(pdf,'same.pdf')
with zipfile.ZipFile(O/'outer.zip','w') as z:z.write(O/'inner.zip','a/inner.zip');z.write(pdf,'same.pdf');z.writestr('ignore.txt','ignore')
code,v=call('nested-discovery',dict(Mode='discover',Inputs=[str(O/'outer.zip')]))
files=v.get('Files',[]); rows.append(dict(name='nested ZIP same names',passed=code==0 and len(files)==2 and len({x['Path'] for x in files})==2 and all(hashlib.sha256(pathlib.Path(x['Path']).read_bytes()).digest()==hashlib.sha256(pdf.read_bytes()).digest() for x in files)))
(O/'broken.zip').write_bytes(b'bad zip')
code,v=call('bad-package-isolation',dict(Mode='discover',Inputs=[str(O/'broken.zip'),str(pdf)])); rows.append(dict(name='bad ZIP isolated',passed=code==0 and len(v.get('Files',[]))==1 and len(v.get('Errors',[]))==1))
(O/'broken.pdf').write_bytes(b'bad pdf');code,v=call('bad-pdf',dict(Mode='parse',File=str(O/'broken.pdf')));rows.append(dict(name='bad PDF rejected',passed=code!=0 and bool(v.get('Error'))))
code,v=call('engine',dict(Mode='test'));rows.append(dict(name='business config engine',passed=code==0))
(O/'supplemental.json').write_text(json.dumps(rows,indent=2)); print(rows)
