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
    public DateTime Date
    {
        get => _date;
        set
        {
            if (Set(ref _date, value))
            {
                // 日期被改成跨月后，若该行此前已确认，必须自动取消确认——否则已确认的跨月行会污染合计并导致导出失败
                if (!IsMonthMatch && _confirmed) Confirmed = false;
                OnAnyChanged();
            }
        }
    }
    // 任务锁定的年月（由 VM 在导入/改月时注入）。默认 0 表示「未启用月份校验」，IsMonthMatch 视为匹配（向后兼容）。
    private int _taskYear;
    public int TaskYear { get => _taskYear; set { if (Set(ref _taskYear, value)) ReevaluateMonth(); } }
    private int _taskMonth;
    public int TaskMonth { get => _taskMonth; set { if (Set(ref _taskMonth, value)) ReevaluateMonth(); } }
    // 任务年月变化后重算：若变跨月且已确认，自动取消确认（与 Date setter 同口径，三处一致）
    private void ReevaluateMonth()
    {
        if (!IsMonthMatch && _confirmed) Confirmed = false;
        OnAnyChanged();
    }
    // 月份是否匹配当前任务：日期有效且年月均等于任务锁定年月。TaskYear/TaskMonth 为 0 时未启用校验，视为匹配。
    public bool IsMonthMatch => _taskYear <= 0 || _taskMonth <= 0
        || (Date != DateTime.MinValue && Date.Year == _taskYear && Date.Month == _taskMonth);
    // 费用类别：未选时用 null（而非空串）。WPF ComboBox 对 null 认作「无选中」会清空显示；
    // 但对不在 ItemsSource 里的空串却会残留上一行的选中值，造成「预览显示已选、实际行未填」的错觉。
    // 导入时 OCR 未命中关键词得到空串，这里统一归一为 null，让 ComboBox 正确清空。
    private string? _category = "交通票据";
    public string? Category { get => _category; set { var v = string.IsNullOrWhiteSpace(value) ? null : value; if (Set(ref _category, v)) OnAnyChanged(); } }
    private decimal _amount;
    public decimal Amount { get => _amount; set { if (Set(ref _amount, Math.Max(0m, value))) OnAnyChanged(); } }
    private bool _confirmed;
    // 确认态不变量：已确认 ⇒ 月份匹配。跨月行禁止被置为已确认（取消确认始终允许），从根上杜绝跨月记录计入合计/导出。
    public bool Confirmed { get => _confirmed; set { var v = value && IsMonthMatch; if (Set(ref _confirmed, v)) OnAnyChanged(); } }
    public string Note { get; set; } = "";
    public bool CanEdit => true;                       // 无票记录始终允许人工编辑
    public string DateText => Date == DateTime.MinValue ? "未填写" : Date.ToString("yyyy-MM-dd");
    public string AmountText => $"¥{Amount:N2}";
    // 状态列：跨月优先显示「月份不符」（不可确认/不计入导出）；否则按确认态显示
    public string StatusText => !IsMonthMatch ? "月份不符" : Confirmed ? "已确认" : "待确认";
    public string ConfirmButtonText => Confirmed ? "取消确认" : "确认";
    // 确认前置条件：付款日期、费用类别、金额三项都必须有效填写，缺一不可确认。
    // （日期未填=DateTime.MinValue；类别留空；金额为 0 均视为未填齐）—— 就绪判断与月份无关，跨月行仍可「就绪」但不可确认。
    public bool IsReadyToConfirm => Date != DateTime.MinValue && !string.IsNullOrWhiteSpace(Category) && Amount > 0m;
    // 能否切换确认态：必须月份匹配；已确认行（月份必然匹配）始终可取消，未确认行需三项齐全才能确认。
    // 供网格内「确认」勾选框与按钮门控，避免跨月/未填齐的截图被计入报销。
    public bool CanToggleConfirmed => IsMonthMatch && (Confirmed || IsReadyToConfirm);
    // 状态色：月份不符=红色警示，已确认=青绿（计入合计），待确认=黄色警告
    public string StatusColor => !IsMonthMatch ? "#E07C7C" : Confirmed ? "#6AD4CE" : "#EDC389";
    public event Action? Changed;
    // 任一字段变化都通知 VM 重算无票合计，并刷新自身所有显示属性
    private void OnAnyChanged() { Changed?.Invoke(); Notify(string.Empty); }
}
