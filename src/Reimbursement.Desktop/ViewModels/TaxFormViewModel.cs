using System.Collections;
using System.ComponentModel;
using System.Globalization;
using Reimbursement.Desktop.Infrastructure;

namespace Reimbursement.Desktop.ViewModels;

public sealed record TaxLine(string Label, string Value, string Note = "");

public abstract class TaxFormViewModel : ObservableObject, INotifyDataErrorInfo
{
    private readonly Dictionary<string, string> _errors = [];
    public bool HasErrors => _errors.Count != 0;
    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;
    public IEnumerable GetErrors(string? propertyName) => propertyName != null && _errors.TryGetValue(propertyName, out var error) ? new[] { error } : Array.Empty<string>();
    public string Error { get; private set; } = "";
    public string Notice { get; protected set; } = "";
    public bool HasResult { get; private set; }
    public bool BindingError { get; set; }
    public string Headline { get; protected set; } = "";
    public string AmountText { get; protected set; } = "—";
    public List<TaxLine> Lines { get; protected set; } = [];

    protected void Change<T>(ref T field, T value, string name)
    {
        if (Set(ref field, value, name)) Refresh();
    }
    protected decimal Money(string text, string name, bool optional = false)
    {
        if (optional && string.IsNullOrWhiteSpace(text)) return 0;
        if (decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && v >= 0 && v == FinanceMoney.Round(v)) return v;
        _errors[name] = "请输入非负金额，最多两位小数（不含千位分隔符）。";
        return 0;
    }
    protected void Require(bool condition, string name, string error) { if (!condition) _errors[name] = error; }
    protected static string F(decimal v) => v.ToString("N2", CultureInfo.GetCultureInfo("zh-CN"));
    protected static TaxLine Line(string label, decimal value, string note = "") => new(label, F(value), note);
    protected abstract void Calculate();
    public void Refresh()
    {
        var old = _errors.Keys.ToArray(); _errors.Clear(); Error = ""; HasResult = false; Lines = []; AmountText = "—";
        try
        {
            Calculate();
            if (BindingError) Error = "输入尚未通过格式校验，请检查日期与金额。";
            else if (HasErrors) Error = string.Join("；", _errors.Values.Distinct());
            else HasResult = true;
        }
        catch (ArgumentException ex) { Error = ex.Message; }
        catch (OverflowException) { Error = "金额过大，无法完成测算，请检查输入。"; }
        if (!HasResult) { Lines = []; AmountText = "—"; }
        foreach (var property in old.Union(_errors.Keys).Distinct()) ErrorsChanged?.Invoke(this, new(property));
        Notify(string.Empty);
    }
}
