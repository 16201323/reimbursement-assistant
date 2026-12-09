public static class FinanceMoney
{
    public static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
    public static void Nonnegative(params decimal[] values)
    {
        if (values.Any(v => v < 0 || v != Round(v))) throw new ArgumentException("金额须为非负数，最多两位小数。");
    }
}

public enum LaborVatMode { Withhold, AlreadyPaid, ConfirmedOutsideScope }

public sealed record LaborTaxOptions(DateOnly Date)
{
    public LaborVatMode Mode { get; init; }
    public decimal VatRate { get; init; } = .01m;
    public decimal CityRate { get; init; } = .07m;
    public bool HalfSurcharges { get; init; } = true;
    public bool EducationExemption { get; init; } = true;
    public bool DeductSurcharges { get; init; } = true;
    public decimal PriorMonthlySales { get; init; }
    public decimal? PaidVat { get; init; }
    public decimal? PaidCity { get; init; }
    public decimal? PaidEducation { get; init; }
    public decimal? PaidLocalEducation { get; init; }
}

public sealed record LaborTaxResult(decimal Gross, decimal Income, decimal Vat, decimal CityTax,
    decimal EducationTax, decimal LocalEducationTax, decimal Expense, decimal AllowedTaxes,
    decimal TaxableIncome, decimal TaxRate, decimal QuickDeduction, decimal IncomeTax,
    decimal WithheldTotal, decimal Transfer, decimal Net)
{
    public decimal Surcharges => CityTax + EducationTax + LocalEducationTax;
    public decimal TotalTax => Vat + Surcharges + IncomeTax;
}

public static class LaborTaxCalculator
{
    public static LaborTaxResult Forward(decimal gross, LaborTaxOptions o)
    {
        FinanceMoney.Nonnegative(gross, o.PriorMonthlySales, o.PaidVat ?? 0, o.PaidCity ?? 0, o.PaidEducation ?? 0, o.PaidLocalEducation ?? 0);
        if (o.Date < new DateOnly(2026,11,1) || o.Date > new DateOnly(2027,12,31))
            throw new ArgumentException("当前规则覆盖2026-11-01至2027-12-31，请先核实该日期政策。");
        if (o.VatRate is not (.01m or .03m) || o.CityRate is not (.07m or .05m or .01m) || !Enum.IsDefined(o.Mode))
            throw new ArgumentException("请选择有效税率和扣缴方式。");
        if (o.Mode == LaborVatMode.ConfirmedOutsideScope &&
            (o.PaidVat == null || o.PaidCity == null || o.PaidEducation == null || o.PaidLocalEducation == null))
            throw new ArgumentException("范围外/按期纳税请填已确认税费，不能自动按七类服务推算。");
        var sales = FinanceMoney.Round(gross / (1 + o.VatRate));
        var calculatedVat = sales >= 1000 ? FinanceMoney.Round(gross / (1 + o.VatRate) * o.VatRate) : 0;
        var vat = o.Mode == LaborVatMode.Withhold ? calculatedVat : o.PaidVat ?? calculatedVat;
        if (vat > gross) throw new ArgumentException("已缴增值税不能大于合同金额。");
        var income = gross - vat;
        var multiplier = o.HalfSurcharges ? .5m : 1m;
        var exemptEducation = o.EducationExemption && o.PriorMonthlySales + income <= 100000;
        var city = FinanceMoney.Round(vat * o.CityRate * multiplier);
        var education = exemptEducation ? 0 : FinanceMoney.Round(vat * .03m * multiplier);
        var local = exemptEducation ? 0 : FinanceMoney.Round(vat * .02m * multiplier);
        if (o.Mode != LaborVatMode.Withhold)
        {
            city = o.PaidCity ?? city; education = o.PaidEducation ?? education; local = o.PaidLocalEducation ?? local;
        }
        var allowed = o.DeductSurcharges ? city + education + local : 0;
        if (vat + city + education + local > gross) throw new ArgumentException("已缴税费合计不能大于合同金额。");
        var expense = income <= 4000 ? Math.Min(800, income) : FinanceMoney.Round(income * .2m);
        var taxable = Math.Max(0, income - expense - allowed);
        var (rate, quick) = taxable <= 20000 ? (.2m, 0m) : taxable <= 50000 ? (.3m, 2000m) : (.4m, 7000m);
        var pit = FinanceMoney.Round(taxable * rate - quick);
        var withholding = pit + (o.Mode == LaborVatMode.Withhold ? vat + city + education + local : 0);
        return new(gross, income, vat, city, education, local, expense, allowed, taxable, rate, quick, pit,
            withholding, gross - withholding, gross - vat - city - education - local - pit);
    }

    // 按VAT与教育附加门槛分段；段内按分二分后扫描邻域，应对分项舍入产生的分级微小回落。
    public static LaborTaxResult Reverse(decimal target, LaborTaxOptions o)
    {
        FinanceMoney.Nonnegative(target);
        var fixedExtras = (o.PaidCity ?? 0) + (o.PaidEducation ?? 0) + (o.PaidLocalEducation ?? 0);
        var minimum = o.Mode == LaborVatMode.Withhold ? 0 : decimal.Ceiling(
            ((o.PaidVat ?? 0) + fixedExtras * (o.PaidVat.HasValue ? 1 : 1 + o.VatRate)) * 100) / 100;
        var upper = Math.Max(minimum + target * 2 + 100, 2000);
        while (Forward(upper, o).Net < target) upper *= 2;
        var vatCut = 1000 * (1 + o.VatRate);
        var educationCut = o.PaidVat.HasValue && o.Mode != LaborVatMode.Withhold
            ? 100000 - o.PriorMonthlySales + o.PaidVat.Value
            : (100000 - o.PriorMonthlySales) * (1 + o.VatRate);
        var cuts = new SortedSet<decimal> { minimum, upper + .01m };
        foreach (var cut in new[] { vatCut, educationCut })
        {
            // 实际分项舍入可使免征边界前后移动数分，隔离其附近区段。
            var center = FinanceMoney.Round(cut);
            foreach (var delta in new[] { -.10m, 0m, .01m, .10m })
                if (center + delta > minimum && center + delta <= upper) cuts.Add(center + delta);
        }
        LaborTaxResult? best = null;
        var boundaries = cuts.ToArray();
        for (var i = 0; i < boundaries.Length - 1; i++)
        {
            var left = decimal.Ceiling(boundaries[i] * 100);
            var right = decimal.Floor((boundaries[i+1] - .01m) * 100);
            if (left > right || Forward(right/100, o).Net + .03m < target) continue;
            var start = left;
            while (left < right)
            {
                var mid = decimal.Floor((left + right)/2);
                if (Forward(mid/100, o).Net >= target) right = mid; else left = mid + 1;
            }
            for (var cents = Math.Max(start, left - 100); cents <= Math.Min(left + 100, decimal.Floor((boundaries[i+1]-.01m)*100)); cents++)
            {
                var candidate = Forward(cents/100, o);
                if (candidate.Net >= target && (best == null || candidate.Gross < best.Gross)) best = candidate;
            }
        }
        return best ?? throw new ArgumentException("当前条件无法求得满足目标的按分合同价，请检查已缴税费。");
    }
}
