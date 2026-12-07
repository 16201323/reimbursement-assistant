import pathlib,json,subprocess,time,statistics,hashlib
R=pathlib.Path.cwd(); O=R/'artifacts/full-validation-20261207'; O.mkdir(exist_ok=True)
E=R/'artifacts/release/preview/ReimbursementAssistant-0.2.9-win-x64.exe'
rows=[]
def run(name,args):
 t=time.perf_counter()
 with (O/(name+'.log')).open('w',encoding='utf-8') as f: p=subprocess.run(list(map(str,args)),stdout=f,stderr=subprocess.STDOUT,timeout=1800,creationflags=subprocess.CREATE_NO_WINDOW)
 rows.append(dict(name=name,exit=p.returncode,seconds=time.perf_counter()-t)); (O/'runs.json').write_text(json.dumps(rows,indent=2)); print(rows[-1],flush=True)
run('recognition',[R/'tests/RecognitionChecks/bin/Release/net10.0-windows/RecognitionChecks.exe',R/'artifacts/recognition-cases.json'])
run('protocol',['python','-X','utf8','tests/RecognitionChecks/verify_worker.py',E,R/'artifacts/recognition-cases.json',O/'protocol','--template',R/'assets/templates/reimbursement-template.xlsx'])
run('corrections',['python','-X','utf8','tests/RecognitionChecks/verify_corrections.py',E,R/'artifacts/recognition-checks',O/'corrections',R/'assets/templates/reimbursement-template.xlsx','--real-cases',R/'artifacts/recognition-cases.json','--resave-helper',R/'tests/RecognitionChecks/bin/Release/net10.0-windows/RecognitionChecks.exe'])
run('ui',[E,'--correction-test',R/'artifacts/recognition-checks',O/'ui'])
run('self',[E,'--self-test'])
for n in range(30):
 case=json.loads((R/'artifacts/recognition-cases.json').read_text(encoding='utf-8'))[n%14]
 job=O/f'perf-{n}.json'; job.write_text(json.dumps(dict(Mode='parse',File=case['Path'],WorkDirectory=str(O/f'perf-{n}'))),encoding='utf-8')
 run(f'perf-{n}',[E,'--worker',job])
print('DONE',flush=True)
