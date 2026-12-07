# Architecture

Desktop owns WPF views, MVVM state, job orchestration and optional updates. Core owns immutable invoice/company records, eligibility checks and the embedded default JSON. Worker owns ZIP discovery, PdfPig extraction, PDFium rendering, workbook packages and isolated Office COM automation.

The desktop publish compiles Worker source files into the executable. Bootstrap dispatches --worker before WPF initialization. Each expensive task still uses a separate process. Native and managed dependencies are cached locally for single-file deployment. The standalone Worker project remains available for engine development.

The template is an embedded resource. Input invoices and historical workbooks are read-only. Exports are generated in temporary workbooks and independently verified before publication. Company identity, selected month and invoice uniqueness are checked before inclusion. PDF previews do not constitute authenticity verification.

The updater requires a configured HTTPS manifest and RSA signature public key. It verifies SHA256 and signature, requires user action and protects unfinished tasks. A separate copied helper performs executable replacement. End-to-end real-server updating is not yet accepted.
