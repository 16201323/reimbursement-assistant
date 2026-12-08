"""Check the real worker protocol against an external private invoice catalog."""
import argparse
from decimal import Decimal
import json
from pathlib import Path
import subprocess
import unicodedata


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("executable", type=Path)
    parser.add_argument("cases", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--template", type=Path)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    results = []
    invoices = []

    def worker(name, request, expected_error=None):
        job = args.output / (name + ".json")
        request["WorkDirectory"] = str((args.output / name).resolve())
        job.write_text(json.dumps(request, ensure_ascii=False), encoding="utf-8")
        run = subprocess.run(
            [str(args.executable.resolve()), "--worker", str(job.resolve())],
            capture_output=True, timeout=240, creationflags=subprocess.CREATE_NO_WINDOW,
        )
        result = json.loads(Path(str(job) + ".result.json").read_text(encoding="utf-8-sig"))
        if expected_error:
            assert run.returncode != 0 and expected_error in (result.get("Error") or ""), (name, result)
        else:
            assert run.returncode == 0 and not result.get("Error"), (name, result)
        results.append({"name": name, "passed": True, "exit_code": run.returncode})
        print("PASS", name, flush=True)
        return result

    for index, case in enumerate(json.loads(args.cases.read_text(encoding="utf-8"))):
        result = worker(f"parse-{index:02}", {"Mode": "parse", "File": case["Path"]}, case.get("Error"))
        if case.get("Error"):
            continue
        invoice = result["Invoices"][0]
        for field in ["Number", "Category", "Amount", "Date", "TaxNumber", "Buyer"]:
            assert invoice[field] == case[field], (index, field, invoice[field], case[field])
        assert invoice["Recognition"]["RuleVersion"] == "2026-12-08.1"
        if "Items" in case:
            assert [i["Name"] for i in invoice["Recognition"]["Items"]] == [unicodedata.normalize("NFKC", text) for text in case["Items"]]
        invoices.append(invoice)

    assert len(invoices) == 13
    assert sum(Decimal(str(i["Amount"])) for i in invoices) == Decimal("5767.72")
    base = invoices[0]
    for field, value, error in [
        ("TaxNumber", "", "税号"),
        ("Buyer", "", "购买方"),
        ("Category", "其他费用", "不一致"),
        ("Amount", base["Amount"] + 1, "不一致"),
        ("Sha256", "0" * 64, "原件已变化"),
    ]:
        changed = dict(base, **{field: value})
        worker("export-reject-" + field, {"Mode": "export", "Invoices": [changed], "Month": "2026-12"}, error)

    if args.template:
        selected = [i for i in invoices if i["Amount"] in [98.63, 31.22]]
        added = next(i for i in invoices if i["Amount"] == 24)
        assert len(selected) == 2
        for office in ["excel", "wps"]:
            first = (args.output / (office + "-new.xlsx")).resolve()
            second = (args.output / (office + "-append.xlsx")).resolve()
            common = {"Mode": "export", "Month": "2026-12", "Office": office, "TypographySource": str(args.template.resolve())}
            worker(office + "-new", dict(common, Source=str(args.template.resolve()), Target=str(first), Invoices=selected, NewWorkbook=True))
            history = worker(office + "-read-new", {"Mode": "history", "File": str(first)})
            assert len(history["Invoices"]) == 2
            worker(office + "-append", dict(common, Source=str(first), Target=str(second), Invoices=history["Invoices"] + [added], NewWorkbook=False))
            history = worker(office + "-read-append", {"Mode": "history", "File": str(second)})
            assert len(history["Invoices"]) == 3
            assert sum(Decimal(str(i["Amount"])) for i in history["Invoices"]) == Decimal("153.85")

    report = {"checks": results, "parsed": 13, "rejected_missing_tax": 1, "accepted_total": "5767.72"}
    (args.output / "summary.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"全部{len(results)}项发布程序检查通过", flush=True)


if __name__ == "__main__":
    main()
