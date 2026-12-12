using System.Globalization;

internal static class RecognitionCorrections
{
    public static Invoice Apply(InputPdf input, InvoiceManualEdit edit, InvoiceCorrectionAudit? previous = null)
    {
        if (string.IsNullOrWhiteSpace(edit.Reason)) throw new InvalidDataException("人工纠正原因必填");
        Invoice? automatic = null; string? error = null;
        try { automatic = Invoices.Parse(input); }
        catch (InvalidDataException ex) { error = ex.Message; }
        var result = RecognitionInvoices.Parse(input, edit.Values);
        if (previous != null) Replay(input, previous);
        var audit = new InvoiceCorrectionAudit(1, input.Sha256, automatic == null ? Inspect(input).Values : InvoiceValues.From(automatic), error,
            new(InvoiceValues.From(result), edit.Reason.Trim()), DateTimeOffset.UtcNow.ToString("O"), previous == null ? [] : [..previous.Revisions ?? [], new(previous.Edit, previous.AppliedUtc)]);
        return result with { Correction = audit };
    }

    public static Invoice Revalidate(Invoice invoice)
    {
        var hash = Invoices.Hash(File.ReadAllBytes(invoice.Path));
        if (!hash.Equals(invoice.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("导出校验失败：PDF原件已变化，请重新识别");
        var input = new InputPdf(invoice.Path, invoice.Origin, hash);
        if (invoice.Correction == null) return Invoices.Parse(input);
        return Replay(input, invoice.Correction) with { SourceFiles = invoice.SourceFiles };
    }

    public static Invoice Replay(InputPdf input, InvoiceCorrectionAudit audit)
    {
        var hash = input.Sha256;
        if (audit.Version != 1 || !hash.Equals(audit.PdfSha256, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(audit.Edit.Reason)
            || !DateTimeOffset.TryParse(audit.AppliedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)) throw new InvalidDataException("人工纠正记录无效或原件摘要不一致");
        var result = RecognitionInvoices.Parse(input, audit.Edit.Values);
        if (InvoiceValues.From(result) != (audit.Edit.Values with { Subtype = ConsumptionTypes.Canonical(audit.Edit.Values.Subtype) })) throw new InvalidDataException("人工纠正记录与重新校验字段不一致");
        return result with { Correction = audit };
    }

    public static InvoiceDraft Inspect(InputPdf input)
    {
        try { var invoice = Invoices.Parse(input); return new(InvoiceValues.From(invoice), "请对照PDF原件核对。住宿归属日可人工确认。", input.Sha256); }
        catch (InvalidDataException ex)
        {
            var partial = RecognitionInvoices.InspectPartial(input);
            if (partial == null) throw;
            var values = new InvoiceValues(partial.Number ?? "", partial.Code ?? "", partial.IssueDate ?? "",
                partial.Date ?? partial.IssueDate ?? "", partial.Category ?? "", partial.Amount ?? 0m,
                partial.Buyer ?? "", partial.TaxNumber ?? "", partial.Subtype ?? "");
            return new(values, ex.Message + "；已读字段供核对，保存时会重新校验原件和金额。", input.Sha256);
        }
    }
}
