public static class InvoicePurposes
{
    public const string Monthly = "Monthly";
    public const string Substitute = "Substitute";
    // 仅 UI 页签用，不写入任何 Invoice.Purpose，也不参与导出校验
    public const string NoInvoice = "NoInvoice";
    // 发票用途校验：导出/Worker 只接受月度与替票，NoInvoice 不可落到发票上
    public static bool IsValid(string purpose) => purpose is Monthly or Substitute;
    // UI 页签用途校验：三个页签都合法，与发票用途校验分离
    public static bool IsValidUiPurpose(string purpose) => purpose is Monthly or Substitute or NoInvoice;
}
