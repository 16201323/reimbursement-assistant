using System.Globalization;
using System.Text.RegularExpressions;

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
            var document = RecognitionDocument.Read(input.Path); RecognitionIdentity.CheckIndependentInvoices(document);
            var page = document.Pages[0]; var kind = RecognitionInvoices.Kind(page);
            var numbers = RecognitionIdentity.Numbers(page.Header + "\n" + page.HeaderStream);
            string number = numbers.Length == 1 ? numbers[0] : "";
            var header = page.Lines.FirstOrDefault(l => l.Text.Contains("项目名称") && l.Text.Contains("金额"));
            string party = kind == "铁路电子客票" ? page.Text : header == null ? "" : page.Region(0, header.Y + 3, page.Width / 2, page.Height * .82);
            string Capture(string source, string pattern) => Regex.Match(source, pattern).Groups[1].Value;
            string buyer = Capture(party, kind == "铁路电子客票" ? @"购买方名称[:：](.+?)(?:统一社会信用代码|纳税人识别号)" : @"名称[:：]([^\r\n]+)");
            string tax = Capture(party, @"(?:统一社会信用代码(?:/纳税人识别号)?|纳税人识别号)[:：]([A-Z0-9]+)");
            var issuedMatch = Regex.Match(page.Header + page.HeaderStream, @"开票日期[:：]?(\d{4})年(\d{1,2})月(\d{1,2})日");
            string issued = issuedMatch.Success ? $"{issuedMatch.Groups[1].Value}-{int.Parse(issuedMatch.Groups[2].Value):00}-{int.Parse(issuedMatch.Groups[3].Value):00}" : "";
            string gross = Capture(page.Text, @"小写\)[:：]?[¥￥](\d+(?:,\d{3})*\.\d{2})(?!\d)");
            decimal.TryParse(gross, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount);
            // 降级提取的价税合计仅来自票面“小写¥”正则，未经项目明细勾稽；在说明中明确标注，
            // 提示该金额仅供核对参考，保存时仍以重新识别/勾稽结果为准（不放宽识别规则）
            return new(new(number, Capture(page.Header, @"发票代码[:：]?(\d{10,12})(?!\d)"), issued, issued, "", amount, buyer, tax, ""), ex.Message + "；价税合计为降级提取，未经明细勾稽，保存时以重新识别结果为准", input.Sha256);
        }
    }
}
