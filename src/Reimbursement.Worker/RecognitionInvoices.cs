using System.Globalization;
using System.Text.RegularExpressions;

internal static class RecognitionInvoices
{
    internal const string RuleVersion = "2026-12-08.1";
    private const string TotalPattern = @"^合计(?<net>[¥￥]?\d+(?:,\d{3})*\.\d{2})(?<tax>[¥￥]?\d+(?:,\d{3})*\.\d{2}|\*{3})$";
    private static string ColumnMoney(RecognitionLine row,double left,double right)
    {
        // Right-aligned amounts can extend left of the inferred column. Keep complete tokens,
        // exclude the neighbouring unit-price column by the token's right edge, and fail on ambiguity.
        var candidates=row.Tokens.Where(t=>t.Glyphs.Max(g=>g.Right)>left && t.Glyphs.Max(g=>g.Right)<=right
            && Regex.IsMatch(t.Text,@"^(?:[¥￥]?-?\d+(?:,\d{3})*\.\d{2}|\*{3})$")).Select(t=>t.Text).ToArray();
        if(candidates.Length>1)throw Failure("金额列存在冲突");
        return candidates.Length==1?candidates[0]:row.Between(left,right);
    }
    private const string DatePattern = @"(\d{4})[-年](\d{1,2})[-月](\d{1,2})日?";
    private static InvalidDataException Failure(string message) => new("识别失败：" + message);
    private static string Unique(IEnumerable<string> values, string field)
    {
        var distinct = values.Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        if (distinct.Length != 1) throw Failure(field + (distinct.Length == 0 ? "缺失或无法定位" : "存在冲突"));
        return distinct[0];
    }
    private static string Date(Match m)
    {
        if (!System.DateTime.TryParseExact($"{m.Groups[1].Value}-{int.Parse(m.Groups[2].Value):00}-{int.Parse(m.Groups[3].Value):00}", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) throw Failure("日期无效");
        return date.ToString("yyyy-MM-dd");
    }
    private static string[] Capture(string text, string pattern, int group = 1) => Regex.Matches(text, pattern).Select(m => m.Groups[group].Value).ToArray();
    // 金额提取采用 fail-closed 严格规则：去除货币符号与千分位后，必须恰好为“整数.两位小数”，
    // 拒绝科学计数、多余精度、空值或任何无法可靠定位的形态，直接抛识别失败；
    // 不放宽正则去“猜测”金额，避免把票号/日期等数字误当金额（金融口径宁可失败不可错取）
    private static decimal Money(string text, string field)
    {
        text = text.Replace("￥", "").Replace("¥", "").Replace(",", "");
        if (!Regex.IsMatch(text, @"^-?\d+\.\d{2}$") || !decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount)) throw Failure(field + "无法可靠定位");
        return amount;
    }

