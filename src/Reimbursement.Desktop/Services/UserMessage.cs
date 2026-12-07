using System.IO;

namespace Reimbursement.Desktop.Services;

/// <summary>
/// 把异常或处理进程回传的错误文本统一转换成面向用户的简体中文提示。
/// 目的：避免把 .NET / Windows 的原始英文错误（例如“文件被另一个进程占用”）
/// 直接显示给用户；已经是中文的业务提示则原样保留，不丢失有效信息。
/// </summary>
public static class UserMessage
{
    // 常见场景的固定中文文案，保持全局措辞一致。
    private const string Sharing = "文件正被其他程序占用（可能已在 Excel 或 WPS 中打开），请先关闭该文件后再试。";
    private const string NoAccess = "没有权限访问该文件或文件夹，请检查权限，或改用其他位置。";
    private const string FileMissing = "文件不存在或已被移动，请重新选择。";
    private const string FolderMissing = "文件夹不存在或已被移动，请重新选择。";
    private const string DiskFull = "磁盘空间不足，请清理磁盘后重试。";
    private const string Generic = "操作未能完成，请稍后重试；如问题持续，可在“异常详情”中查看记录。";

    /// <summary>根据异常类型和内容给出中文提示。</summary>
    public static string From(Exception ex)
    {
        // 取消属于正常流程，不展示内部异常细节。
        if (ex is OperationCanceledException) return "操作已取消。";

        // 系统级文件/权限异常：底层信息通常是英文，按类型直接给出可操作的中文说明。
        // 注意：FileNotFoundException/DirectoryNotFoundException 是 IOException 的子类，必须排在前面。
        if (ex is FileNotFoundException) return FileMissing;
        if (ex is DirectoryNotFoundException) return FolderMissing;
        if (ex is UnauthorizedAccessException) return NoAccess;
        if (ex is IOException io) return FromIo(io);

        // 其余异常：处理进程回传的错误可能是英文包装（如 InvalidDataException），
        // 交给文本归并处理；其中文业务提示会原样保留。
        return FromText(ex.Message);
    }

    /// <summary>
    /// 处理进程回传的是文本而非异常对象，这里做同样的英文→中文归并。
    /// </summary>
    public static string FromText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Generic;
        if (IsSharingText(raw)) return Sharing;
        if (raw.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)) return NoAccess;
        if (raw.Contains("not enough space", StringComparison.OrdinalIgnoreCase)) return DiskFull;
        if (raw.Contains("could not be found", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("does not exist", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("cannot find", StringComparison.OrdinalIgnoreCase)) return FileMissing;
        return IsMostlyChinese(raw) ? raw : Generic;
    }

    // 文件读写异常细化：优先用系统错误码判断，避免依赖英文文案的本地化差异。
    private static string FromIo(IOException io)
    {
        var code = io.HResult & 0xFFFF;
        if (code is 32 or 33) return Sharing;   // ERROR_SHARING_VIOLATION / ERROR_LOCK_VIOLATION
        if (code == 112) return DiskFull;        // ERROR_DISK_FULL
        if (IsSharingText(io.Message)) return Sharing;
        if (io.Message.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)) return NoAccess;
        if (io.Message.Contains("not enough space", StringComparison.OrdinalIgnoreCase)) return DiskFull;
        return IsMostlyChinese(io.Message) ? io.Message : "读写文件失败，请检查文件是否损坏或所在磁盘是否可写。";
    }

    // 只判断是否属于“文件被占用”这一类共享冲突，具体中文措辞统一用上面的固定文案。
    private static bool IsSharingText(string text) =>
        text.Contains("being used by another process", StringComparison.OrdinalIgnoreCase)
        || text.Contains("The process cannot access the file", StringComparison.OrdinalIgnoreCase)
        || text.Contains("正被", StringComparison.Ordinal);

    /// <summary>
    /// 判断文本是否以中文为主。用于区分“中文业务提示”和“夹带少量中文（如中文文件名）的英文系统错误”。
    /// </summary>
    private static bool IsMostlyChinese(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int chinese = 0, letters = 0;
        foreach (var c in text)
        {
            if (c >= '\u4E00' && c <= '\u9FFF') chinese++;
            else if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) letters++;
        }
        // 中文字符数量达到英文字母的 40% 以上，才认为是中文提示；
        // 这样既能保留“仅支持 PDF、ZIP 等压缩包”这类中英混合业务提示，
        // 又不会把路径里含“报销单”等中文的英文系统错误误判成中文提示。
        return chinese > 0 && chinese * 5 >= letters * 2;
    }
}
