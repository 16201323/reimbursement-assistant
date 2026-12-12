using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

internal sealed record RecognitionGlyph(string Text, double X, double Y, double Right, double Top);
internal sealed record RecognitionLine(IReadOnlyList<RecognitionGlyph> Glyphs)
{
    public double Y => Glyphs.Average(g => g.Y);
    public double X => Glyphs.Min(g => g.X);
    public string Text => RecognitionPage.Normalize(string.Concat(Glyphs.OrderBy(g => g.X).Select(g => g.Text)));
    public string Between(double left, double right) => RecognitionPage.Normalize(string.Concat(Glyphs.Where(g => g.X >= left && g.X < right).OrderBy(g => g.X).Select(g => g.Text)));
    public IReadOnlyList<RecognitionLine> Tokens
    {
        get
        {
            var groups = new List<List<RecognitionGlyph>>(); List<RecognitionGlyph>? current = null;
            foreach (var glyph in Glyphs.OrderBy(g => g.X))
            {
                if (string.IsNullOrWhiteSpace(glyph.Text)) { current = null; continue; }
                if (current == null || glyph.X - current[^1].Right > 2.5) { current = []; groups.Add(current); }
                current.Add(glyph);
            }
            return groups.Select(g => new RecognitionLine(g)).ToArray();
        }
    }
    public double LabelX(string label)
    {
        var ordered = Glyphs.OrderBy(g => g.X).ToArray();
        var text = string.Concat(ordered.Select(g => RecognitionPage.Normalize(g.Text)));
        int position = text.IndexOf(label, StringComparison.Ordinal), offset = 0;
        if (position < 0) throw new InvalidDataException("票面字段标签无法定位：" + label);
        foreach (var g in ordered) { offset += RecognitionPage.Normalize(g.Text).Length; if (offset > position) return g.X; }
        throw new InvalidDataException("票面字段坐标无法定位：" + label);
    }
    public double LabelCenter(string label)
    {
        var ordered = Glyphs.OrderBy(g => g.X).ToArray();
        var text = string.Concat(ordered.Select(g => RecognitionPage.Normalize(g.Text)));
        int position = text.IndexOf(label, StringComparison.Ordinal), offset = 0;
        if (position < 0) throw new InvalidDataException("票面字段标签无法定位：" + label);
        var selected = new List<RecognitionGlyph>();
        foreach (var g in ordered)
        {
            int end = offset + RecognitionPage.Normalize(g.Text).Length;
            if (end > position && offset < position + label.Length) selected.Add(g);
            offset = end;
        }
        return (selected.Min(g => g.X) + selected.Max(g => g.Right)) / 2;
    }
}

internal sealed record RecognitionPage(int Number, double Width, double Height, IReadOnlyList<RecognitionGlyph> Glyphs)
{
    // 单页等比缩放不应改变同一票的行、列判断。保留原 Glyphs 供字段取证。
    public double Unit
    {
        get
        {
            var heights=Glyphs.Select(g=>g.Top-g.Y).Where(h=>h>0 && double.IsFinite(h)).Order().ToArray();
            double nominal=Width/84.2;
            return heights.Length==0 ? nominal : Math.Clamp(heights[heights.Length/2]*1.2,nominal*.8,nominal*1.3);
        }
    }
    public RecognitionPage Canonical()
    {
        if(Width<=0 || Height<=0)return this;
        double scale=600/Width;
        return new(Number,600,Height*scale,Glyphs.Select(g=>new RecognitionGlyph(g.Text,g.X*scale,g.Y*scale,g.Right*scale,g.Top*scale)).ToArray());
    }
    public static string Normalize(string value) => Regex.Replace(value.Normalize(NormalizationForm.FormKC), @"\s+", "");
    public IReadOnlyList<RecognitionLine> Lines => Rows(Glyphs);
    public static IReadOnlyList<RecognitionLine> Rows(IEnumerable<RecognitionGlyph> glyphs)
    {
        var groups = new List<List<RecognitionGlyph>>();
        foreach (var glyph in glyphs.OrderByDescending(g => g.Y).ThenBy(g => g.X))
        {
            var row = groups.LastOrDefault(r => Math.Abs(r.Average(g => g.Y) - glyph.Y) <= 2.5);
            if (row == null) groups.Add([glyph]); else row.Add(glyph);
        }
        return groups.Select(g => new RecognitionLine(g)).ToArray();
    }
    public string Region(double left, double bottom, double right, double top) => string.Join("\n", Rows(Glyphs.Where(g => g.X >= left && g.X < right && g.Y >= bottom && g.Y < top)).Select(l => l.Text));
    public string Text => string.Join("\n", Lines.Select(l => l.Text));
    public string Header => Region(0, Height * .73, Width, Height);
    public string HeaderStream => Normalize(string.Concat(Glyphs.Where(g => g.Y >= Height * .73).Select(g => g.Text)));
}

internal sealed record RecognitionDocument(IReadOnlyList<RecognitionPage> Pages, string Engine)
{
    public static RecognitionDocument Read(string path)
    {
        try
        {
            using var pdf = PdfDocument.Open(path, new ParsingOptions { UseLenientParsing = true });
            return new(pdf.GetPages().Select(page => new RecognitionPage(page.Number, page.Width, page.Height,
                page.Letters.Select(l => new RecognitionGlyph(l.Value, l.StartBaseLine.X, l.StartBaseLine.Y, l.BoundingBox.Right, l.BoundingBox.Top)).ToArray())).ToArray(), "PdfPig");
        }
        catch (Exception ex) when (ex.GetType().Namespace?.StartsWith("UglyToad.PdfPig", StringComparison.Ordinal) == true)
        {
            // Some railway PDFs use indirect CIDSystemInfo dictionaries not resolved by PdfPig 0.1.16.
            // Read the same original bytes using the already shipped PDFium text API; never rasterize/OCR or rewrite the source.
            return RecognitionPdfium.Read(path);
        }
    }
}
