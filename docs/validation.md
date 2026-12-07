# Validation status

Version 0.2.0, Windows x64 functional preview, 2026-12-07.

The English-layout source tree was rebuilt successfully. The release executable is 73,019,894 bytes (73.02 MB), SHA256 259BDB489C19CA2A128882A1FFFCA291E2CD908E1157C6695D093C40F7A25210. This exactly matches the preceding UI-interaction release, confirming that directory organization did not change its executable content.

The rebuilt release passed --self-test and the existing real-PDF integration check. Self-test covers 20 state rules, company/month locking, selection/filtering, protected historical rows, confirmation-based removal, WPF layouts/animation, mixed file/folder importing, large currency display, PDF refitting and offline update signature checks. The independent update helper path and executable hash are also checked in the single-file build.

Existing developer validation covered Excel and WPS creation, append and original-PDF extraction; corrupt historical totals and malformed PDF/ZIP cases were rejected. No real invoice fixtures or exported workbooks are included in Git. Standalone --integration-test requires an external local invoice catalog and is not reproducible from public source alone.

Run the UI self-test on Windows after publishing:

```powershell
$p = Start-Process 'artifacts/publish/win-x64/Chengwei.Reimbursement.Desktop.exe' -ArgumentList '--self-test' -Wait -PassThru
$p.ExitCode
```

Self-test logs may be located in the .NET single-file extraction cache. Exit code zero means the checks passed. Optional --capture renders clearly labeled demonstration layouts; it does not certify all native mouse/keyboard interactions.

Not accepted: 99.9% recognition on an independent labeled dataset; clean WPS-only machines; broad Office/version compatibility; real update-server installation/rollback; every exceptional resource scenario. PDF recognition is local and is not authenticity verification.
