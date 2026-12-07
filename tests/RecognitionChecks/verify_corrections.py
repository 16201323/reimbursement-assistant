"""Exercise correction protocol and workbook round trips using synthetic fixtures."""
import argparse
from copy import deepcopy
import hashlib
import json
from pathlib import Path
import subprocess
import zipfile

import pymupdf


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("executable", type=Path)
    parser.add_argument("fixtures", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("template", type=Path)
    parser.add_argument("--real-cases", type=Path)
    parser.add_argument("--resave-helper", type=Path)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    checks = []

    def worker(name, data, error=None):
        data["WorkDirectory"] = str((args.output / name).resolve())
        request = args.output / (name + ".json")
        request.write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")
        run = subprocess.run([str(args.executable.resolve()), "--worker", str(request.resolve())], capture_output=True, timeout=240, creationflags=subprocess.CREATE_NO_WINDOW)
        result = json.loads(Path(str(request) + ".result.json").read_text(encoding="utf-8-sig"))
        if error:
            assert run.returncode != 0 and error in (result.get("Error") or ""), (name, result)
        else:
            assert run.returncode == 0 and not result.get("Error"), (name, result)
        checks.append({"name": name, "passed": True})
        print("PASS", name, flush=True)
        return result

    original = (args.fixtures / "manual-no-buyer.pdf").resolve()
    before_hash = hashlib.sha256(original.read_bytes()).hexdigest()
    draft = worker("inspect", {"Mode": "inspect", "File": str(original)})["Draft"]
    values = dict(draft["Values"], Category="住宿费", Subtype="住宿", Date="2026-12-05", Buyer="合肥诚纬科技有限公司", TaxNumber="91340102MAKN8GLW7H")
    request = {"Mode": "correct", "File": str(original), "ExpectedHash": draft["PdfSha256"], "ManualEdit": {"Values": values, "Reason": "测试：根据原票人工确认消费子类和日期\n再次核对入住日"}}
    invoice = worker("correct", deepcopy(request))["Invoices"][0]
    assert invoice["Date"] == "2026-12-05" and invoice["Correction"]["AutomaticError"]
    assert hashlib.sha256(original.read_bytes()).hexdigest() == before_hash
    bad = deepcopy(request)
    bad["ManualEdit"]["Reason"] = ""
    worker("empty-reason", bad, "原因必填")
    bad = deepcopy(request)
    bad["ExpectedHash"] = "0" * 64
    worker("stale-original", bad, "原件已变化")
    bad = deepcopy(request)
    bad["ManualEdit"]["Values"]["Amount"] = 999
    worker("altered-amount", bad, "金额")
    missing = (args.fixtures / "manual-no-tax.pdf").resolve()
    bad = deepcopy(request)
    bad["File"] = str(missing)
    bad["ExpectedHash"] = hashlib.sha256(missing.read_bytes()).hexdigest().upper()
    worker("missing-tax-supplemented", bad)

    # Two complete independent invoices stacked on a single page, not merely two numbers.
    packed = (args.output / "two-on-one-page.pdf").resolve()
    with pymupdf.open(args.fixtures / "two-invoices.pdf") as source, pymupdf.open() as target:
        page = target.new_page(width=842, height=1190)
        page.show_pdf_page(pymupdf.Rect(0, 0, 842, 595), source, 0)
        page.show_pdf_page(pymupdf.Rect(0, 595, 842, 1190), source, 1)
        target.save(packed)
    worker("two-complete-blocks", {"Mode": "parse", "File": str(packed)}, "含多张发票")
    worker("single-reference", {"Mode": "parse", "File": str((args.fixtures / "reference-number.pdf").resolve())})
    worker("identity-conflict", {"Mode": "parse", "File": str((args.fixtures / "identity-conflict.pdf").resolve())}, "身份冲突")
    if args.real_cases:
        case = next(c for c in json.loads(args.real_cases.read_text(encoding="utf-8")) if c.get("Error"))
        real = worker("real-inspect-missing-tax", {"Mode": "inspect", "File": case["Path"]})["Draft"]
        real_values = dict(real["Values"], Category="其他费用", Subtype="餐饮", TaxNumber="91340102MAKN8GLW7H")
        filled = worker("real-supplement-tax", {"Mode": "correct", "File": case["Path"], "ExpectedHash": real["PdfSha256"], "ManualEdit": {"Values": real_values, "Reason": "本地开发验证：用户确认可人工补录税号"}})["Invoices"][0]
        assert filled["Amount"] == 85 and filled["Correction"]["AutomaticValues"]["TaxNumber"] == ""

    # Add a second distinct synthetic invoice for append without changing the corrected source.
    added_path = (args.output / "added.pdf").resolve()
    with pymupdf.open(original) as source:
        page = source[0]
        area = pymupdf.Rect(545, 40, 841, 65)
        page.add_redact_annot(area, fill=(1, 1, 1))
        page.apply_redactions()
        page.insert_text((550, 55), "发票号码：26300000000000000009", fontname="china-s", fontsize=10)
        source.save(added_path)
    added_draft = worker("inspect-added", {"Mode": "inspect", "File": str(added_path)})["Draft"]
    added_values = dict(added_draft["Values"], Category="住宿费", Subtype="住宿", Date="2026-12-06", Buyer="合肥诚纬科技有限公司", TaxNumber="91340102MAKN8GLW7H")
    added = worker("correct-added", {"Mode": "correct", "File": str(added_path), "ExpectedHash": added_draft["PdfSha256"], "ManualEdit": {"Values": added_values, "Reason": "测试：第二张票人工核对"}})["Invoices"][0]

    for office in ["excel", "wps"]:
        target = (args.output / (office + "-corrected.xlsx")).resolve()
        common = {"Mode": "export", "Month": "2026-12", "Office": office, "TypographySource": str(args.template.resolve())}
        worker(office + "-export", dict(common, Source=str(args.template.resolve()), Target=str(target), Invoices=[invoice], NewWorkbook=True))
        history = worker(office + "-history", {"Mode": "history", "File": str(target)})["Invoices"]
        assert len(history) == 1 and history[0]["Date"] == "2026-12-05"
        assert history[0]["Correction"] == invoice["Correction"]
        output = (args.output / (office + "-appended.xlsx")).resolve()
        worker(office + "-append", dict(common, Source=str(target), Target=str(output), Invoices=history + [added], NewWorkbook=False))
        reread = worker(office + "-read-append", {"Mode": "history", "File": str(output)})["Invoices"]
        assert len(reread) == 2 and sum(i["Amount"] for i in reread) == 200
        assert all(i["Correction"] for i in reread)
        if args.resave_helper:
            for save_kind in ["excel", "wps"]:
                saved = (args.output / (office + "-resaved-by-" + save_kind + ".xlsx")).resolve()
                saved_run = subprocess.run([str(args.resave_helper.resolve()), "--office-resave", save_kind, str(output), str(saved)], capture_output=True, timeout=120, creationflags=subprocess.CREATE_NO_WINDOW)
                assert saved_run.returncode == 0, saved_run.stderr
                after_save = worker(office + "-read-resaved-by-" + save_kind, {"Mode": "history", "File": str(saved)})["Invoices"]
                assert len(after_save) == 2 and all(i["Correction"] for i in after_save)
                assert {i["Number"]: i["Correction"] for i in after_save} == {i["Number"]: i["Correction"] for i in reread}
        # A mismatched metadata hash must not be silently ignored or applied to another PDF.
        corrupt = (args.output / (office + "-bad-record.xlsx")).resolve()
        with zipfile.ZipFile(output) as source, zipfile.ZipFile(corrupt, "w", zipfile.ZIP_DEFLATED) as destination:
            for name in source.namelist():
                content = source.read(name)
                if name == "customXml/reimbursement-corrections.xml":
                    content = content.replace(invoice["Sha256"].encode(), ("0" * 64).encode(), 1)
                destination.writestr(name, content)
        worker(office + "-bad-record", {"Mode": "history", "File": str(corrupt)}, "纠正")

    (args.output / "summary.json").write_text(json.dumps({"checks": checks}, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"全部{len(checks)}项人工纠正检查通过", flush=True)


if __name__ == "__main__":
    main()
