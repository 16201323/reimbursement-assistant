using System.Text.RegularExpressions;

internal static partial class RecognitionInvoices
{
    internal const string AirKind = "航空运输电子客票行程单";
    private static readonly string[] AirAmounts =
        ["票价", "燃油附加费", "增值税税率", "增值税税额", "民航发展基金", "其他税费", "合计"];
    private const string AirMoney = @"^(?:CNY|[¥￥])?(\d+(?:,\d{3})*(?:\.\d{1,2})?)$";

    private static Invoice AirItinerary(InputPdf input, RecognitionDocument document, string number, string code,
        string issued, InvoiceValues? edit, bool readBuyer = true)
    {
        if (document.Pages.Count != 1) throw Failure("航空电子行程单仅支持单张单页票面");
        if (number.Length != 20 && readBuyer) throw Failure("航空电子行程单需要20位发票号码");
        var page = document.Pages[0];
        var (buyer, tax) = !readBuyer ? ("", "") : edit == null ? ReadBuyer(AirParty(page), true) : ManualBuyer(edit);
        if (edit != null && (edit.Category != "交通票据" || edit.Subtype is not ("" or "航空乘机")))
            throw Failure("人工费用类别与航空电子行程单不一致");
        if (Regex.IsMatch(page.Text, @"开票状态[:：]?(?:红冲|已红冲|红字|已作废|作废|异常|已冲红|冲红)")
            || Regex.IsMatch(page.Text, @"(?:^|[^A-Z])(?:USD|HKD|EUR|JPY)(?:[¥￥]?\d|$)", RegexOptions.Multiline))
            throw Failure("航空电子行程单为红冲、作废、异常状态或非人民币");
        if (!Regex.IsMatch(page.Text, @"电子客票号码?[:：]?\d{3}-?\d{10}(?!\d)"))
            throw Failure("航空电子行程单电子客票号码缺失或无法定位");

        var controls = ReadAirAmountCells(page);
        decimal ReadAmount(int index)
        {
            string text = RequiredAirAmount(controls[index], AirAmounts[index]);
            return AirCellMoney(text, AirAmounts[index]);
        }
        decimal fare = ReadAmount(0), fuelFee = ReadAmount(1), taxAmount = ReadAmount(3);
        decimal fund = ReadAmount(4), other = ReadAmount(5), total = ReadAmount(6);
        string rate = Unique(controls[2].Where(v => Regex.IsMatch(v, @"^(?:\d{1,2}(?:\.\d+)?%|免税|不征税|\*{1,3})$")),
            "航空电子行程单增值税税率");
        if (total <= 0 || fare + fuelFee + taxAmount + fund + other != total)
            throw Failure("航空电子行程单合计与票价、燃油附加费、税额、民航发展基金及其他税费不一致");

        var dates = ReadAirTravelDates(page);
        if (dates.Select(d => d[..7]).Distinct().Skip(1).Any() && edit == null)
            throw Failure("航空电子行程单跨月，需人工确认报销归属日期");
        var item = new InvoiceItem("航空运输电子客票行程单", total - taxAmount, taxAmount, rate, 1, 0, 0, 0, 0);
        return new(input.Path, input.Origin, input.Sha256, number, issued, dates.Min()!, "乘机日期", "交通票据",
            total, buyer, 1, "", tax, code, Recognition: new(AirKind, "航空乘机", RuleVersion, document.Engine, [item]));
    }

    private static string AirParty(RecognitionPage page) =>
        string.Join("\n", page.Lines.Where(l => l.Text.Contains("购买方名称") || l.Text.Contains("纳税人识别号")).Select(l => l.Text));

    private static decimal? TryAirTotal(RecognitionPage page)
    {
        try { return AirCellMoney(RequiredAirAmount(ReadAirAmountCells(page)[^1], "合计"), "合计"); }
        catch (InvalidDataException) { return null; }
    }

    private static string RequiredAirAmount(IEnumerable<string> candidates, string label) =>
        Unique(candidates.SelectMany(v => Capture(v, AirMoney)), "航空电子行程单" + label);

