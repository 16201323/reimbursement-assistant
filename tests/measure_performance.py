import pathlib,json,subprocess,time,psutil,platform,hashlib
R=pathlib.Path.cwd(); O=R/'artifacts/full-validation-20261207'; E=R/'artifacts/release/preview/ReimbursementAssistant-0.2.9-win-x64.exe'
cases=json.loads((R/'artifacts/recognition-cases.json').read_text(encoding='utf-8')); results=[]
for n in range(30):
 c=cases[n%14]; j=O/f'memory-{n}.json'; j.write_text(json.dumps(dict(Mode='parse',File=c['Path'],WorkDirectory=str(O/f'memory-{n}'))),encoding='utf-8')
 t=time.perf_counter(); p=subprocess.Popen([str(E),'--worker',str(j)],creationflags=subprocess.CREATE_NO_WINDOW); monitor=psutil.Process(p.pid); peak=0
 while p.poll() is None:
  try: peak=max(peak,monitor.memory_info().rss)
  except psutil.NoSuchProcess: pass
  time.sleep(.01)
 result=json.loads(pathlib.Path(str(j)+'.result.json').read_text(encoding='utf-8-sig'))
 correct=(p.returncode!=0 and c['Error'] in result.get('Error','')) if c.get('Error') else (p.returncode==0 and result['Invoices'][0]['Number']==c['Number'])
 results.append(dict(iteration=n,seconds=time.perf_counter()-t,peakSampledRssBytes=peak,correct=correct))
(O/'memory-performance.json').write_text(json.dumps(results,indent=2))
(O/'environment.json').write_text(json.dumps(dict(os=platform.platform(),cpu=platform.processor(),logicalCores=psutil.cpu_count(),ramBytes=psutil.virtual_memory().total,exeSha256=hashlib.sha256(E.read_bytes()).hexdigest()),indent=2))
print('memory/performance',len(results),'correct',sum(x['correct'] for x in results))
