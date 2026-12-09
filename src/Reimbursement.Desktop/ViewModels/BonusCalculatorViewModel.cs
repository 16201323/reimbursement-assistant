using System.Collections.ObjectModel;
using Reimbursement.Desktop.Infrastructure;

namespace Reimbursement.Desktop.ViewModels;

// 年终奖测算窗口的视图模型：纯前端调用 Core.BonusTaxCalculator，输入即算，结果与 Worker 自检断言同源。
// 输入用 decimal 属性，setter 触发重算；窗口代码后台在 TextChanged 时解析文本并赋值，保证实时。
public sealed class BonusCalculatorViewModel : ObservableObject
{
    private static string Money(decimal v) => v.ToString("N2");

    public BonusCalculatorViewModel()
    {
        RecomputeA();
        RecomputeB();
    }

    // ===== Tab A：年终奖两方案（并入综合所得 vs 单独计税）=====
    private decimal _salary = 300000m;
    private decimal _insurance = 36000m;
    private decimal _special = 24000m;
    private decimal _other = 0m;
    private decimal _bonus = 50000m;
    private BonusPlanResult? _plan;

    public decimal Salary { get => _salary; set { if (Set(ref _salary, value)) RecomputeA(); } }
    public decimal Insurance { get => _insurance; set { if (Set(ref _insurance, value)) RecomputeA(); } }
    public decimal SpecialDeduction { get => _special; set { if (Set(ref _special, value)) RecomputeA(); } }
    public decimal OtherDeduction { get => _other; set { if (Set(ref _other, value)) RecomputeA(); } }
    public decimal Bonus { get => _bonus; set { if (Set(ref _bonus, value)) RecomputeA(); } }

    public BonusPlanResult? Plan { get => _plan; private set => Set(ref _plan, value); }

    public string TaxableIncomeText => _plan is null ? "—" : Money(_plan.SalaryTaxableIncome);
    public string TaxMergeText => _plan is null ? "—" : Money(_plan.TaxMerge);
    public string TaxSeparateText => _plan is null ? "—" : Money(_plan.TaxSeparate);
    public string NetMergeText => _plan is null ? "—" : Money(_plan.NetMerge);
    public string NetSeparateText => _plan is null ? "—" : Money(_plan.NetSeparate);
    public string SavingText => _plan is null ? "—" : Money(_plan.TaxSaving);
    public bool MergeIsBetter => _plan is { BetterMerge: true };
    public bool SeparateIsBetter => _plan is { BetterMerge: false };
    public string BlindWarning => _plan is not { InBlindZone: true } p ? ""
        : $"注意：年终奖 {Money(_bonus)} 元落入盲区，建议按 {Money(p.SuggestedBonus)} 元发放，避免多发少得。";

    private void RecomputeA()
    {
        Plan = BonusTaxCalculator.Compare(_salary, _insurance, _special, _other, _bonus);
        Notify(nameof(TaxableIncomeText)); Notify(nameof(TaxMergeText)); Notify(nameof(TaxSeparateText));
        Notify(nameof(NetMergeText)); Notify(nameof(NetSeparateText)); Notify(nameof(SavingText));
        Notify(nameof(MergeIsBetter)); Notify(nameof(SeparateIsBetter)); Notify(nameof(BlindWarning));
    }

    // ===== Tab B：总包拆分（枚举奖金占比 0/24 ~ 24/24 共 25 档，取总税额最小）=====
    private decimal _total = 500000m;
    private decimal _bInsurance = 36000m;
    private decimal _bSpecial = 24000m;
    private decimal _bOther = 0m;
    private BonusSplitResult? _split;

    public decimal Total { get => _total; set { if (Set(ref _total, value)) RecomputeB(); } }
    public decimal BInsurance { get => _bInsurance; set { if (Set(ref _bInsurance, value)) RecomputeB(); } }
    public decimal BSpecial { get => _bSpecial; set { if (Set(ref _bSpecial, value)) RecomputeB(); } }
    public decimal BOther { get => _bOther; set { if (Set(ref _bOther, value)) RecomputeB(); } }

    public BonusSplitResult? Split { get => _split; private set => Set(ref _split, value); }
    public ObservableCollection<SplitRow> SplitRows { get; } = [];

    public string OptimalBonusText => _split is null ? "—" : Money(_split.OptimalBonus);
    public string OptimalSalaryText => _split is null ? "—" : Money(_split.OptimalSalary);
    public string OptimalTaxText => _split is null ? "—" : Money(_split.OptimalTax);
    public string OptimalNetText => _split is null ? "—" : Money(_split.OptimalNet);
    public string SavingVsAllSalaryText => _split is null ? "—" : Money(_split.TaxSavingVsAllSalary);

    private void RecomputeB()
    {
        Split = BonusTaxCalculator.OptimalSplit(_total, _bInsurance, _bSpecial, _bOther);
        Notify(nameof(OptimalBonusText)); Notify(nameof(OptimalSalaryText)); Notify(nameof(OptimalTaxText));
        Notify(nameof(OptimalNetText)); Notify(nameof(SavingVsAllSalaryText));
        RebuildSplitRows();
    }

    // 重建 25 档拆分明细，最优档高亮（由窗口 DataGrid 行样式根据 IsOptimal 触发）。
    private void RebuildSplitRows()
    {
        SplitRows.Clear();
        if (_split is null) return;
        for (var i = 0; i <= 24; i++)
        {
            var bonus = decimal.Round(_total * i / 24m, 2, MidpointRounding.AwayFromZero);
            var salary = _total - bonus;
            var taxable = BonusTaxCalculator.SalaryTaxableIncome(salary, _bInsurance, _bSpecial, _bOther);
            var taxMerge = BonusTaxCalculator.YearIncomeTax(taxable + bonus);
            var taxSeparate = BonusTaxCalculator.YearIncomeTax(taxable) + BonusTaxCalculator.BonusSeparatedTax(bonus);
            var tax = Math.Min(taxMerge, taxSeparate);
            var method = taxMerge <= taxSeparate ? "并入" : "单独";
            SplitRows.Add(new SplitRow
            {
                Ratio = $"{i}/24",
                Bonus = Money(bonus),
                Salary = Money(salary),
                Method = method,
                Tax = Money(tax),
                Net = Money(_total - _bInsurance - tax),
                IsOptimal = bonus == _split.OptimalBonus,
            });
        }
    }
}

// 拆分明细行：一次性构建，属性只读，DataGrid 单向绑定即可。
public sealed class SplitRow
{
    public string Ratio { get; init; } = "";
    public string Bonus { get; init; } = "";
    public string Salary { get; init; } = "";
    public string Method { get; init; } = "";
    public string Tax { get; init; } = "";
    public string Net { get; init; } = "";
    public bool IsOptimal { get; init; }
}