    private static decimal AirCellMoney(string value, string label) =>
        Money(!value.Contains('.') ? value + ".00" : value[^2] == '.' ? value + "0" : value, label);

    private static string[][] ReadAirAmountCells(RecognitionPage page)
    {
        var lines = page.Lines;
        var headers = lines.Where(l => AirAmounts.All(l.Text.Contains)).ToArray();
        if (headers.Length != 1) throw Failure("航空电子行程单金额表头缺失或冲突");
        var header = headers[0];
        var columns = AirAmounts.Select(header.LabelX).Append(page.Width).ToArray();
        if (!columns.SequenceEqual(columns.Order()) || columns.Distinct().Count() != columns.Length)
            throw Failure("航空电子行程单金额列顺序不符合票面结构");
        // One or two nearby lines can carry values. Stop at the next labelled section, before insurance.
        var footer = lines.FirstOrDefault(l => l.Y < header.Y &&
            Regex.IsMatch(l.Text, "电子客票号码?|保险费|验证码|提示信息|填开日期|填开单位|购买方名称"));
        double bottom = Math.Max(header.Y - page.Unit * 3.5, footer?.Y ?? 0);
        var rows = lines.Where(l => l.Y <= header.Y && l.Y > bottom).ToArray();
        return AirAmounts.Select((label, i) => rows.Select(row =>
        {
            var cell = row.Between(columns[i] - 1.5, columns[i + 1] - 1.5);
            if (row != header) return cell;
            if (!cell.StartsWith(label, StringComparison.Ordinal)) throw Failure("航空电子行程单金额字段位置冲突");
            return cell[label.Length..].TrimStart(':', '：');
        }).Where(v => v.Length > 0).ToArray()).ToArray();
    }

    private static string[] ReadAirTravelDates(RecognitionPage page)
    {
        var headers = page.Lines.Where(l => l.Text.Contains("航班号") && l.Text.Contains("座位等级")
            && l.Text.Contains("日期") && l.Text.Contains("时间")).ToArray();
        if (headers.Length != 1) throw Failure("航空电子行程单航班表头缺失或冲突");
        var header = headers[0];
        double flightX = header.LabelCenter("航班号"), seatX = header.LabelCenter("座位等级");
        double dateX = header.LabelCenter("日期"), timeX = header.LabelCenter("时间");
        if (!(flightX < seatX && seatX < dateX && dateX < timeX)) throw Failure("航空电子行程单航班列冲突");
        var amountHeader = page.Lines.First(l => l.Text.Contains("燃油附加费") && l.Text.Contains("民航发展基金"));
        double timeRight = header.Text.Contains("客票级别") ? (timeX + header.LabelX("客票级别")) / 2 : timeX + page.Unit * 2;
        var dates = new List<string>();
        foreach (var row in page.Lines.Where(l => l.Y < header.Y && l.Y > amountHeader.Y))
        {
            double flightLeft = header.Text.Contains("承运人") ? (header.LabelCenter("承运人") + flightX) / 2 : flightX - page.Unit * 3;
            var flight = row.Between(flightLeft, (flightX + seatX) / 2);
            var date = row.Between((seatX + dateX) / 2, timeRight);
            // Unused itinerary rows and the destination-only line need no separate charge.
            if (flight.Length == 0 && date.Length == 0) continue;
            // The time may start before the right boundary when the date is left-aligned.
            var dateMatch = Regex.Match(date,
                @"^\d{4}(?:年\d{1,2}月\d{1,2}日|[-/]\d{1,2}[-/]\d{2})(?=\d{0,2}(?::\d{0,2})?$)");
            if (!Regex.IsMatch(flight, @"^[A-Z0-9]{2}\d{3,4}[A-Z]?$") || !dateMatch.Success)
                throw Failure("航空电子行程单航班号或乘机日期缺失或无法定位");
            dates.Add(Date(Regex.Match(dateMatch.Value, DatePattern)));
        }
        return dates.Count > 0 ? dates.ToArray() : throw Failure("航空电子行程单乘机日期缺失或无法定位");
    }
}
