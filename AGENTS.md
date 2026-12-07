# Development entry

Read docs/requirements.zh-CN.md and docs/validation.md before development. Use src/Reimbursement.Desktop for UI changes, src/Reimbursement.Core for configuration/rules, and src/Reimbursement.Worker for PDF/Office operations.

Run scripts/Publish.ps1 to create the self-contained Windows x64 release. Never commit artifacts, real invoices, reimbursement exports, runtime settings, logs, signing keys or access tokens. Default company profiles in src/Reimbursement.Core/Config/settings.default.json are intentionally included by the project owner.

Preserve source PDFs and historical workbooks. Keep expensive work isolated from the UI process. Never claim 99.9% recognition or full Excel/WPS compatibility from developer samples. Update docs/validation.md with actual evidence and limitations.
