using System.Runtime.InteropServices;

internal static class RecognitionPdfium
{
    [DllImport("pdfium")] static extern void FPDF_InitLibrary();
    [DllImport("pdfium")] static extern IntPtr FPDF_LoadDocument([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr password);
    [DllImport("pdfium")] static extern int FPDF_GetPageCount(IntPtr document);
    [DllImport("pdfium")] static extern IntPtr FPDF_LoadPage(IntPtr document, int index);
    [DllImport("pdfium")] static extern float FPDF_GetPageWidthF(IntPtr page);
    [DllImport("pdfium")] static extern float FPDF_GetPageHeightF(IntPtr page);
    [DllImport("pdfium")] static extern IntPtr FPDFText_LoadPage(IntPtr page);
    [DllImport("pdfium")] static extern int FPDFText_CountChars(IntPtr textPage);
    [DllImport("pdfium")] static extern uint FPDFText_GetUnicode(IntPtr textPage, int index);
    [DllImport("pdfium")] static extern int FPDFText_GetCharBox(IntPtr textPage, int index, out double left, out double right, out double bottom, out double top);
    [DllImport("pdfium")] static extern int FPDFText_GetCharOrigin(IntPtr textPage, int index, out double x, out double y);
    [DllImport("pdfium")] static extern void FPDFText_ClosePage(IntPtr textPage);
    [DllImport("pdfium")] static extern void FPDF_ClosePage(IntPtr page);
    [DllImport("pdfium")] static extern void FPDF_CloseDocument(IntPtr document);
    static RecognitionPdfium()
    {
        NativeLibrary.SetDllImportResolver(typeof(RecognitionPdfium).Assembly, (name, assembly, path) =>
            name == "pdfium" ? (File.Exists(Path.Combine(AppContext.BaseDirectory, "pdfium.dll"))
                ? NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "pdfium.dll")) : NativeLibrary.Load("pdfium", assembly, path)) : IntPtr.Zero);
        FPDF_InitLibrary();
    }
    public static void EnsureInitialized() { }
    public static RecognitionDocument Read(string path)
    {
        var document = FPDF_LoadDocument(path, IntPtr.Zero);
        if (document == IntPtr.Zero) throw new InvalidDataException("识别失败：PDF文字引擎均无法打开原件");
        try
        {
            var pages = new List<RecognitionPage>();
            for (int i = 0; i < FPDF_GetPageCount(document); i++)
            {
                var page = FPDF_LoadPage(document, i);
                if (page == IntPtr.Zero) throw new InvalidDataException("识别失败：PDF页面无法读取");
                try
                {
                    var text = FPDFText_LoadPage(page);
                    if (text == IntPtr.Zero) throw new InvalidDataException("识别失败：PDF文字层无法读取");
                    try
                    {
                        var glyphs = new List<RecognitionGlyph>();
                        for (int j = 0; j < FPDFText_CountChars(text); j++)
                        {
                            uint value = FPDFText_GetUnicode(text, j);
                            if (!System.Text.Rune.IsValid((int)value) || value < 32) continue;
                            if (FPDFText_GetCharBox(text, j, out var left, out var right, out var bottom, out var top) == 0 ||
                                FPDFText_GetCharOrigin(text, j, out var x, out var y) == 0) throw new InvalidDataException("识别失败：字符位置不可用");
                            glyphs.Add(new(char.ConvertFromUtf32((int)value), left, y, right, top));
                        }
                        pages.Add(new(i + 1, FPDF_GetPageWidthF(page), FPDF_GetPageHeightF(page), glyphs));
                    }
                    finally { FPDFText_ClosePage(text); }
                }
                finally { FPDF_ClosePage(page); }
            }
            return new(pages, "PDFium文字层兼容");
        }
        finally { FPDF_CloseDocument(document); }
    }
}
