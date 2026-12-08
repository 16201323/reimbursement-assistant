using System.Xml.Linq;

internal static class InvoiceLayout
{
    public static int Row(Invoice invoice, int days) => invoice.Purpose == InvoicePurposes.Substitute ? days + 3 : DateTime.Parse(invoice.Date).Day + 1;
    public static (int Row, int Column) Anchor(Dictionary<string, byte[]> package, string sheet, XElement obj)
    {
        var anchor = obj.Descendants().FirstOrDefault(e => e.Name.LocalName == "anchor");
        if (anchor == null)
        {
            var xml = WorkbookPackage.Xml(package[sheet]);
            var id = xml.Root!.Elements().FirstOrDefault(e => e.Name.LocalName == "drawing")?.Attribute(WorkbookPackage.R + "id")?.Value;
            var relations = WorkbookPackage.Xml(package[WorkbookPackage.RelPart(sheet)]);
            var target = relations.Root!.Elements().SingleOrDefault(e => (string?)e.Attribute("Id") == id)?.Attribute("Target")?.Value;
            if (target == null) throw new InvalidDataException("附件锚点缺失");
            var part = new Uri(new Uri("https://xlsx.local/" + sheet), target).AbsolutePath.TrimStart('/');
            var shape = (string?)obj.Attribute("shapeId");
            anchor = WorkbookPackage.Xml(package[part]).Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvPr" && (string?)e.Attribute("id") == shape)?.Ancestors().FirstOrDefault(e => e.Name.LocalName.EndsWith("Anchor", StringComparison.Ordinal));
        }
        var from = anchor?.Elements().FirstOrDefault(e => e.Name.LocalName == "from") ?? throw new InvalidDataException("附件锚点缺失");
        int Value(string name) => int.Parse(from.Elements().Single(e => e.Name.LocalName == name).Value) + 1;
        return (Value("row"), Value("col"));
    }
}
