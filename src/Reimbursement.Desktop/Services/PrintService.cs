using System.Diagnostics;
using System.IO;
using System.Printing;

namespace Reimbursement.Desktop.Services;

// 财务专用打印：调用随包 SumatraPDF 命令行串行打印，打印前不修改 PDF 原件。
// SumatraPDF 支持 -print-to / -print-to-default / -print-settings，静默打印后退出。
// 二进制随包发布到 exe 同目录（由 csproj 复制）；缺失时给出明确提示，便于更新。
public static class PrintService
{
    private const string SumatraExe = "SumatraPDF-64.exe";

    // 定位 SumatraPDF：优先 exe 同目录，其次用户工具目录；都没有则提示更新。
    public static string EnsureExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, SumatraExe),
            Path.Combine(SettingsStore.Root, "Tools", SumatraExe),
        };
        foreach (var c in candidates) if (File.Exists(c)) return c;
        throw new FileNotFoundException("未找到打印组件 SumatraPDF-64.exe，请更新到最新版后重试。");
    }

    // 枚举本机可用打印机（含连接的网络打印机），供打印对话框选择。
    public static List<string> GetPrinters()
    {
        var result = new List<string>();
        try
        {
            using var server = new LocalPrintServer();
            var queues = server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections });
            foreach (var q in queues) result.Add(q.FullName);
        }
        catch (Exception) { /* 枚举失败时返回空列表，调用方回退到默认打印机 */ }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();
    }

    public static string? DefaultPrinter()
    {
        try { return new LocalPrintServer().DefaultPrintQueue?.FullName; } catch { return null; }
    }

    // 串行打印：逐个 PDF 拉起 SumatraPDF，失败即中止；copies>1 时通过 print-settings 指定份数。
    public static async Task<int> PrintAsync(List<string> pdfPaths, string? printerName, int copies,
        IProgress<(int done, int total)>? progress, CancellationToken token)
    {
        var exe = EnsureExecutable();
        var total = pdfPaths.Count;
        var done = 0;
        foreach (var pdf in pdfPaths)
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(pdf)) { done++; progress?.Report((done, total)); continue; }
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            if (string.IsNullOrEmpty(printerName)) psi.ArgumentList.Add("-print-to-default");
            else { psi.ArgumentList.Add("-print-to"); psi.ArgumentList.Add(printerName!); }
            if (copies > 1) { psi.ArgumentList.Add("-print-settings"); psi.ArgumentList.Add($"{copies}x"); }
            psi.ArgumentList.Add("-silent");
            psi.ArgumentList.Add("-exit-on-print");
            psi.ArgumentList.Add(pdf);
            var process = Process.Start(psi) ?? throw new IOException("无法启动打印进程");
            try
            {
                await process.WaitForExitAsync(token);
                if (process.ExitCode != 0)
                    throw new IOException($"打印失败：{Path.GetFileName(pdf)}（退出码 {process.ExitCode}）");
            }
            catch (OperationCanceledException) { try { process.Kill(true); } catch { } throw; }
            done++;
            progress?.Report((done, total));
        }
        return done;
    }
}
