// 替票对冲金额计算：纯函数，无副作用。金额判等由调用方用 BusinessRules.MoneyEquals（金融口径按分四舍五入）。
// 业务规则：替票用于把无票金额"挪"到有票部分报销，但绝不导致公司多报——
//   有效替票额 = min(替票合计, 无票合计)，替票超出无票的部分作废；
//   有票应付 = 月度报销 + 有效替票额；无票应付 = max(无票合计 - 替票合计, 0)；
//   恒等关系：有票应付 + 无票应付 == 月度报销 + 无票合计（总应付不变，替票只 redistributes）。
public static class AmountMath
{
    // 有效替票额：替票最多只能对冲掉全部无票，超出部分不计入报销
    public static decimal EffectiveSubstitute(decimal substitute, decimal noInvoice) => Math.Min(substitute, noInvoice);
    // 替票无效金额：替票超出无票的部分，作废不计入任何一方
    public static decimal VoidSubstitute(decimal substitute, decimal noInvoice) => Math.Max(substitute - noInvoice, 0m);
    // 有票应付 = 正常消费发票（月度）合计 + 有效替票额
    public static decimal InvoicedPayable(decimal invoiced, decimal substitute, decimal noInvoice) => invoiced + EffectiveSubstitute(substitute, noInvoice);
    // 无票应付 = 无票合计 - 有效替票额（被替票挪走的部分不再在无票报销）
    public static decimal NoInvoicePayable(decimal substitute, decimal noInvoice) => Math.Max(noInvoice - substitute, 0m);
    // 总应付 = 正常消费发票 + 无票合计（替票只 redistributes，不改变总额）
    public static decimal TotalPayable(decimal invoiced, decimal noInvoice) => invoiced + noInvoice;
}
