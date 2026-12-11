using Reimbursement.Desktop.Infrastructure;

namespace Reimbursement.Desktop.Models;

/// <summary>
/// 无票报销（付款截图）行模型。与 InvoiceRow 分离：无票不走 PDF 识别，金额/日期/类别由人工填写。
/// 三套独立逻辑：①确认（Confirmed，纯手工核对状态，只影响状态列显示）；
/// ②纳入报销（IsIncluded，勾选后才计入合计并嵌入报销单，与发票侧 IsIncluded 同语义）；
/// ③月份匹配（IsMonthMatch，不匹配时状态列显示「月份不符」且禁止纳入，避免跨月记录导出失败）。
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
                // 日期改成跨月后：已纳入的行必须自动取消纳入（纳入⇒月份匹配，否则跨月行会污染合计并导致导出失败）；
                // 确认态（Confirmed）与月份解耦，不随日期变化自动取消——它只是手工核对标记。
                if (!IsMonthMatch && _included) IsIncluded = false;
                OnAnyChanged();
            }
        }
    }
    // 任务锁定的年月（由 VM 在导入/改月时注入）。默认 0 表示「未启用月份校验」，IsMonthMatch 视为匹配（向后兼容）。
    private int _taskYear;
    public int TaskYear { get => _taskYear; set { if (Set(ref _taskYear, value)) ReevaluateMonth(); } }
    private int _taskMonth;
    public int TaskMonth { get => _taskMonth; set { if (Set(ref _taskMonth, value)) ReevaluateMonth(); } }
    // 任务年月变化后重算：若变跨月且已纳入，自动取消纳入（与 Date setter 同口径，三处一致）；确认态不随月份自动取消。
    private void ReevaluateMonth()
    {
        if (!IsMonthMatch && _included) IsIncluded = false;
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
    // 确认态：纯手工核对标记（已确认/待确认），与「纳入报销」「月份匹配」完全解耦——
    // 点确认只改状态列显示，不影响合计与导出；跨月行也可确认（状态列仍优先显示「月份不符」）。
    public bool Confirmed { get => _confirmed; set { if (Set(ref _confirmed, value)) OnAnyChanged(); } }
    // 是否纳入报销：勾选后才计入合计并嵌入报销单（与发票侧 IsIncluded 同语义）。
    // 不变量：已纳入 ⇒ 月份匹配且三项齐全（IsEligible）；不满足时置纳入会被拒绝，变跨月时自动取消。
    private bool _included;
    // 纳入勾选：允许随时取消（置 false 不受资格限制），仅在具备纳入资格时才能勾选（置 true）；
    // 这样跨月/未填齐变跨月时的自动取消纳入才能生效，保持「已纳入 ⇒ 月份匹配且三项齐全」不变量。
    public bool IsIncluded { get => _included; set { if (value && !IsEligible) return; if (Set(ref _included, value)) OnAnyChanged(); } }
    // 纳入资格：日期/类别/金额三项齐全 且 月份匹配。镜像发票侧 IsEligible，用于门控纳入勾选框。
    public bool IsEligible => IsReadyToConfirm && IsMonthMatch;
    public bool IsBlocked => !IsEligible;   // 供网格显示「×」占位（不可纳入）
    public string Note { get; set; } = "";
    public bool CanEdit => true;                       // 无票记录始终允许人工编辑
    public string DateText => Date == DateTime.MinValue ? "未填写" : Date.ToString("yyyy-MM-dd");
    public string AmountText => $"¥{Amount:N2}";
    // 状态列：跨月优先显示「月份不符」（仅提示，不影响确认态本身）；否则按确认态显示 已确认/待确认。
    // 状态与是否勾选纳入完全解耦：纳入另由 IsIncluded 控制合计与导出。
    public string StatusText => !IsMonthMatch ? "月份不符" : Confirmed ? "已确认" : "待确认";
    public string ConfirmButtonText => Confirmed ? "取消确认" : "确认";
    // 就绪条件：付款日期、费用类别、金额三项都必须有效填写（日期未填=MinValue；类别留空；金额为 0 均视为未填齐）。
    // 就绪同时驱动「可确认」与「可纳入」资格；与月份无关——跨月行仍可就绪，只是纳入资格 IsEligible 另要求月份匹配。
    public bool IsReadyToConfirm => Date != DateTime.MinValue && !string.IsNullOrWhiteSpace(Category) && Amount > 0m;
    // 能否切换确认态：确认是纯手工状态，仅要求三项齐全（已确认行始终可取消）；与月份/纳入无关，跨月行也可确认。
    public bool CanToggleConfirmed => Confirmed || IsReadyToConfirm;
    // 状态色：月份不符=红色警示，已确认=青绿，待确认=黄色警告（颜色只表达状态，不改变纳入资格——纳入资格由 IsEligible 决定）
    public string StatusColor => !IsMonthMatch ? "#E07C7C" : Confirmed ? "#6AD4CE" : "#EDC389";
    public event Action? Changed;
    // 任一字段变化都通知 VM 重算无票合计，并刷新自身所有显示属性
    private void OnAnyChanged() { Changed?.Invoke(); Notify(string.Empty); }
}
