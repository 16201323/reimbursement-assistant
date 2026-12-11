namespace Reimbursement.Desktop.Models;

// 所有名称、票号、金额均为合成演示数据；不读取用户发票目录。
public static class DemoData
{
    public static IReadOnlyList<InvoiceRow> Create(int year, int month, bool append)
    {
        var date = new DateTime(year, month, 1);
        InvoiceRow Row(string file, string category, int day, decimal amount, string status = "可报销", int pages = 1, bool history = false, string? number = null) => new()
        {
            FileName = file, Category = category, Date = status == "非本月" ? date.AddMonths(-1).AddDays(4) : date.AddDays(day - 1),
            InvoiceNumber = number ?? $"DEMO{year}{month:00}{day:00}{amount:00000}", Buyer = "诚纬公司（演示）", Amount = amount,
            DateSource = category == "住宿费" ? "入住日期" : category == "交通票据" ? "乘车日期" : "开票日期回退",
            Status = status, Pages = pages, IsHistorical = history,
            Source = file.Contains("停车") ? "演示导入 / 十二月票据.zip → 车辆.zip → " + file : "演示导入 / " + file,
            // 方案A：历史恢复行与普通行同等对待——默认选中，可正常取消选择、移除或重新识别。
            Explanation = history ? "从历史报销单恢复，默认选中；可正常取消选择、移除或重新识别。" : status switch
            {
                "重复发票" => "与首张「住宿_出差酒店.pdf」为同一发票，仅首张具有可选资格。",
                "非本月" => "归属日期不属于当前报销月份，该票不可勾选。",
                "识别失败" => "演示：未能读取有效票面文字，可查看来源或重新识别。",
                "含多张发票" => "演示：一个 PDF 中有多张独立发票，请分别导入原始 PDF。",
                _ => "校验通过，默认选中。本页为模拟票面，不是实际 PDF。"
            }
        };
        var rows = new List<InvoiceRow>();
        if (append)
        {
            rows.Add(Row("历史_酒店发票.pdf", "住宿费", 1, 580, history: true));
            rows.Add(Row("历史_交通发票.pdf", "交通票据", 2, 128, history: true));
        }
        rows.AddRange([
            Row("住宿_出差酒店.pdf", "住宿费", 3, 680, number: "DEMO202612030001"),
            Row("交通_高铁行程.pdf", "交通票据", 4, 328.50m),
            Row("车辆_停车费.pdf", "车辆费", 5, 45),
            Row("其他_工作餐.pdf", "其他费用", 6, 126),
            Row("住宿_两页明细.pdf", "住宿费", 7, 920, pages: 2),
            Row("住宿_重复下载.pdf", "住宿费", 3, 680, "重复发票", number: "DEMO202612030001"),
            Row("交通_上月行程.pdf", "交通票据", 5, 128, "非本月"),
            Row("其他_无法读取.pdf", "其他费用", 8, 0, "识别失败"),
            Row("合并_多张发票.pdf", "其他费用", 9, 0, "含多张发票", pages: 3)
        ]);
        foreach (var row in rows) row.IsIncluded = true;
        return rows;
    }
}
