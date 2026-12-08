"""Real worker/Office regression for invoice purposes; fixtures remain private."""
import argparse
import json
from pathlib import Path
import subprocess
from decimal import Decimal

p = argparse.ArgumentParser()
p.add_argument('executable', type=Path)
p.add_argument('cases', type=Path)
p.add_argument('template', type=Path)
p.add_argument('output', type=Path)
a = p.parse_args()
a.output.mkdir(parents=True, exist_ok=True)
results = []

def worker(name, request, error=None):
    job = a.output / (name + '.json')
    request['WorkDirectory'] = str((a.output / name).resolve())
    job.write_text(json.dumps(request, ensure_ascii=False), encoding='utf-8')
    run = subprocess.run([str(a.executable.resolve()), '--worker', str(job.resolve())],
                         capture_output=True, timeout=240, creationflags=subprocess.CREATE_NO_WINDOW)
    result = json.loads(Path(str(job) + '.result.json').read_text(encoding='utf-8-sig'))
    if error:
        assert run.returncode != 0 and error in (result.get('Error') or ''), (name, result)
    else:
        assert run.returncode == 0 and not result.get('Error'), (name, result)
    results.append({'name': name, 'passed': True})
    (a.output / 'results.json').write_text(json.dumps(results, ensure_ascii=False, indent=2), encoding='utf-8')
    print('PASS', name, flush=True)
    return result

cases = json.loads(a.cases.read_text(encoding='utf-8-sig'))
valid = [c for c in cases if not c.get('Error')]
invoices = [worker('parse-' + str(n), {'Mode': 'parse', 'File': c['Path']})['Invoices'][0]
            for n, c in enumerate(valid[:3])]
assert len(invoices) == 3
monthly = dict(invoices[0], Purpose='Monthly')
sub = dict(invoices[1], Purpose='Substitute')
sub2 = dict(invoices[2], Purpose='Substitute')
common = {'Mode': 'export', 'Month': monthly['Date'][:7], 'TypographySource': str(a.template.resolve())}
worker('duplicate-cross-purpose', dict(common, Invoices=[monthly, dict(monthly, Purpose='Substitute')]), '重复')
worker('unknown-purpose', dict(common, Invoices=[dict(monthly, Purpose='Unknown')]), '用途')
for office in ['excel', 'wps']:
    for label, items in [('mixed', [monthly, sub]), ('sub-only', [sub]), ('monthly-only', [monthly])]:
        target = (a.output / f'{office}-{label}.xlsx').resolve()
        worker(f'{office}-{label}', dict(common, Office=office, Source=str(a.template.resolve()),
               Target=str(target), Invoices=items, NewWorkbook=True))
        history = worker(f'{office}-{label}-read', {'Mode': 'history', 'File': str(target)})['Invoices']
        assert sorted((i['Identity'], i['Purpose']) for i in history) == sorted((i['Identity'], i['Purpose']) for i in items)
        assert sum(Decimal(str(i['Amount'])) for i in history) == sum(Decimal(str(i['Amount'])) for i in items)
        appended = (a.output / f'{office}-{label}-append.xlsx').resolve()
        worker(f'{office}-{label}-append', dict(common, Office=office, Source=str(target),
               Target=str(appended), Invoices=history + [sub2], NewWorkbook=False))
        restored = worker(f'{office}-{label}-append-read', {'Mode': 'history', 'File': str(appended)})['Invoices']
        assert len(restored) == len(items) + 1
print('PASS all purpose/Office checks', len(results))
