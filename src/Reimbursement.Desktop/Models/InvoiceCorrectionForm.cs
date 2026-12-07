using System.Globalization;
using System.Text.RegularExpressions;
using Reimbursement.Desktop.Infrastructure;

namespace Reimbursement.Desktop.Models;

public sealed class InvoiceCorrectionForm : ObservableObject
{
    public string PdfSha256 { get; }
    public bool DateOnly { get; }
    public bool CanEditFields => !DateOnly;
    private bool _canInteract = true;
    public bool CanInteract { get => _canInteract; private set => Set(ref _canInteract, value); }
    public void SetBusy(bool busy) => CanInteract = !busy;
    public string[] Subtypes { get; } = ConsumptionTypes.Categories.Keys.ToArray();
    private string _number = "", _code = "", _issueDate = "", _date = "", _amount = "", _buyer = "", _taxNumber = "", _reason = "";
    public string Number { get => _number; set => Set(ref _number, value); }
    public string Code { get => _code; set => Set(ref _code, value); }
    public string IssueDate { get => _issueDate; set => Set(ref _issueDate, value); }
    public string Date { get => _date; set => Set(ref _date, value); }
    public string Amount { get => _amount; set => Set(ref _amount, value); }
    public string Buyer { get => _buyer; set => Set(ref _buyer, value); }
    public string TaxNumber { get => _taxNumber; set => Set(ref _taxNumber, value); }
    private string _subtype;
    public string Subtype { get => _subtype; set { if (Set(ref _subtype, value)) Notify(nameof(Category)); } }
    public string Category => Subtype != null && ConsumptionTypes.Categories.TryGetValue(Subtype, out var value) ? value : "请选择消费子类";
    public string Reason { get => _reason; set => Set(ref _reason, value); }
    private string _error = "";
    public string Error { get => _error; set => Set(ref _error, value); }
    public string Hint { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand CancelCommand { get; }
    public event Action? ErrorFocusRequested;
    public void FocusError() => ErrorFocusRequested?.Invoke();
    public InvoiceCorrectionForm(InvoiceDraft draft, bool dateOnly, Action save, Action cancel, Func<bool> canAct)
    {
        var v = draft.Values; PdfSha256 = draft.PdfSha256; DateOnly = dateOnly;
        Number = v.Number; Code = v.Code; IssueDate = v.IssueDate; Date = v.Date;
        Amount = v.Amount > 0 ? v.Amount.ToString("F2", CultureInfo.InvariantCulture) : "";
        Buyer = v.Buyer; TaxNumber = v.TaxNumber; _subtype = ConsumptionTypes.Canonical(v.Subtype);
        Hint = dateOnly ? "当前住宿日期为自动识别或业务推算，可对照实际入住日纠正。" : draft.Explanation + "。允许人工补录购方名称和税号；保存后仍需通过公司、月份等校验。";
        PropertyChanged += (_, e) => { if (e.PropertyName != nameof(Error)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); };
        SaveCommand = new(_ => save(), _ => canAct() && CanInteract); CancelCommand = new(_ => cancel(), _ => canAct());
    }
    private string? ValidationMessage()
    {
        var missing = new List<string>();
        foreach (var field in new[] { (Date,"消费日期"), (IssueDate,"开票日期"), (Amount,"价税合计"), (Number,"发票号码"), (Buyer,"购买方名称"), (TaxNumber,"购买方税号"), (Subtype,"消费子类"), (Reason,"纠正原因") })
            if (string.IsNullOrWhiteSpace(field.Item1)) missing.Add(field.Item2);
        if (Number?.Length != 20 && string.IsNullOrWhiteSpace(Code)) missing.Add("发票代码（传统发票必填）");
        if (missing.Count > 0) return "请填写以下必填项：" + string.Join("、", missing) + "。";
        string? message = null;
        if (!Regex.IsMatch(Number ?? "", @"^(?:\d{20}|\d{8,12})$")) message = "请输入原票上的完整发票号码。";
        else if (Number!.Length != 20 && !Regex.IsMatch(Code ?? "", @"^\d{10,12}$")) message = "传统发票必须填写完整发票代码。";
        else if (string.IsNullOrWhiteSpace(Buyer)) message = "购买方名称不能为空。";
        else if (!Regex.IsMatch(TaxNumber ?? "", @"^(?:[A-Za-z0-9]{15}|[A-Za-z0-9]{18}|[A-Za-z0-9]{20})$")) message = "购买方税号须完整填写。";
        else if (!DateTime.TryParseExact(IssueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) message = "开票日期格式应为yyyy-MM-dd。";
        else if (!DateTime.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) message = "消费日期格式应为yyyy-MM-dd。";
        else if (!decimal.TryParse(Amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) || value <= 0 || decimal.Round(value, 2) != value) message = "价税合计必须为正金额，最多两位小数。";
        else if (Subtype == null || !ConsumptionTypes.Categories.ContainsKey(Subtype)) message = "请选择消费子类。";
        else if (string.IsNullOrWhiteSpace(Reason)) message = "请填写纠正原因。";
        return message;
    }
    public InvoiceManualEdit? Validate()
    {
        var message = ValidationMessage();
        Error = message ?? "";
        return message == null ? new(new(Number!, Code ?? "", IssueDate, Date, Category, decimal.Parse(Amount, CultureInfo.InvariantCulture), Buyer.Trim(), TaxNumber!.ToUpperInvariant(), Subtype!), Reason.Trim()) : null;
    }
}
