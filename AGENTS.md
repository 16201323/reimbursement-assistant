# Development entry

Read docs/requirements.zh-CN.md and docs/validation.md before development. Use src/Reimbursement.Desktop for UI changes, src/Reimbursement.Core for configuration/rules, and src/Reimbursement.Worker for PDF/Office operations.

Run scripts/Publish.ps1 to create the self-contained Windows x64 release. Never commit artifacts, real invoices, reimbursement exports, runtime settings, logs, signing keys or access tokens. Default company profiles in src/Reimbursement.Core/Config/settings.default.json are intentionally included by the project owner.

Preserve source PDFs and historical workbooks. Keep expensive work isolated from the UI process. Never claim 99.9% recognition or full Excel/WPS compatibility from developer samples. Update docs/validation.md with actual evidence and limitations.

## Release executable naming

Name every distributable Windows x64 EXE (Preview and Stable) `ReimbursementAssistant-<version>-win-x64.exe`, for example `ReimbursementAssistant-0.3.2-win-x64.exe`. Keep the `Publish.ps1` and `Publish-GitHubRelease.ps1` asset paths, SHA256SUMS entry, and signed update-manifest URL in sync. The internal .NET assembly name may remain unchanged.
