using Reimbursement.Desktop.Infrastructure;

namespace Reimbursement.Desktop.Models;

/// <summary>
/// 无票报销（付款截图）行模型。与 InvoiceRow 分离：无票不走 PDF 识别，
/// 金额/日期/类别均由人工填写并点「确认」后才计入合计与导出（未确认不计入）。
/// </summary>
public sealed class NoInvoiceRow : ObservableObject
{
    public string RowId { get; init; } = Guid.NewGuid().ToString("N");
    public string Sha256 { get; init; } = "";        // 截图内容哈希，导出嵌入图片与回读匹配的键
    public string StoredPath { get; init; } = "";    // 任务目录内的副本路径（导出嵌入用，原文件不删）
    public string Origin { get; init; } = "";        // 原始来源名（导入时的文件名/压缩包内路径）
    private DateTime _date;
    public DateTime Date { get => _date; set { if (Set(ref _date, value)) OnAnyChanged(); } }
    // 费用类别：未选时用 null（而非空串）。WPF ComboBox 对 null 认作「无选中」会清空显示；
    // 但对不在 ItemsSource 里的空串却会残留上一行的选中值，造成「预览显示已选、实际行未填」的错觉。
    // 导入时 OCR 未命中关键词得到空串，这里统一归一为 null，让 ComboBox 正确清空。
    private string? _category = "交通票据";
    public string? Category { get => _category; set { var v = string.IsNullOrWhiteSpace(value) ? null : value; if (Set(ref _category, v)) OnAnyChanged(); } }
    private decimal _amount;
    public decimal Amount { get => _amount; set { if (Set(ref _amount, Math.Max(0m, value))) OnAnyChanged(); } }
    private bool _confirmed;
    public bool Confirmed { get => _confirmed; set { if (Set(ref _confirmed, value)) OnAnyChanged(); } }
    public string Note { get; set; } = "";
    public bool CanEdit => true;                       // 无票记录始终允许人工编辑
    public string DateText => Date == DateTime.MinValue ? "未填写" : Date.ToString("yyyy-MM-dd");
    public string AmountText => $"¥{Amount:N2}";
    public string StatusText => Confirmed ? "已确认" : "待确认";
    public string ConfirmButtonText => Confirmed ? "取消确认" : "确认";
    // 确认前置条件：付款日期、费用类别、金额三项都必须有效填写，缺一不可确认。
    // （日期未填=DateTime.MinValue；类别留空；金额为 0 均视为未填齐）
    public bool IsReadyToConfirm => Date != DateTime.MinValue && !string.IsNullOrWhiteSpace(Category) && Amount > 0m;
    // 能否切换确认态：已确认的行始终允许「取消确认」；未确认行需三项齐全才能确认。
    // 供网格内「确认」勾选框与按钮门控，避免未填齐的截图被计入报销。
    public bool CanToggleConfirmed => Confirmed || IsReadyToConfirm;
    // 状态色：已确认=青绿（计入合计），待确认=黄色警告
    public string StatusColor => Confirmed ? "#6AD4CE" : "#EDC389";
    public event Action? Changed;
    // 任一字段变化都通知 VM 重算无票合计，并刷新自身所有显示属性
    private void OnAnyChanged() { Changed?.Invoke(); Notify(string.Empty); }
}
