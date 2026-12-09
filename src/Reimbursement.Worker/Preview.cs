using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal static class Preview
{
    [DllImport("pdfium")] static extern void FPDF_InitLibrary();
    [DllImport("pdfium")] static extern IntPtr FPDF_LoadDocument([MarshalAs(UnmanagedType.LPUTF8Str)]string path,IntPtr password);
    [DllImport("pdfium")] static extern IntPtr FPDF_LoadPage(IntPtr document,int index);
    [DllImport("pdfium")] static extern float FPDF_GetPageWidthF(IntPtr page);
    [DllImport("pdfium")] static extern float FPDF_GetPageHeightF(IntPtr page);
    [DllImport("pdfium")] static extern IntPtr FPDFBitmap_Create(int width,int height,int alpha);
    [DllImport("pdfium")] static extern void FPDFBitmap_FillRect(IntPtr bitmap,int left,int top,int width,int height,uint color);
    [DllImport("pdfium")] static extern void FPDF_RenderPageBitmap(IntPtr bitmap,IntPtr page,int x,int y,int width,int height,int rotate,int flags);
    [DllImport("pdfium")] static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);
    [DllImport("pdfium")] static extern int FPDFBitmap_GetStride(IntPtr bitmap);
    [DllImport("pdfium")] static extern void FPDFBitmap_Destroy(IntPtr bitmap);
    [DllImport("pdfium")] static extern int FPDF_GetPageCount(IntPtr document);
    [DllImport("pdfium")] static extern void FPDF_ClosePage(IntPtr page);
    [DllImport("pdfium")] static extern void FPDF_CloseDocument(IntPtr document);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]struct BitmapInfo{public uint Size;public int Width,Height;public ushort Planes,BitCount;public uint Compression,SizeImage;public int XPels,YPels;public uint Used,Important;}
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CreateEnhMetaFile(IntPtr dc,string file,in Rect frame,string description);
    [DllImport("gdi32.dll")]static extern IntPtr CloseEnhMetaFile(IntPtr dc);
    [DllImport("gdi32.dll")]static extern bool DeleteEnhMetaFile(IntPtr handle);
    [DllImport("gdi32.dll")]static extern int GetDeviceCaps(IntPtr dc,int index);
    [DllImport("gdi32.dll")]static extern int StretchDIBits(IntPtr dc,int x,int y,int w,int h,int sx,int sy,int sw,int sh,IntPtr bits,in BitmapInfo info,uint usage,uint operation);
    [DllImport("gdi32.dll")]static extern int SetStretchBltMode(IntPtr dc,int mode);
    static Preview()
    {
        RecognitionPdfium.EnsureInitialized();
    }
    public static void Render(string pdf,string png,int pageIndex = 0)
    {
        var doc=FPDF_LoadDocument(pdf,IntPtr.Zero);if(doc==IntPtr.Zero)throw new InvalidDataException("PDFium 无法读取 PDF");
        IntPtr page=IntPtr.Zero,bitmap=IntPtr.Zero;
        try
        {
            page=FPDF_LoadPage(doc,pageIndex);if(page==IntPtr.Zero)throw new InvalidDataException("PDF 页面读取失败");
            var pw = FPDF_GetPageWidthF(page); var ph = FPDF_GetPageHeightF(page);
            if (pw <= 0 || ph <= 0 || !float.IsFinite(pw) || !float.IsFinite(ph)) throw new InvalidDataException("PDF 页面尺寸无效");
            var scale = Math.Min(1400d / pw, 1800d / ph);
            int width = Math.Max(1, (int)(pw * scale)), height = Math.Max(1, (int)(ph * scale));
            bitmap=FPDFBitmap_Create(width,height,1);if(bitmap==IntPtr.Zero)throw new OutOfMemoryException("PDF 位图分配失败");
            FPDFBitmap_FillRect(bitmap,0,0,width,height,0xffffffff);FPDF_RenderPageBitmap(bitmap,page,0,0,width,height,0,1);
            using var image=new Bitmap(width,height,FPDFBitmap_GetStride(bitmap),PixelFormat.Format32bppArgb,FPDFBitmap_GetBuffer(bitmap));
            image.Save(png,ImageFormat.Png);
        }
        finally{if(bitmap!=IntPtr.Zero)FPDFBitmap_Destroy(bitmap);if(page!=IntPtr.Zero)FPDF_ClosePage(page);FPDF_CloseDocument(doc);}
    }
    public static Bitmap Canvas(string png,int width,int height)
    {
        using var source=Image.FromFile(png);var canvas=new Bitmap(width,height);
        using var g=Graphics.FromImage(canvas);g.Clear(Color.White);
        g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        var padding=width/120d;
        var scale=Math.Min((width-padding)/source.Width,(height-padding)/source.Height);
        var w=(float)(source.Width*scale);var h=(float)(source.Height*scale);
        g.DrawImage(source,(width-w)/2,(height-h)/2,w,h);return canvas;
    }
    public static double Emf(string png,string emf,float widthPt=85,float heightPt=41)
    {
        var previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            // 360 pixels already exceeds the displayed thumbnail resolution several-fold.
            // Keep the 1200-pixel PNG for zooming; avoid ~1MB per-object uncompressed EMFs.
            using var canvas=Canvas(png,360,(int)Math.Round(360*heightPt/widthPt));
            var frame=new Rect{Right=(int)Math.Round(widthPt*2540/72),Bottom=(int)Math.Round(heightPt*2540/72)};
            var dc=CreateEnhMetaFile(IntPtr.Zero,emf,frame,"PDF first page\0CSharp technical validation\0\0");
            if(dc==IntPtr.Zero)throw new InvalidOperationException("EMF 设备上下文创建失败");
            var bits=canvas.LockBits(new Rectangle(0,0,canvas.Width,canvas.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try
            {
                int w=(int)Math.Round(widthPt*2540/72*GetDeviceCaps(dc,8)/(GetDeviceCaps(dc,4)*100d));
                int h=(int)Math.Round(heightPt*2540/72*GetDeviceCaps(dc,10)/(GetDeviceCaps(dc,6)*100d));
                var info=new BitmapInfo{Size=40,Width=canvas.Width,Height=-canvas.Height,Planes=1,BitCount=32};
                SetStretchBltMode(dc,4);
                if(StretchDIBits(dc,0,0,w,h,0,0,canvas.Width,canvas.Height,bits.Scan0,info,0,0x00CC0020)==0)throw new InvalidOperationException("EMF 绘制失败");
            }
            finally{canvas.UnlockBits(bits);var handle=CloseEnhMetaFile(dc);if(handle!=IntPtr.Zero)DeleteEnhMetaFile(handle);}
            return Check(emf,canvas);
        }
        finally{SetThreadDpiAwarenessContext(previous);}
    }
    public static double Check(string emf,Bitmap expected)
    {
        using var source=Image.FromFile(emf);using var replay=new Bitmap(expected.Width,expected.Height);
        using(var g=Graphics.FromImage(replay)){g.Clear(Color.White);g.DrawImage(source,new Rectangle(0,0,replay.Width,replay.Height));}
        double error=0;for(int y=0;y<replay.Height;y+=2)for(int x=0;x<replay.Width;x+=2)
        {var a=replay.GetPixel(x,y);var b=expected.GetPixel(x,y);error+=Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B);}
        error/=Math.Ceiling(replay.Width/2d)*Math.Ceiling(replay.Height/2d)*3;
        if(error>15){replay.Save(emf+".replay.png");expected.Save(emf+".expected.png");throw new InvalidDataException($"EMF 回放失真/裁切，平均像素差={error:F3}");}return error;
    }

    // 返回 PDF 总页数（供打印遍历）；无法读取时抛 InvalidDataException。
    public static int GetPageCount(string pdf)
    {
        var doc = FPDF_LoadDocument(pdf, IntPtr.Zero);
        if (doc == IntPtr.Zero) throw new InvalidDataException("PDFium 无法读取 PDF");
        try { return FPDF_GetPageCount(doc); }
        finally { FPDF_CloseDocument(doc); }
    }

    // 将 PDF 某页渲染为内存位图：maxEdge 限制长边像素（打印建议 2480，约 A4 300DPI）。
    // 返回的位图已拷贝像素、脱离原生缓冲区，调用方负责 Dispose。
    public static Bitmap RenderToBitmap(string pdf, int pageIndex, int maxEdge = 2480)
    {
        var doc = FPDF_LoadDocument(pdf, IntPtr.Zero);
        if (doc == IntPtr.Zero) throw new InvalidDataException("PDFium 无法读取 PDF");
        IntPtr page = IntPtr.Zero, bitmap = IntPtr.Zero;
        try
        {
            page = FPDF_LoadPage(doc, pageIndex);
            if (page == IntPtr.Zero) throw new InvalidDataException("PDF 页面读取失败");
            var pw = FPDF_GetPageWidthF(page); var ph = FPDF_GetPageHeightF(page);
            if (pw <= 0 || ph <= 0 || !float.IsFinite(pw) || !float.IsFinite(ph)) throw new InvalidDataException("PDF 页面尺寸无效");
            var scale = maxEdge / Math.Max(pw, ph);
            int width = Math.Max(1, (int)(pw * scale)), height = Math.Max(1, (int)(ph * scale));
            bitmap = FPDFBitmap_Create(width, height, 1);
            if (bitmap == IntPtr.Zero) throw new OutOfMemoryException("PDF 位图分配失败");
            FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xffffffff);
            FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, 1);
            // 先包装原生缓冲区，再克隆一份托管位图；随后释放原生缓冲区，返回的克隆可安全长期持有。
            using var wrapped = new Bitmap(width, height, FPDFBitmap_GetStride(bitmap), PixelFormat.Format32bppArgb, FPDFBitmap_GetBuffer(bitmap));
            return new Bitmap(wrapped);
        }
        finally
        {
            if (bitmap != IntPtr.Zero) FPDFBitmap_Destroy(bitmap);
            if (page != IntPtr.Zero) FPDF_ClosePage(page);
            FPDF_CloseDocument(doc);
        }
    }
}
