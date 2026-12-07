using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class OfficeResave
{
    [DllImport("ole32.dll", PreserveSig=false)] static extern void CoCreateInstance(in Guid clsid, IntPtr outer, uint context, in Guid iid, [MarshalAs(UnmanagedType.IDispatch)] out object instance);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    public static void Run(string kind, string source, string target)
    {
        var before = Process.GetProcesses().Select(p => p.Id).ToHashSet(); uint pid = 0;
        var clsid = new Guid(kind == "excel" ? "00024500-0000-0000-C000-000000000046" : "45540001-5750-5300-4B49-4E47534F4655");
        CoCreateInstance(clsid, IntPtr.Zero, 4u | (kind == "excel" ? 0x80000u : 0x40000u), new Guid("00020400-0000-0000-C000-000000000046"), out var instance);
        dynamic app = instance; dynamic? book = null;
        try
        {
            app.Visible = false; app.DisplayAlerts = false;
            try { GetWindowThreadProcessId(new IntPtr((int)app.Hwnd), out pid); } catch { }
            book = app.Workbooks.Open(Path.GetFullPath(source), 0, true);
            book.SaveAs(Path.GetFullPath(target), 51); book.Close(false); book = null;
        }
        finally
        {
            if (book != null) { try { book.Close(false); } catch { } Marshal.FinalReleaseComObject(book); }
            if (pid != 0 && !before.Contains((int)pid)) { try { app.Quit(); } catch { } }
            Marshal.FinalReleaseComObject(instance);
        }
    }
}
