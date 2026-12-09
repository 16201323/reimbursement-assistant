using System.Globalization;

// 与本项目 Contracts.cs / DefaultConfiguration.cs 一致，类型放在全局命名空间，便于 Worker / Desktop 直接引用。
/// <summary>
/// 年终奖个税测算：严格依据现行全年一次性奖金单独计税政策（执行至 2027-12-31）与综合所得年度税率表。
/// 所有金额按金融口径四舍五入到分（MidpointRounding.AwayFromZero），与 BusinessRules.MoneyEquals 保持一致。
/// 仅负责纯计算，不读取配置、不做 UI；供 Desktop 年终奖测算窗口与 Worker 自检断言共用。
/// </summary>
public static class BonusTaxCalculator
{
    // 基本减除费用：6 万元/年（综合所得）
    public const decimal StandardDeduction = 60000m;

    // 综合所得年度税率表：(应纳税所得额上限, 税率, 速算扣除数)，上限按升序，所得额 ≤ 上限即命中该档
    private static readonly (decimal Ceiling, decimal Rate, decimal Deduction)[] YearBrackets =
    {
        (36000m, 0.03m, 0m),
        (144000m, 0.10m, 2520m),
        (300000m, 0.20m, 16920m),
        (420000m, 0.25m, 31920m),
        (660000m, 0.30m, 52920m),
        (960000m, 0.35m, 85920m),
        (decimal.MaxValue, 0.45m, 181920m),
    };

    // 年终奖单独计税月度税率表：奖金 ÷ 12 后按月度应纳税所得额找档，(上限, 税率, 速算扣除数)
    private static readonly (decimal Ceiling, decimal Rate, decimal Deduction)[] BonusBrackets =
    {
        (3000m, 0.03m, 0m),
        (12000m, 0.10m, 210m),
        (25000m, 0.20m, 1410m),
        (35000m, 0.25m, 2660m),
        (55000m, 0.30m, 4410m),
        (80000m, 0.35m, 7160m),
        (decimal.MaxValue, 0.45m, 15160m),
    };

    // 年终奖盲区：(临界点, 上限)。奖金落入 (临界点, 上限] 时，多发反而税后更少，建议下调到临界点。
    private static readonly (decimal Threshold, decimal Ceiling)[] BlindZones =
    {
        (36000m, 38566.67m),
        (144000m, 160500m),
        (300000m, 318333.33m),
        (420000m, 447500m),
        (660000m, 706538.46m),
        (960000m, 1120000m),
    };

