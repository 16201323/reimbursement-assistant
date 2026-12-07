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

## 0.2.1 UI and archive changes (2026-12-07)

The key-information header and anomaly description use warning/error colors. Recognized values remain dark. The toggle uses a fixed vector chevron and an invariant white background. Summary shows selected, eligible (including selected) and excluded (including eligible unchecked) counts.

The custom WPF import window was removed. Both import buttons use Windows IFileOpenDialog, with a native additional button to import selected items including directories, or the current directory when nothing is selected. The standard dialog Open button opens directories for navigation. COM creation, options, event subscriptions and customization passed an automated interface check. An actual desktop test was stopped by the user's physical Escape key before full selection/confirmation could be verified; native mixed-selection behavior is not claimed as manually accepted.

SharpCompress 0.50.12 is used in the isolated worker, without requiring installed WinRAR. Actual RAR, ZIP, 7z, TAR and TAR.GZ fixtures passed extraction and original-PDF hash comparison, including the final published executable. XZ/BZip2 and other declared formats depend on library support and have not been independently exercised in this run. Encrypted archives require prior decryption; damaged archives report isolated errors. Tests use local ignored artifacts, never public invoice fixtures.

Before these changes, the revised black-field test failed on the old UI. After changes: Release build 0 errors/0 warnings, 20 state checks, WPF layouts, native COM interfaces, information formatting and preview refitting passed in the development build. The final 0.2.1 package is 74,116,682 bytes (74.12 MB). SHA256: 0A34E375F3618DD087D7AFEC9E767A901598C4C590240B0A540D45F9872F4818. UI self-tests were not rerun after the user's Escape interruption; final headless archive checks passed. Full recognition accuracy and Office compatibility limitations remain unchanged.

## 0.2.2 stable-only updates and native folder import

Current default build channel is Preview. The UI identifies the current channel but offers only stable online updates. GitHub prereleases/drafts and preview manifests are rejected independently. Schema-v2 signatures bind version, asset URL, SHA256, architecture and channel. Release metadata/tag, repository asset path and digest are checked. HTTPS redirects are restricted to GitHub official hosts; body reads time out, downloads can be cancelled, and partial files are removed. Install checks write permission, waits for the old process, atomically replaces the EXE, runs a no-window health probe and waits for the new UI ready marker; failures restore the old bytes and restart the old application. Failure details are shown on the restored app's next startup.

Research sources and the maintainer workflow are documented in updates.zh-CN.md. The earlier custom COM import dialog was replaced with Fluent SplitButton + Microsoft.Win32.OpenFileDialog/OpenFolderDialog. Main click imports PDF/ZIP/RAR; the arrow offers folder import. Drag/drop still accepts folders and files. Archive detection is restricted to actual ZIP/RAR streams as well as supported filename extensions.

Validation performed: existing 20 state checks, WPF layout and preview animation checks passed in the development build; 11 local HTTP update fixtures passed, covering stable discovery/download, prerelease/draft exclusion, preview-manifest exclusion, missing assets, version mismatch, signature/digest failures, cancellation, no stable release and HTTPS downgrade refusal. Final package also passed the headless protocol checks, publisher signature verification (preview correctly not eligible), and update health probe. An invalid executable install in ignored temporary files failed and restored the original bytes. ZIP/RAR import passed; 7z/TAR were rejected. Tests and private signing keys remain outside tracked source.

Live checks: the anonymous GitHub API returned HTTP403 rate limiting, handled without offering updates; the maintainer-authenticated API confirmed HTTP404 for the latest stable release because only prereleases exist. No token is shipped in the application. A stable release was not fabricated/promoted just for testing. Actual folder-selection UI and full successful replacement/restart were not manually accepted: desktop testing was stopped by the user's Escape key. They remain review items, not claimed completed acceptance. Office and 99.9% recognition boundaries are unchanged.

Local Stable-channel build and publisher manifest signature verification also passed; it was not published as a formal release. ZIP/RAR extracted PDFs matched the original SHA256; a 7z renamed to .zip was rejected.

## Startup window restyle and single-window flow

The startup window now uses the program-wide name 报销单批量代填助手 in its title bar and the same dark theme resources as the main window, restyled per the approved mockup: header title with subtitle, two cards with icon chips (document-add / folder), a lock hint before the fixed company/month note, folder icon on the 选择报销单 button and arrow icons on the action buttons. App startup now shows only the startup window; the main window is created hidden and shown only after a choice is made, and 返回启动页 hides the main window while the startup dialog is open. Closing the startup window exits the program (the closing path shuts the worker down). Demo mode keeps the old direct-to-main behavior.

Validation: Release build 0 warnings/0 errors; full --self-test suite passed (26/26 state checks plus XAML/layout/update/interaction checks). A live run confirmed the process exposes exactly one visible window (the startup window, title 报销单批量代填助手) before a choice is made; a window capture verified the dark theme, unified title and icon chips (artifacts/startup-verify.png, DPI-clipped). Home-click hiding behavior was reviewed but not manually driven end-to-end.
