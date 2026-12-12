using System.Text.RegularExpressions;

internal static class RecognitionIdentity
{
    internal const string TitlePattern = @"电子发票\((?:普通发票|增值税专用发票|铁路电子客票|航空运输电子客票行程单)\)|增值税电子(?:普通|专用)发票";
    internal static string WithoutReferences(string text) => Regex.Replace(text,
        @"(?:原(?:始)?|关联|对应|蓝字|红字|被红冲|换开前)发票号码[:：]?\d+", "");
    internal static string[] Numbers(string text) => Regex.Matches(WithoutReferences(text), @"发票号码[:：]?(\d{20}|\d{8,12})(?!\d)")
        .Select(m => m.Groups[1].Value).Distinct().ToArray();

    public static void CheckIndependentInvoices(RecognitionDocument document)
    {
        var identities = new List<string>();
        foreach (var page in document.Pages)
        {
            var glyphs = page.Glyphs.ToArray();
            var stream = string.Concat(glyphs.Select(g => RecognitionPage.Normalize(g.Text)));
            var offsets = new List<(int Offset, RecognitionGlyph Glyph)>(); int offset = 0;
            foreach (var glyph in glyphs) { offsets.Add((offset, glyph)); offset += RecognitionPage.Normalize(glyph.Text).Length; }
            var anchors = Regex.Matches(stream, TitlePattern).Select(m => offsets.Last(x => x.Offset <= m.Index).Glyph.Y)
                .Concat(page.Lines.Where(l => Regex.IsMatch(l.Text, TitlePattern)).Select(l => l.Y))
                .OrderByDescending(y => y).Aggregate(new List<double>(), (list, y) => { if (!list.Any(v => Math.Abs(v - y) < 8)) list.Add(y); return list; });
            for (int i = 0; i < anchors.Count; i++)
            {
                double bottom = i + 1 < anchors.Count ? anchors[i + 1] + 15 : 0;
                var block = page.Region(0, bottom, page.Width, anchors[i] + 20);
                var header = page.Region(0, Math.Max(bottom, anchors[i] - page.Height * .2), page.Width, anchors[i] + 20);
                var numbers = Numbers(header);
                bool issue = Regex.IsMatch(header, @"开票日期[:：]?\d{4}[-年]\d{1,2}[-月]\d{1,2}");
                bool buyer = block.Contains("购买方名称") || Regex.IsMatch(block, @"名称[:：].+") && block.Contains("纳税人识别号");
                bool general = RecognitionInvoices.HasItemHeading(block) && block.Contains("税额") && block.Contains("价税合计");
                bool railway = block.Contains("电子客票号") && (block.Contains("退票费")
                    || block.Contains("票价") && Regex.IsMatch(block, @"站[A-Z]?\d{1,5}.*站"));
                bool air = block.Contains("航班号") && block.Contains("电子客票号码") && block.Contains("民航发展基金")
                    && Regex.IsMatch(block, @"填开日期[:：]?\d{4}[-/年]\d{1,2}[-/月]\d{1,2}");
                if (numbers.Length == 1 && buyer && (issue && (general || railway) || air)) identities.Add(numbers[0]);
            }
        }
        if (identities.Distinct().Count() > 1) throw new InvalidDataException("识别失败：含多张发票：发现多个完整独立票面及各自身份");
        // Repeated pages of the same invoice are handled by the explicit pagination/detail controls, not by counting IDs.
    }
}
