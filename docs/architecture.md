# Architecture

Desktop owns WPF views, MVVM state, job orchestration and optional updates. Core owns immutable invoice/company records, eligibility checks and the embedded default JSON. Worker owns ZIP discovery, PdfPig extraction, PDFium rendering, workbook packages and isolated Office COM automation.

The desktop publish compiles Worker source files into the executable. Bootstrap dispatches --worker before WPF initialization. Each expensive task still uses a separate process. Native and managed dependencies are cached locally for single-file deployment. The standalone Worker project remains available for engine development.

The template is an embedded resource. Input invoices and historical workbooks are read-only. Exports are generated in temporary workbooks and independently verified before publication. Company identity, selected month and invoice uniqueness are checked before inclusion. PDF previews do not constitute authenticity verification.

The updater requires a configured HTTPS manifest and RSA signature public key. It verifies SHA256 and signature, requires user action and protects unfinished tasks. A separate copied helper performs executable replacement. End-to-end real-server updating is not yet accepted.

## Structured invoice recognition (0.2.8)

`Invoices.Parse` delegates to `RecognitionInvoices`. `RecognitionLayout` retains page/glyph coordinates and normalized reading lines. PdfPig is the primary text reader; `RecognitionPdfium` uses the already shipped PDFium character APIs for PDFs rejected by PdfPig (observed with indirect railway CID font metadata). This is text-layer extraction, not OCR. Neither engine rewrites the input. Preview and recognition share one PDFium initializer.

Railway, normal and special electronic-invoice titles are positively matched in the header. Unknown or competing titles fail. Railway admission additionally requires route/train, seat, dated departure, ticket number and labeled fare. General admission requires ordered project columns, totals, gross total and a separately bounded buyer region. Passenger flags must agree with a complete journey table; fuel flags must agree with the items. The invoice identity is extracted after its header label; bank accounts elsewhere do not participate.

`RecognitionClassification` accepts only `InvoiceItem` records and validated `RecognitionFeatures`; it has no access to the invoice text, seller, remarks or route addresses. Independent rules combine item tax-category labels, descriptions and explicit business evidence. Zero matches and conflicting matches fail. Separate understood mixed-category items map to Other under the existing whole-invoice rule. The generic passenger type is retained when the transport field does not establish taxi travel. Other is an explicit set of understood goods/services, never the failed-parser default.

The contract retains optional kind, subtype, rule version, text engine and item positions. Automatic parsing requires buyer name and tax ID. Core eligibility requires complete, company-matching effective values, which may include explicitly audited manual supplementation under the 0.2.9 policy. Historical files without correction metadata are reparsed automatically, so older workbooks with missing buyer identity or incorrectly classified daily amounts can fail validation. Export reparses every original PDF, reapplies validated corrections where present, and checks its hash and all business fields before creating previews or invoking Office.

Multi-page support currently requires the same invoice identity and kind, continuous explicit page counters, complete per-page buyer/table structures, identical overall controls, and aggregate detail reconciliation. Unknown annex/continuation layouts are rejected explicitly; broad real-world multi-page support is not claimed. Additional tax/category names and non-standard layouts require labeled fixtures before expanding support.

## Manual corrections and identity evidence (0.2.9)

`RecognitionIdentity` distinguishes associated/original invoice labels from current identity and requires independent complete invoice blocks before reporting multiple invoices. Unresolved competing numbers without those blocks produce an identity conflict. Railway and general branches still require their own affirmative structural checks.

Lodging uses an explicit check-in date first; otherwise issue date minus recognized days/nights, defaulting to one day. A generic consumption date does not establish check-in. The source records the inference; conflicting check-in dates fail for manual confirmation.

`RecognitionCorrections` separates immutable automatic values and errors from manual values and revisions. `inspect` creates a hash-bound draft, `correct` validates edits against original structure, identity and monetary controls, and `Replay` rechecks saved corrections. Missing buyer identity can be supplied manually, while company/month/duplicate checks remain active. Dates and classification can be confirmed without rewriting the source PDF. Hard structural/money errors cannot be bypassed by filling the form.

Desktop keeps an isolated editable draft beneath preview key information. Unsaved drafts lock conflicting task actions. Successful saves replace the row result and refresh selection/statistics; failed saves retain input. Historical rows remain read-only.

`RecognitionWorkbookCorrections` writes a namespaced Custom XML part with a relationship from Workbook (`xl/_rels/workbook.xml.rels`), following the [WorkbookPart CustomXmlPart model](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.packaging.workbookpart.addcustomxmlpart?view=openxml-2.20.0). Readers resolve relationships rather than assuming a fixed filename, because native Office saves may rename parts. Legacy package-root relations can be read, but new files use Workbook relations. Writer preserves unrelated XML parts; reader rejects duplicate/conflicting correction identities. Export writes metadata after native Office processing, and WorkbookVerifier compares saved audits. Native Excel/WPS cross-save and history tests are recorded in [0.2.9 validation](recognition-validation-0.2.9.zh-CN.md).