    private static decimal Round2(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>综合所得年度个税（传入应纳税所得额，应为扣除 6 万、三险一金、专项附加等之后的金额）。</summary>
    public static decimal YearIncomeTax(decimal taxableIncome)
    {
        if (taxableIncome <= 0) return 0m;
        foreach (var bracket in YearBrackets)
            if (taxableIncome <= bracket.Ceiling)
                return Round2(taxableIncome * bracket.Rate - bracket.Deduction);
        return 0m; // 不会到达，最后一档上限为 MaxValue
    }

    /// <summary>年终奖单独计税：奖金 ÷ 12 找月度档，税额 = 奖金 × 税率 − 速算扣除数（速算扣除数只减一次）。</summary>
    public static decimal BonusSeparatedTax(decimal bonus)
    {
        if (bonus <= 0) return 0m;
        var monthly = bonus / 12m;
        foreach (var bracket in BonusBrackets)
            if (monthly <= bracket.Ceiling)
                return Round2(bonus * bracket.Rate - bracket.Deduction);
        return 0m;
    }

    /// <summary>判定奖金是否落入盲区；若落入，suggestedBonus 返回建议下调到的临界点，否则返回原奖金。</summary>
    public static bool IsInBlindZone(decimal bonus, out decimal suggestedBonus)
    {
        foreach (var zone in BlindZones)
        {
            if (bonus > zone.Threshold && bonus <= zone.Ceiling)
            {
                suggestedBonus = zone.Threshold;
                return true;
            }
        }
        suggestedBonus = bonus;
        return false;
    }

    /// <summary>工资应纳税所得额 = 税前工资 − 6 万 − 三险一金 − 专项附加扣除 − 其他扣除（不为负）。</summary>
    public static decimal SalaryTaxableIncome(decimal salary, decimal insurance, decimal specialDeduction, decimal otherDeduction)
        => Math.Max(0m, salary - StandardDeduction - insurance - specialDeduction - otherDeduction);

    /// <summary>两方案对比：A 年终奖并入综合所得；B 年终奖单独计税。</summary>
    public static BonusPlanResult Compare(decimal salary, decimal insurance, decimal specialDeduction, decimal otherDeduction, decimal bonus)
    {
        var taxable = SalaryTaxableIncome(salary, insurance, specialDeduction, otherDeduction);
        var taxMerge = YearIncomeTax(SalaryTaxableIncome(salary + bonus, insurance, specialDeduction, otherDeduction));
        var taxSeparate = YearIncomeTax(taxable) + BonusSeparatedTax(bonus); // 方案 B：工资 + 奖金单独计税
        var gross = salary + bonus - insurance;                              // 税后到手基数（工资+奖金−个人承担三险一金）
        var inBlind = IsInBlindZone(bonus, out var suggested);
        return new BonusPlanResult(
            SalaryTaxableIncome: Round2(taxable),
            TaxMerge: taxMerge,
            TaxSeparate: taxSeparate,
            NetMerge: Round2(gross - taxMerge),
            NetSeparate: Round2(gross - taxSeparate),
            BetterMerge: taxMerge <= taxSeparate,
            TaxSaving: Round2(Math.Abs(taxMerge - taxSeparate)),
            InBlindZone: inBlind,
            SuggestedBonus: inBlind ? Round2(suggested) : Round2(bonus));
    }

    /// <summary>
    /// 总包拆分：给定全年总预算（工资 + 年终奖），枚举奖金占比寻找总税额最小的拆分。
    /// 枚举步长为总预算的 1/24（覆盖 0/24 ~ 24/24 共 25 档），与设计文档一致。
    /// </summary>
    public static BonusSplitResult OptimalSplit(decimal total, decimal insurance, decimal specialDeduction, decimal otherDeduction)
    {
        var bestTax = decimal.MaxValue;
        var bestBonus = 0m;
        for (var i = 0; i <= 24; i++)
        {
            var bonus = Math.Round(total * i / 24m, 2, MidpointRounding.AwayFromZero);
            var salary = total - bonus;
            var taxable = SalaryTaxableIncome(salary, insurance, specialDeduction, otherDeduction);
            var taxMerge = YearIncomeTax(SalaryTaxableIncome(total, insurance, specialDeduction, otherDeduction));
            var taxSeparate = YearIncomeTax(taxable) + BonusSeparatedTax(bonus);
            var tax = Math.Min(taxMerge, taxSeparate);
            if (tax < bestTax) { bestTax = tax; bestBonus = bonus; }
        }
        var bestSalary = total - bestBonus;
        var allSalaryTax = YearIncomeTax(SalaryTaxableIncome(total, insurance, specialDeduction, otherDeduction));
        return new BonusSplitResult(
            OptimalBonus: Round2(bestBonus),
            OptimalSalary: Round2(bestSalary),
            OptimalTax: Round2(bestTax),
            OptimalNet: Round2(total - insurance - bestTax),
            TaxSavingVsAllSalary: Round2(allSalaryTax - bestTax));
    }

    /// <summary>供 UI 展示的人类可读税率档信息（年终奖测算窗口展示"按 X% 档"等）。</summary>
    public static string DescribeBonusBracket(decimal bonus)
    {
        if (bonus <= 0) return "—";
        var monthly = bonus / 12m;
        foreach (var bracket in BonusBrackets)
            if (monthly <= bracket.Ceiling)
                return (bracket.Rate * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
        return "45%";
    }
}

/// <summary>年终奖两方案对比结果。</summary>
public record BonusPlanResult(
    decimal SalaryTaxableIncome,
    decimal TaxMerge,       // 方案 A：并入综合所得的税额
    decimal TaxSeparate,    // 方案 B：年终奖单独计税的税额
    decimal NetMerge,       // 方案 A 税后到手
    decimal NetSeparate,    // 方案 B 税后到手
    bool BetterMerge,       // true=方案 A 更优
    decimal TaxSaving,      // 两方案税额差额（绝对值）
    bool InBlindZone,       // 奖金是否落入盲区
    decimal SuggestedBonus  // 盲区建议发放金额（不落入则等于原奖金）
);

/// <summary>总包拆分最优结果。</summary>
public record BonusSplitResult(
    decimal OptimalBonus,
    decimal OptimalSalary,
    decimal OptimalTax,
    decimal OptimalNet,
    decimal TaxSavingVsAllSalary);
