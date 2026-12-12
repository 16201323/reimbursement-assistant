using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

internal static class RecognitionWorkbookCorrections
{
    private const string Part = "customXml/reimbursement-corrections.xml";
    private static readonly XNamespace Ns = "urn:chengwei:invoice-corrections:v1";
    private const string RelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml";
    private static string Resolve(string owner, string target) => new Uri(new Uri("https://xlsx.local/" + owner), target).AbsolutePath.TrimStart('/');
    private static bool IsOurPart(Dictionary<string,byte[]> package, string part) => package.TryGetValue(part, out var bytes) && WorkbookPackage.Xml(bytes).Root?.Name == Ns + "Corrections";
    public static Dictionary<string,InvoiceCorrectionAudit> Read(Dictionary<string,byte[]> package)
    {
        var candidates = new HashSet<string>(StringComparer.Ordinal);
        foreach (var owner in new[] { "xl/workbook.xml", "" })
        {
            string relations = owner.Length == 0 ? "_rels/.rels" : WorkbookPackage.RelPart(owner);
            if (!package.TryGetValue(relations, out var relationBytes)) continue;
            foreach (var relation in WorkbookPackage.Xml(relationBytes).Root!.Elements().Where(e => (string?)e.Attribute("Type") == RelationshipType))
            {
                if ((string?)relation.Attribute("TargetMode") == "External") throw new InvalidDataException("不支持外部人工纠正记录");
                string target = Resolve(owner, (string?)relation.Attribute("Target") ?? "");
                if (IsOurPart(package, target)) candidates.Add(target);
            }
        }
        // Read earlier local development files, while current exports always use the Workbook relationship.
        if (candidates.Count == 0 && package.ContainsKey(Part)) candidates.Add(Part);
        if (candidates.Count == 0) return new(StringComparer.OrdinalIgnoreCase);
        if (candidates.Count != 1) throw new InvalidDataException("报销单存在多个冲突的人工纠正记录部件");
        var data = package[candidates.Single()];
        var xml = WorkbookPackage.Xml(data);
        if (xml.Root?.Name != Ns + "Corrections" || (string?)xml.Root.Attribute("version") != "1") throw new InvalidDataException("报销单人工纠正记录版本或结构无效");
        var result = new Dictionary<string,InvoiceCorrectionAudit>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in xml.Root.Elements(Ns + "Invoice"))
        {
            var hash = (string?)item.Attribute("sha256") ?? throw new InvalidDataException("人工纠正缺少原件摘要");
            var audit = JsonSerializer.Deserialize<InvoiceCorrectionAudit>(item.Value) ?? throw new InvalidDataException("人工纠正记录无法读取");
            if (!hash.Equals(audit.PdfSha256, StringComparison.OrdinalIgnoreCase) || !result.TryAdd(hash, audit)) throw new InvalidDataException("人工纠正记录摘要冲突或重复");
        }
        return result;
    }

    private static void AppendReasons(Dictionary<string,byte[]> package, IReadOnlyList<Invoice> invoices)
    {
        var sheet = WorkbookPackage.SheetPart(package, "已开票");
        var values = WorkbookPackage.Cells(package, sheet);
        var note = values.Single(x => System.Text.RegularExpressions.Regex.IsMatch(x.Key, @"^[A-Z]+1$") && x.Value == "备注").Key[..^1];
        var xml = WorkbookPackage.Xml(package[sheet]); var ns = WorkbookPackage.M;
        foreach (var group in invoices.Where(i => i.Correction != null).GroupBy(i => i.Purpose==InvoicePurposes.Substitute ? int.Parse(values.Single(x=>x.Value=="总计" && System.Text.RegularExpressions.Regex.IsMatch(x.Key,@"^A\d+$")).Key[1..])+1 : DateTime.ParseExact(i.Date,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture).Day + 1))
        {
            string address = note + group.Key;
            var row = xml.Descendants(ns + "row").Single(e => (string?)e.Attribute("r") == group.Key.ToString());
            var cell = row.Elements(ns + "c").SingleOrDefault(e => (string?)e.Attribute("r") == address);
            if (cell == null) { cell = new XElement(ns + "c", new XAttribute("r", address)); row.Add(cell); }
            string oldText = values.GetValueOrDefault(address, "");
            string comparisonText = oldText.Replace("人工修改[", "人工纠正[", StringComparison.Ordinal);
            var additions = group.Select(i => "人工纠正[" + i.Number + "]：" + i.Correction!.Edit.Reason).Distinct().Where(t => !("\n" + comparisonText + "\n").Contains("\n" + t + "\n", StringComparison.Ordinal)).ToArray();
            if (additions.Length == 0) continue;
            string tail = (oldText.Length == 0 ? "" : "\n") + string.Join("\n", additions);
            if (oldText.Length + tail.Length > 32767) throw new InvalidDataException("修改原因与原备注超过Excel单元格长度，未导出");
            var formula = cell.Element(ns + "f");
            if (formula != null)
            {
                formula.Value = "(" + formula.Value + ")&\"" + tail.Replace("\"", "\"\"") + "\"";
                cell.SetAttributeValue("t", "str"); cell.SetElementValue(ns + "v", oldText + tail);
            }
            else
            {
                XElement content;
                if ((string?)cell.Attribute("t") == "s")
                {
                    var shared = WorkbookPackage.Xml(package["xl/sharedStrings.xml"]);
                    content = new XElement(ns + "is", shared.Root!.Elements().ElementAt(int.Parse(cell.Element(ns + "v")!.Value)).Nodes().Select(n => n is XElement e ? new XElement(e) : null));
                }
                else content = cell.Element(ns + "is") is { } inline ? new XElement(inline) : new XElement(ns + "is", new XElement(ns + "t", oldText));
                if (!content.Elements(ns + "r").Any())
                {
                    var text = string.Concat(content.Elements(ns + "t").Select(t => t.Value)); content.RemoveNodes();
                    content.Add(new XElement(ns + "r",new XElement(ns + "t",new XAttribute(XNamespace.Xml + "space","preserve"), text)));
                }
                content.Add(new XElement(ns + "r",new XElement(ns + "t",new XAttribute(XNamespace.Xml + "space","preserve"),tail)));
                cell.Elements().Remove(); cell.SetAttributeValue("t","inlineStr"); cell.Add(content);
            }
        }
        using var stream = new MemoryStream(); xml.Save(stream); package[sheet] = stream.ToArray();
    }

    public static void Write(string workbook, IReadOnlyList<Invoice> invoices)
    {
        var package = WorkbookPackage.Read(workbook);
        if (invoices.Count > 0) AppendReasons(package, invoices);
        var corrected = invoices.Where(i => i.Correction != null).ToArray();
        var xml = new XDocument(new XElement(Ns + "Corrections", new XAttribute("version", 1), corrected.Select(i =>
            new XElement(Ns + "Invoice", new XAttribute("sha256", i.Sha256), JsonSerializer.Serialize(i.Correction)))));
        using (var stream = new MemoryStream()) { xml.Save(stream); package[Part] = stream.ToArray(); }
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        const string owner = "xl/workbook.xml";
        var relationPart = WorkbookPackage.RelPart(owner);
        var relationships = WorkbookPackage.Xml(package[relationPart]);
        foreach (var old in relationships.Root!.Elements().Where(e => (string?)e.Attribute("Type") == RelationshipType && IsOurPart(package, Resolve(owner, (string?)e.Attribute("Target") ?? ""))).ToArray()) old.Remove();
        string id = "rIdReimbursementCorrections";
        for (int i = 1; relationships.Root.Elements().Any(e => (string?)e.Attribute("Id") == id); i++) id = "rIdReimbursementCorrections" + i;
        relationships.Root.Add(new XElement(rel + "Relationship", new XAttribute("Id", id), new XAttribute("Type", RelationshipType), new XAttribute("Target", "../" + Part)));
        using (var stream = new MemoryStream()) { relationships.Save(stream); package[relationPart] = stream.ToArray(); }
        var rootRelations = WorkbookPackage.Xml(package["_rels/.rels"]);
        foreach (var old in rootRelations.Root!.Elements().Where(e => (string?)e.Attribute("Type") == RelationshipType && IsOurPart(package, Resolve("", (string?)e.Attribute("Target") ?? ""))).ToArray()) old.Remove();
        using (var stream = new MemoryStream()) { rootRelations.Save(stream); package["_rels/.rels"] = stream.ToArray(); }
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        var contentTypes = WorkbookPackage.Xml(package["[Content_Types].xml"]);
        if (!contentTypes.Root!.Elements(ct + "Override").Any(e => (string?)e.Attribute("PartName") == "/" + Part))
            contentTypes.Root.Add(new XElement(ct + "Override", new XAttribute("PartName", "/" + Part), new XAttribute("ContentType", "application/xml")));
        using (var stream = new MemoryStream()) { contentTypes.Save(stream); package["[Content_Types].xml"] = stream.ToArray(); }
        var temporary = workbook + ".corrections";
        try
        {
            using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
                foreach (var entry in package) { using var stream = zip.CreateEntry(entry.Key, CompressionLevel.Optimal).Open(); stream.Write(entry.Value); }
            // 与 WorkbookPackage.Patch* 一致：Excel COM 保存后句柄未及时释放会让覆盖偶发被拒，退避重试避免导出失败
            WorkbookPackage.MoveOverwriteWithRetry(temporary, workbook);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
