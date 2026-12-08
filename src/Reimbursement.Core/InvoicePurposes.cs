public static class InvoicePurposes
{
    public const string Monthly = "Monthly";
    public const string Substitute = "Substitute";
    public static bool IsValid(string purpose) => purpose is Monthly or Substitute;
}
