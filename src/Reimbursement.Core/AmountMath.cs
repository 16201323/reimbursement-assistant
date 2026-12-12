using System.Globalization;
using System.Text.RegularExpressions;

public static class AmountMath
{
    public static bool IsPayment(decimal amount) => amount > 0 && amount.Scale <= 2;
    public static bool TryPayment(string? text, out decimal amount)
    {
        amount = 0;
        return text is not null && Regex.IsMatch(text.Trim(), @"^[0-9]+(?:\.[0-9]{1,2})?$")
            && decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)
            && IsPayment(amount) && amount.ToString("0.00", CultureInfo.InvariantCulture) ==
                NormalizePayment(text.Trim());
    }
    private static string NormalizePayment(string text)
    {
        var parts = text.Split('.');
        var whole = parts[0].TrimStart('0');
        return (whole.Length == 0 ? "0" : whole) + "." + (parts.Length == 1 ? "00" : parts[1].PadRight(2, '0'));
    }
    private static decimal Valid(decimal value) => value >= 0 && value.Scale <= 2
        ? value : throw new InvalidDataException("金额不能为负，且最多两位小数。");
    public static decimal EffectiveSubstitute(decimal substitute, decimal noInvoice) => Math.Min(Valid(substitute), Valid(noInvoice));
    public static decimal VoidSubstitute(decimal substitute, decimal noInvoice) => substitute - EffectiveSubstitute(substitute, noInvoice);
    public static decimal InvoicedPayable(decimal invoiced, decimal substitute, decimal noInvoice) => Valid(invoiced) + EffectiveSubstitute(substitute, noInvoice);
    public static decimal NoInvoicePayable(decimal substitute, decimal noInvoice) => noInvoice - EffectiveSubstitute(substitute, noInvoice);
    public static decimal TotalPayable(decimal invoiced, decimal noInvoice) => Valid(invoiced) + Valid(noInvoice);

    public static bool IsCategory(string? category) => category is "住宿费" or "车辆费" or "交通票据" or "其他费用";
    public static void ValidatePayments(IEnumerable<NoInvoicePayment> payments, string month)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int index = 0;
        foreach (var item in payments)
        {
            var prefix = $"无票第 {++index} 笔";
            if (item is null || !item.Confirmed) throw new InvalidDataException(prefix + "未确认或记录不完整");
            if (!IsPayment(item.Amount)) throw new InvalidDataException(prefix + "金额必须大于零，且最多两位小数");
            if (!IsCategory(item.Category)) throw new InvalidDataException(prefix + "费用类别不正确");
            if (!DateTime.TryParseExact(item.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)
                || date.ToString("yyyy-MM",CultureInfo.InvariantCulture) != month) throw new InvalidDataException(prefix + "付款日期无效或不在报销月内");
            if (item.Sha256 is not { Length:64 } || !item.Sha256.All(Uri.IsHexDigit) || !seen.Add(item.Sha256))
                throw new InvalidDataException(prefix + "截图摘要无效或重复");
        }
    }
}

// 只补充单页缺少的对冲依据。当前页明细必须从原件或已确认的无票记录重新计算。
public sealed record SettlementContext(int Version, string TaskId, string Mode, string Month,
    decimal Invoiced, decimal Substitute, decimal Unbilled, string? Company)
{
    public const int LegacyVersion = 1;
    public const int CurrentVersion = 2;

    // 旧报销单的未开票页在「新开票」栏记录有效替票额，新报销单记录替票总额。
    public decimal UnbilledSubstituteDisplay() => Version == LegacyVersion
        ? AmountMath.EffectiveSubstitute(Substitute, Unbilled)
        : Substitute;

    public decimal Payable(string mode) => mode switch
    {
        "all" => AmountMath.TotalPayable(Invoiced, Unbilled),
        "invoiced" => AmountMath.InvoicedPayable(Invoiced, Substitute, Unbilled),
        "uninvoiced" => AmountMath.NoInvoicePayable(Substitute, Unbilled),
        _ => throw new InvalidDataException("未知导出范围")
    };
    public void Validate()
    {
        if (Version is not (LegacyVersion or CurrentVersion) || !Guid.TryParse(TaskId, out _) || !DateTime.TryParseExact(Month+"-01","yyyy-MM-dd",
            CultureInfo.InvariantCulture,DateTimeStyles.None,out _)) throw new InvalidDataException("对冲记录版本、任务编号或月份错误");
        _ = Payable(Mode);
        _ = Payable("all");
        _ = Payable("invoiced");
    }
}