    public static Invoice Parse(InputPdf input, InvoiceValues? edit = null)
    {
        if (edit != null) edit = edit with { Subtype = ConsumptionTypes.Canonical(edit.Subtype) };
        var document = RecognitionDocument.Read(input.Path);
        if (document.Pages.Count == 0) throw Failure("PDF没有页面");
        var first = document.Pages[0];
        if (document.Pages.Any(p => p.Glyphs.Count == 0 || p.Width <= 0 || p.Height <= 0)) throw Failure("页面没有可读取的文字或尺寸无效");
        RecognitionIdentity.CheckIndependentInvoices(document);
        var identities = document.Pages.Select(p => Identity(p, edit)).ToArray();
        if (identities.Select(x => x.Number + "/" + x.Code).Distinct().Count() != 1) throw Failure("身份冲突：页面号码不同，但不足以确认多个完整独立票面");
        string kind = Kind(first), number = identities[0].Number, code = identities[0].Code;
        foreach (var page in document.Pages)
        {
            if (Kind(page) != kind) throw Failure("票面结构冲突：页面属于不同票种");
            if (Regex.IsMatch(page.Header + page.HeaderStream, "红字发票|红字|作废|美元|港币|欧元|USD|HKD", RegexOptions.IgnoreCase)) throw Failure("红字、作废或非人民币票据不可报销");
        }
        var issued = Unique(document.Pages.SelectMany(p => Regex.Matches(p.Header + "\n" + p.HeaderStream, @"开票日期[:：]?" + DatePattern).Select(Date)), "开票日期");
        if (edit != null && edit.IssueDate != issued) throw Failure("人工开票日期必须与原件明确开票日期一致");
        var invoice = kind == "铁路电子客票" ? Railway(input, document, number, code, issued, edit) : General(input, document, number, code, issued, kind, edit);
        if (edit != null)
        {
            if (edit.Amount != invoice.Amount) throw Failure("人工金额与原件价税合计及勾稽结果不一致");
            if (!DateTime.TryParseExact(edit.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) throw Failure("人工归属日期无效，应为yyyy-MM-dd");
            invoice = invoice with { Date = edit.Date, DateSource = "人工确认消费日期" };
        }
        return invoice;
    }

    internal static (string Number, string Code) Identity(RecognitionPage page, InvoiceValues? edit = null)
    {
        // Identity is read only after the header label, never from arbitrary 20-digit bank accounts.
        var header = page.Header + "\n" + page.HeaderStream;
        var numbers = RecognitionIdentity.Numbers(header);
        if (edit != null)
        {
            if (!numbers.Contains(edit.Number)) throw Failure("人工发票号码不在原件本票候选字段中");
            numbers = [edit.Number];
        }
        if (numbers.Length > 1) throw Failure("身份冲突：票头存在多个候选号码，未发现多个完整独立票面");
        string number = Unique(numbers, "票头发票号码"), code = "";
        if (number.Length != 20) code = Unique(Capture(header, @"发票代码[:：]?(\d{10,12})(?!\d)"), "发票代码");
        if (edit != null && code != edit.Code) throw Failure("人工发票代码与原件不一致");
        return (number, code);
    }

    internal static string Kind(RecognitionPage page)
    {
        var header = page.Header + "\n" + page.HeaderStream;
        bool railway = header.Contains("电子发票(铁路电子客票)");
        bool normal = Regex.IsMatch(header, @"电子发票\(普通发票\)|增值税电子普通发票");
        bool special = Regex.IsMatch(header, @"电子发票\(增值税专用发票\)|增值税电子专用发票");
        if ((railway ? 1 : 0) + (normal ? 1 : 0) + (special ? 1 : 0) != 1) throw Failure("票面类型未知或标题冲突，未进入任何解析分支");
        return railway ? "铁路电子客票" : special ? "电子增值税专用发票" : "电子普通发票";
    }

    private static Invoice Railway(InputPdf input, RecognitionDocument document, string number, string code, string issued, InvoiceValues? edit)
    {
        if (document.Pages.Count != 1) throw Failure("铁路客票存在重复或未支持的多页结构");
        var page = document.Pages[0]; var lines = page.Lines;
        string body = page.Text;
        var route = lines.Where(l => Regex.IsMatch(l.Text, @"站[A-Z]?\d{1,5}.*站")).ToArray();
        bool ticket = Regex.IsMatch(body, @"电子客票号[:：]?\d{15,30}(?!\d)");
        bool seat = Regex.IsMatch(body, @"\d{1,2}车\d{1,3}[A-F]?号") && Regex.IsMatch(body, "等座|商务座|卧|无座");
        var journey = lines.SelectMany(l => Regex.Matches(l.Text, DatePattern + @"\d{1,2}:\d{2}开")).ToArray();
        if (route.Length != 1 || !ticket || !seat || journey.Length != 1) throw Failure("铁路票面符合性不足：车次/站点、席位、乘车日期或电子客票号不完整");
        string actual = Date(journey[0]);
        var buyerLine = lines.Where(l => l.Text.Contains("购买方名称")).ToArray();
        string buyer, tax;
        if (edit == null)
        {
            if (buyerLine.Length != 1) throw Failure("购买方名称缺失或冲突");
            buyer = Unique(Capture(buyerLine[0].Text, @"购买方名称[:：](.+?)(?:统一社会信用代码|纳税人识别号)"), "购买方名称");
            tax = BuyerTax(buyerLine[0].Text);
        }
        else
        {
            (buyer, tax) = ManualBuyer(edit);
            if (edit.Category != "交通票据" || edit.Subtype != "铁路") throw Failure("人工铁路消费类别与明确票面结构不一致");
        }
        var fares = lines.SelectMany(l => Capture(l.Text, @"^票价[:：]?[¥￥](\d+\.\d{2})(?!\d)")).ToArray();
        decimal amount = Money(Unique(fares, "铁路票价"), "铁路票价");
        if (amount <= 0) throw Failure("铁路票价非正金额");
        return new(input.Path, input.Origin, input.Sha256, number, issued, actual, "乘车日期", "交通票据", amount, buyer, 1, "", tax, code,
            Recognition: new("铁路电子客票", "铁路", RuleVersion, document.Engine, []));
    }

    private static string BuyerTax(string region)
    {
        var values = Capture(region, @"(?:统一社会信用代码(?:/纳税人识别号)?|纳税人识别号)[:：]([A-Z0-9]+)");
        var tax = Unique(values, "购买方税号");
        if (!Regex.IsMatch(tax, @"^(?:[A-Z0-9]{15}|[A-Z0-9]{18}|[A-Z0-9]{20})$")) throw Failure("购买方税号格式不完整");
        return tax;
    }
    private static (string Buyer, string Tax) ManualBuyer(InvoiceValues edit)
    {
        if (string.IsNullOrWhiteSpace(edit.Buyer)) throw Failure("人工购买方名称不能为空");
        if (string.IsNullOrWhiteSpace(edit.TaxNumber)) throw Failure("人工购买方税号不能为空");
        var tax = RecognitionPage.Normalize(edit.TaxNumber).ToUpperInvariant();
        if (!Regex.IsMatch(tax, @"^(?:[A-Z0-9]{15}|[A-Z0-9]{18}|[A-Z0-9]{20})$")) throw Failure("人工购买方税号格式不完整");
        return (RecognitionPage.Normalize(edit.Buyer), tax);
    }

    private sealed record GeneralPage(string Buyer, string Tax, InvoiceItem[] Items, decimal Net, decimal TaxAmount, decimal Gross, bool Passenger, bool Fuel, string[] TransportTypes, string[] JourneyDates, string Notes, decimal[] StayDays);
    private static Invoice General(InputPdf input, RecognitionDocument document, string number, string code, string issued, string kind, InvoiceValues? edit)
    {
        var parsed = document.Pages.Select(p => ParseGeneralPage(p, edit)).ToArray();
        var buyer = Unique(parsed.Select(p => p.Buyer), "购买方名称");
        var tax = Unique(parsed.Select(p => p.Tax), "购买方税号");
        // Multi-page detail is admitted only with an explicit complete, ordered page count and matching invoice controls.
        if (parsed.Length > 1)
        {
            for (int i = 0; i < document.Pages.Count; i++)
            {
                var counters = Regex.Matches(document.Pages[i].Text, @"第(\d+)页/?共(\d+)页");
                if (counters.Count != 1 || int.Parse(counters[0].Groups[1].Value) != i + 1 || int.Parse(counters[0].Groups[2].Value) != parsed.Length)
                    throw Failure("重复或未支持的多页票面：缺少连续、完整的同票分页标识");
            }
        }
        var first = parsed[0];
        if (parsed.Any(p => p.Net != first.Net || p.TaxAmount != first.TaxAmount || p.Gross != first.Gross || p.Passenger != first.Passenger || p.Fuel != first.Fuel))
            throw Failure("多页票面总额或业务标识不一致，不能确定续页关系");
        var items = parsed.SelectMany(p => p.Items).ToArray();
        if (items.Sum(i => i.Amount) != first.Net || items.Sum(i => i.TaxAmount ?? 0) != first.TaxAmount) throw Failure("项目金额/税额与全票合计不一致");
        var features = new RecognitionFeatures(first.Passenger, first.Fuel, parsed.SelectMany(p => p.TransportTypes).ToArray());
        RecognitionCategory classified;
        if (edit == null) classified = RecognitionClassification.Classify(items, features);
        else
        {
            if (!ConsumptionTypes.Categories.TryGetValue(edit.Subtype, out var category) || category != edit.Category) throw Failure("人工消费子类及报销大类不对应");
            if (features.Passenger && category != "交通票据" || features.Fuel && edit.Subtype != "加油") throw Failure("人工分类与明确业务结构冲突");
            classified = new(category, edit.Subtype);
        }
        string actual = issued, dateSource = "开票日期回退";
        if (first.Passenger)
        {
            var dates = parsed.SelectMany(p => p.JourneyDates).Distinct().ToArray();
            if (dates.Length == 1) { actual = dates[0]; dateSource = "实际出行日期"; }
        }
        var stay = classified.Category == "住宿费"
            ? parsed.SelectMany(p => Regex.Matches(p.Notes, @"(?:入住日期|入住时间)[:：]?" + DatePattern).Select(Date)).Distinct().ToArray() : [];
        var consumed = parsed.SelectMany(p => Regex.Matches(p.Notes, @"消费日期[:：]?" + DatePattern).Select(Date)).Distinct().ToArray();
        if (!first.Passenger)
        {
            if (classified.Category == "住宿费" && stay.Length > 1 && edit == null) throw Failure("入住日期存在冲突，请人工确认");
            if (stay.Length == 1) { actual = stay[0]; dateSource = "入住日期"; }
            else if (classified.Category != "住宿费" && stay.Length == 0 && consumed.Length == 1) { actual = consumed[0]; dateSource = "消费日期"; }
            else if (classified.Category == "住宿费" && edit == null)
            {
                var counts = parsed.SelectMany(p => p.StayDays).Distinct().ToArray();
                if (counts.Length > 1 && edit == null) throw Failure("住宿天数存在冲突，需要人工确认日期");
                decimal days = counts.Length == 0 ? 1 : counts[0];
                if (days <= 0 || days != decimal.Truncate(days) || days > 3650) throw Failure("住宿天数不完整或不合理，需要人工确认日期");
                actual = DateTime.ParseExact(issued, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(-(double)days).ToString("yyyy-MM-dd");
                dateSource = counts.Length == 0 ? "推算入住日（开票日减默认1天）" : $"推算入住日（开票日减{days:0}天）";
            }
        }
        return new(input.Path, input.Origin, input.Sha256, number, issued, actual, dateSource, classified.Category, first.Gross, buyer, document.Pages.Count, "", tax, code,
            Recognition: new(kind + (first.Passenger ? "（旅客运输）" : first.Fuel ? "（成品油）" : ""), classified.Subtype, RuleVersion, document.Engine, items));
    }

    private static GeneralPage ParseGeneralPage(RecognitionPage page, InvoiceValues? edit)
    {
        var lines = page.Lines;
        var headers = lines.Where(l => l.Text.Contains("项目名称") && l.Text.Contains("金额") && l.Text.Contains("税额")).ToArray();
        if (headers.Length != 1) throw Failure("项目表头缺失或冲突");
        var header = headers[0];
        double itemX = header.LabelX("项目名称"), amountX = header.LabelX("金额"), taxX = header.LabelX("税额");
        if (!(itemX < amountX && amountX < taxX)) throw Failure("项目表列顺序不符合支持结构");
        var labels = new[] { "项目名称", "规格型号", "单位", "数量", "单价", "金额", "税率/征收率", "税额" }
            .Where(label => header.Text.Contains(label)).Select(label => (Name: label, X: header.LabelX(label))).OrderBy(x => x.X).ToArray();
        if (!header.Text.Contains("税率/征收率")) throw Failure("项目税率列缺失");
        int ai = Array.FindIndex(labels, x => x.Name == "金额"), ti = Array.FindIndex(labels, x => x.Name == "税额");
        double amountLeft = (header.LabelCenter(labels[ai - 1].Name) + header.LabelCenter("金额")) / 2;
        double amountRight = (header.LabelCenter("金额") + header.LabelCenter(labels[ai + 1].Name)) / 2;
        double taxLeft = (header.LabelCenter(labels[ti - 1].Name) + header.LabelCenter("税额")) / 2;
        double nameRight = labels[1].X - 3;
        // Passenger layouts omit specification/unit columns. Long unit prices extend left of their
        // heading; use the boundary between the two heading centres so those digits never join the item.
        if (labels[1].Name == "单价") nameRight = (header.LabelCenter("项目名称") + header.LabelCenter("单价")) / 2;
        var totals = lines.Where(l => l.Y < header.Y && Regex.IsMatch(l.Text,TotalPattern)).ToArray();
        if (totals.Length != 1) throw Failure("项目合计行缺失或冲突");
        var totalLine = totals[0];
        var leftParty = page.Region(0, header.Y + 3, page.Width * .5, page.Height * .82);
        var (buyer, tax) = edit == null
            ? (Unique(Capture(leftParty, @"名称[:：]([^\r\n]+)"), "购买方名称"), BuyerTax(leftParty))
            : ManualBuyer(edit);
        var bodyRows = lines.Where(l => l.Y < header.Y - 3 && l.Y > totalLine.Y + 3).ToArray();
        var stayDays = new List<decimal>();
        if (header.Text.Contains("单位") && header.Text.Contains("数量"))
        {
            double ux = header.LabelCenter("单位"), qx = header.LabelCenter("数量");
            int qi = Array.FindIndex(labels, l => l.Name == "数量");
            double qright = qi + 1 < labels.Length ? (qx + header.LabelCenter(labels[qi + 1].Name)) / 2 : amountLeft;
            foreach (var row in bodyRows)
            {
                var unit = row.Between((header.LabelCenter(labels[Array.FindIndex(labels, l => l.Name == "单位") - 1].Name) + ux) / 2, (ux + qx) / 2);
                var quantity = row.Tokens.Where(t => t.X >= (ux + qx) / 2 && t.Glyphs.Max(g => g.Right) <= qright && Regex.IsMatch(t.Text, @"^\d+(?:\.\d+)?$"))
                    .OrderBy(t => Math.Abs(t.X - qx)).FirstOrDefault();
                if ((unit == "天" || unit == "晚") && quantity != null && decimal.TryParse(quantity.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out var count)) stayDays.Add(count);
            }
        }
        var items = new List<InvoiceItem>(); string pendingName = ""; double top = 0;
        foreach (var row in bodyRows)
        {
            string name = row.Between(0, nameRight), amountText = ColumnMoney(row,amountLeft,amountRight), taxText = ColumnMoney(row,taxLeft,page.Width);
            if (name.Length > 0 && name.StartsWith('*'))
            {
                if (pendingName.Length > 0) throw Failure("项目明细上一行金额缺失");
                pendingName = name; top = row.Y + 12;
            }
            else if (name.Length > 0)
            {
                if (pendingName.Length > 0) pendingName += name;
                else if (items.Count > 0) { var previous = items[^1]; items[^1] = previous with { Name = previous.Name + name, Bottom = row.Y }; }
                else throw Failure("项目名称起始结构无法确认");
            }
            if (amountText.Length > 0)
            {
                if (pendingName.Length == 0) throw Failure("项目金额没有对应名称");
                var amount = Money(amountText, "项目金额");
                decimal? itemTax = taxText == "***" ? null : Money(taxText, "项目税额");
                var treatment = row.Between(amountRight, taxLeft);
                if (itemTax == null && treatment != "免税" && treatment != "不征税") throw Failure("项目税额星号缺少免税/不征税说明");
                items.Add(new(pendingName, amount, itemTax, treatment, page.Number, 0, row.Y, nameRight, top)); pendingName = "";
            }
            else if (taxText.Length > 0) throw Failure("项目税额没有对应金额");
        }
        if (pendingName.Length > 0 || items.Count == 0) throw Failure("项目明细缺失或不完整");
        var totalMatch=Regex.Match(totalLine.Text,TotalPattern);
        decimal net = Money(totalMatch.Groups["net"].Value, "合计不含税金额");
        string taxTotal = totalMatch.Groups["tax"].Value;
        decimal taxAmount = taxTotal == "***" && items.All(i => i.TaxAmount == null) ? 0 : Money(taxTotal, "合计税额");
        var grossRows = lines.Where(l => l.Y < totalLine.Y && l.Text.Contains("小写")).ToArray();
        if (grossRows.Length != 1) throw Failure("价税合计小写行缺失或冲突");
        string grossText = Unique(Capture(grossRows[0].Text, @"小写\)[:：]?[¥￥](\d+(?:,\d{3})*\.\d{2})(?!\d)"), "价税合计");
        decimal gross = Money(grossText, "价税合计");
        if (gross <= 0 || net + taxAmount != gross) throw Failure("价税合计非正金额或与金额税额不一致");
        bool passengerFlag = (page.Header + page.HeaderStream).Contains("旅客运输服务");
        var journeyHeader = lines.Where(l => l.Y < totalLine.Y && l.Y > grossRows[0].Y && l.Text.Contains("出行日期") && l.Text.Contains("出发地") && l.Text.Contains("到达地")).ToArray();
        if (journeyHeader.Length > 1 || passengerFlag != (journeyHeader.Length == 1)) throw Failure("旅客运输标识与行程表结构不符合或冲突");
        var journeyDates = new List<string>(); var types = new List<string>();
        if (passengerFlag)
        {
            var jh = journeyHeader.Single();
            if (!jh.Text.Contains("出行人") || !jh.Text.Contains("交通工具类型")) throw Failure("旅客运输行程表字段不完整");
            double dateX = jh.LabelX("出行日期"), startX = jh.LabelX("出发地"), endX = jh.LabelX("到达地"), typeX = jh.LabelX("交通工具类型");
            var jl = lines.Where(l => l.Y < jh.Y - 3 && l.Y > grossRows[0].Y + 3).ToArray();
            foreach (var row in jl)
            {
                var dates = Regex.Matches(row.Between(dateX - 15, startX - 8), DatePattern);
                foreach (Match date in dates)
                {
                    journeyDates.Add(Date(date));
                    if (row.Between(0, dateX - 15).Length == 0 || row.Between(startX - 8, endX - 8).Length == 0 || row.Between(endX - 8, typeX - 35).Length == 0) throw Failure("旅客运输行程明细缺失");
                    var type = row.Between(typeX - 10, page.Width); if (type.Length == 0) throw Failure("旅客运输交通工具类型缺失"); types.Add(type);
                }
            }
            if (journeyDates.Count == 0) throw Failure("旅客运输出行日期无法识别");
        }
        string notes = page.Region(0, 0, page.Width, grossRows[0].Y - 3);
        bool fuel = (page.Header + page.HeaderStream).Contains("成品油");
        return new(buyer, tax, items.ToArray(), net, taxAmount, gross, passengerFlag, fuel, types.ToArray(), journeyDates.ToArray(), notes, stayDays.ToArray());
    }
}
