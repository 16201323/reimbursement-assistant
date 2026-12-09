public enum WaterFundSubject { General, Bank, Insurance, Nonbank }

public sealed record WaterFundResult(decimal Threshold, decimal RatePermille, decimal CollectionRatio,
    decimal Original, decimal Relief, decimal Payable, string Reason);

public static class WaterFundCalculator
{
    public static WaterFundResult Calculate(DateOnly period, bool quarterly, decimal exemptionSales,
        decimal recognizedBasis, bool eligibleSmallEnterprise, WaterFundSubject subject)
    {
        FinanceMoney.Nonnegative(exemptionSales, recognizedBasis);
        if (period.Year < 2026 || !Enum.IsDefined(subject)) throw new ArgumentException("请选择2026年起的所属期与有效主体类型。");
        var threshold = quarterly ? 300000m : 100000m;
        var rate = subject is WaterFundSubject.Bank or WaterFundSubject.Insurance ? .4m : .6m;
        var ratio = eligibleSmallEnterprise && period.Year == 2026 ? .9m : 1m;
        var original = FinanceMoney.Round(recognizedBasis * rate / 1000);
        var exempt = exemptionSales <= threshold;
        var payable = exempt ? 0 : FinanceMoney.Round(recognizedBasis * rate / 1000 * ratio);
        var reason = exempt ? "销售额不超过免征线，免征优先" : ratio < 1 ? "2026年符合中小微条件：按费率的90%征收（减征10%）"
            : period.Year > 2026 ? "2026年优惠已到期，未自动延续：按100%征收，后续新政需复核" : "未选择中小微资格，按100%征收";
        return new(threshold, rate, exempt ? 0 : ratio, original, original - payable, payable, reason);
    }
}
