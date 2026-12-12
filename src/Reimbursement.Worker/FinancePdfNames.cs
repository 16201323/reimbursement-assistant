using System.Globalization;
using System.Text.RegularExpressions;

// 财务导出文件名的辅助字段，不改变发票识别资格、金额勾稽或源PDF。
internal static class FinancePdfNames
{
    internal static string Format(int sequence, FinanceInvoiceMetadata? data)
    {
        string Clean(string? value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            var invalid = Path.GetInvalidFileNameChars();
            var safe = new string(value.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
            return safe.Length == 0 ? fallback : safe;
        }
        return $"{sequence:00}_{Clean(data?.Number, "未知票号")}_{Clean(data?.Seller, "未知销方")}_{data?.Amount?.ToString("0.00", CultureInfo.InvariantCulture) ?? "未知金额"}.pdf";
    }

    internal static FinanceInvoiceMetadata Read(string path, Invoice? known = null)
    {
        if (known == null)
        {
            try { known = Invoices.Parse(new(path, Path.GetFileName(path), Invoices.Hash(File.ReadAllBytes(path)))); }
            catch (Exception) { /* 命名字段可缺失，仍允许导出原件。 */ }
        }
        string number = known?.Number ?? "", seller = "";
        decimal? amount = known?.Amount;
        try
        {
            var doc = RecognitionDocument.Read(path);
            if (doc.Pages.Count == 0) return new(number, seller, amount);
            var page = doc.Pages[0];
            if (number.Length == 0) { try { number = RecognitionInvoices.Identity(page).Number; } catch (InvalidDataException) { } }
            var candidates = new List<string>();
            foreach (var p in doc.Pages)
            {
                var header = p.Lines.SingleOrDefault(l => l.Text.Contains("项目名称") && l.Text.Contains("金额") && l.Text.Contains("税额"));
                if (header != null)
                {
                    var rightParty = p.Region(p.Width * .5, header.Y + 3, p.Width, p.Height * .82);
                    candidates.AddRange(Regex.Matches(rightParty, @"名称[:：]([^\r\n]+)").Select(m => m.Groups[1].Value));
                }
                if (header == null && p.Lines.Any(l => RecognitionInvoices.HasItemHeading(l.Text) && l.Text.Contains("税额")))
                {
                    var gross = p.Lines.FirstOrDefault(l => l.Text.Contains("价税合计") && l.Text.Contains("小写"));
                    if (gross != null)
                    {
                        string party = p.Region(0, 0, p.Width * .565, gross.Y - 3);
                        candidates.AddRange(Regex.Matches(party, @"名称[:：]([^\r\n]+)").Select(m => m.Groups[1].Value));
                    }
                }
                candidates.AddRange(p.Lines.SelectMany(l => Regex.Matches(l.Text,
                    @"(?:销售方名称|销方名称|售票单位|开票单位|填开单位)[:：]([^\r\n]+?)(?=填开日期|\r?$)", RegexOptions.Multiline).Select(m => m.Groups[1].Value)));
                if ((known?.Recognition?.Kind ?? page.Header).Contains("铁路"))
                    candidates.AddRange(p.Lines.SelectMany(l => Regex.Matches(l.Text, @"中国铁路[^:：\s]{1,60}?(?:有限责任公司|有限公司)").Select(m => m.Value)));
            }
            var names = candidates.Select(n => Regex.Split(n, "统一社会信用代码|纳税人识别号|地址|电话")[0].Trim())
                .Where(n => n.Length > 0 && n != known?.Buyer).Distinct().ToArray();
            if (names.Length == 1) seller = names[0];
            if (amount == null)
            {
                var totals = Regex.Matches(page.Text, @"[（(]小写[）)][:：]?[¥￥](\d+(?:,\d{3})*\.\d{2})(?!\d)")
                    .Select(m => m.Groups[1].Value.Replace(",", "")).Distinct().ToArray();
                if (totals.Length == 1 && decimal.TryParse(totals[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)) amount = value;
            }
        }
        catch (Exception) { /* 未支持票面字段不猜测，以“未知”命名。 */ }
        return new(number, seller, amount);
    }
}
