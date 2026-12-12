"""Assert against recorded Worker jobs. Run with an isolated audit output directory."""
import json
import sys
from decimal import Decimal as D
from pathlib import Path

root = Path(sys.argv[1])
failed = []
def result(name):
    return json.loads((root / name / "job.json.result.json").read_text(encoding="utf-8-sig"), parse_float=D)
def check(name, ok):
    print("PASS" if ok else "FAIL", name)
    if not ok:
        failed.append(name)
for case in ("subcent-multiple-groups", "missing-image"):
    check(case, bool(result("export-" + case).get("Error")))
for case, file_amount, total in [
        ("zero-unbilled", "24", 24), ("mixed-all", "64", 64),
        ("mixed-invoiced-only", "51.15", 64), ("mixed-uninvoiced-only", "12.85", 64),
        ("lodging-capacity", "20", 20)]:
    summary = result("export-summary-" + case)["Summary"]
    check(case, summary.get("FilePayable") == D(file_amount) and summary["TotalPayable"] == total
          and not summary["Discrepancies"] and not summary["ScreenshotIssues"] and not summary.get("Issues"))
    check(case + " history", result("export-history-" + case)["Month"] == "2026-12")
for kind in ("invalid_meta", "negative_meta", "subcent_meta"):
    summary = result("summary-" + kind)["Summary"]
    check(kind, summary.get("Issues") and summary.get("FilePayable") is None and summary["TotalPayable"] is None)
check("corrected invoice", result("corrected-finance-summarize")["Summary"]["TotalPayable"] == 100)
check("totals", len([d for d in result("summary-total")["Summary"]["Discrepancies"] if "F33" in d["Field"]]) == 2)
for pdf in (root / "geometry-fixtures").glob("*.pdf"):
    if not pdf.stem.startswith("zero-rate"):
        parsed = result("geometry-" + pdf.stem)
        check(pdf.stem, [i["Amount"] for i in parsed.get("Invoices") or []] == [100])
if failed:
    sys.exit(f"{len(failed)} failed")
