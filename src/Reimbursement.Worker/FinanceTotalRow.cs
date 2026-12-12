using System.Text.RegularExpressions;

// 定位已开票 sheet 中 A 列「总计」所在行号，作为替票分类的分界基线：
//   总计行及以上 = 正常有票；总计行以下 = 替票（已开票 sheet 中「总计」行后直接是替票，无小标题行）。
// 找不到「已开票」页或该页无「总计」行时返回 null，兼容纯无票报销单（不误判、不抛异常）。
internal static class FinanceTotalRow
{
    public static int? Find(Dictionary<string, byte[]> package)
    {
        var sheet = WorkbookPackage.TrySheetPart(package, "已开票");
        if (sheet is null) return null;
        // A 列值为「总计」的单元格地址形如 A32；去掉列字母 A 即得行号（与 RestoreTypography 内联口径一致）。
        var match = WorkbookPackage.Cells(package, sheet)
            .Where(x => x.Value.Trim() == "总计" && Regex.IsMatch(x.Key, @"^A\d+$")).Take(2).ToArray();
        return match.Length == 1 ? int.Parse(match[0].Key[1..]) : null;
    }
}
