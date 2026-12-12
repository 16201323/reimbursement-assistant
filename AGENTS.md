# Development entry

Read docs/requirements.zh-CN.md and docs/validation.md before development. Use src/Reimbursement.Desktop for UI changes, src/Reimbursement.Core for configuration/rules, and src/Reimbursement.Worker for PDF/Office operations.

Run scripts/Publish.ps1 to create the self-contained Windows x64 release. Never commit artifacts, real invoices, reimbursement exports, runtime settings, logs, signing keys or access tokens. Default company profiles in src/Reimbursement.Core/Config/settings.default.json are intentionally included by the project owner.

Preserve source PDFs and historical workbooks. Keep expensive work isolated from the UI process. Never claim 99.9% recognition or full Excel/WPS compatibility from developer samples. Update docs/validation.md with actual evidence and limitations.

## Release executable naming

Name every locally distributable Windows x64 EXE (Preview and Stable) `诚纬报销单批量代填助手-<version>-win-x64.exe`, for example `诚纬报销单批量代填助手-0.3.2-win-x64.exe`. GitHub Releases automatically rewrites non-ASCII asset filenames. The release script must set the GitHub asset display label to the requested Chinese name, and update SHA256SUMS plus the signed update-manifest URL to use the actual GitHub asset name and URL. The internal .NET assembly name may remain unchanged.
