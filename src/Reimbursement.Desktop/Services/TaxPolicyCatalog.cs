using System.Diagnostics;

namespace Reimbursement.Desktop.Services;

public sealed record TaxPolicy(string Title, string Period, string Summary, string SourceUrl, string? DownloadUrl = null)
{
    public bool HasDownload => DownloadUrl != null;
}

public static class TaxPolicyCatalog
{
    public static IReadOnlyList<TaxPolicy> Labor { get; } = [
        new("境内单位代扣代缴自然人增值税管理办法 · 2026年第28号","2026-11-01起",
            "境内单位购买自然人七类规定服务，符合按次纳税等条件时扣缴增值税；已缴税不重复代扣。不扣缴/免税不当然免于申报。范围外、按期纳税、个体工商户、互联网平台等不能直接套用。",
            "https://fgk.chinatax.gov.cn/zcfgk/c102416/c5252181/content.html",
            "https://dalian.chinatax.gov.cn/module/download/downfile.jsp?classid=0&filename=247afc0eff8041c8869a701b3219a8fa.pdf"),
        new("增值税优惠衔接 · 财政部税务总局2026年第10号","1%及起征点口径核验至2027-12-31",
            "符合条件的3%应税交易减按1%。按次（日）不含税销售额达到1000元全额计税。收入先剔除增值税；优惠不适用或放弃时选择3%。同日同一单位的业务合并判断，不拆分规避。",
            "https://szs.mof.gov.cn/zhengcefabu/202601/t20260131_3983036.htm"),
        new("一般劳务报酬预扣 · 国家税务总局2018年第61号","居民个人一般劳务；非年度汇算最终税额",
            "不超过4000元的每次不含VAT收入减费用800元；超过4000减20%费用。应纳税所得额按20%/30%/40%三级预扣，速算扣除0/2000/7000。允许扣除的附加税费作为其他扣除单列，不重复减收入；须具有适用依据与凭证。非居民、平台累计预扣、经营所得等另算。",
            "https://www.chinatax.gov.cn/chinatax/n810341/n810765/n3359382/201812/c4182700/content.html"),
        new("教育两项附加免征 · 财税〔2016〕12号","月不超过10万元（含本次）；符合条件适用",
            "教育费附加、地方教育附加依符合条件的月/季销售额判断免征。本工具对按次自然人用本月累计含本次收入判断，不以付款前累计单独判断；城建税不依此条免征。",
            "https://www.mof.gov.cn/gkml/caizhengwengao/wg2016/wg201603/201607/t20160705_2344752.htm"),
        new("六税两费减半 · 财政部税务总局2023年第12号","2023-01-01—2027-12-31",
            "符合条件的小规模纳税人等减半征收城建税和教育两项附加；先适用免征，再计算非免征税费的减半。与国家税务总局同文号的个体工商户个税公告不同。",
            "https://gtm-cn-uqm3dbhc20k.guangdong.chinatax.gov.cn/gdsw/gzsw_xwqyzcwj/2023-10/17/content_4ab835af9efd4fe5913052e6e70bb1e7.shtml"),
        new("城市维护建设税法","市区7% / 县城镇5% / 其他1%",
            "依据依法实际缴纳的增值税等税额计算。地点需按适用纳税地点确认，不仅依据收款人家庭地址。",
            "https://fgk.chinatax.gov.cn/zcfgk/c100009/c5193055/content.html"),
        new("税务总局 · 自然人增值税政策即问即答","2026-11发布",
            "官方逐项解释七类服务、购买方与销售方身份、按次与按期纳税、已缴税及申报等情形。建议首次使用先阅读。",
            "https://www.chinatax.gov.cn/chinatax/c102414/c5253526/5253526/files/境内单位代扣代缴自然人增值税政策即问即答-20261113161625338.pdf",
            "https://www.chinatax.gov.cn/chinatax/c102414/c5253526/5253526/files/境内单位代扣代缴自然人增值税政策即问即答-20261113161625338.pdf")
    ];
    public static IReadOnlyList<TaxPolicy> Water { get; } = [
        new("中小微征收比例 · 皖财综〔2022〕299号","须结合延续文件判断所属期",
            "按现有费率90%征收，即减征10%，不是减征90%。划型依据适用行业营业收入/资产指标；营业收入采用上一会计年度VAT销售额，资产采用上年末值。新开业、不满年度需按规定年化。不仅凭单个销售额自动认定中小微。",
            "https://www.cnjx.gov.cn/OpennessContent/show/2393727.html",
            "https://www.cnjx.gov.cn/OpennessContent/download/2393727.html"),
        new("延续减征 · 皖财综〔2026〕196号","延续至2026-12-31；2027不自动沿用",
            "2026有效所属期符合中小微条件时按90%征收。2025不足完整年度、2026新开业的收入按规定年化。到期不意味着2026已失效；本工具2027起使用100%征收且提示复核新政策。",
            "https://www.ahjx.gov.cn/OpennessContent/show/3681238.html",
            "https://www.ahjd.gov.cn/OpennessContent/download/3775297.html"),
        new("免征线 · 财税〔2016〕12号","月≤10万元 / 季≤30万元，免征优先",
            "免征判断使用相应征期销售额，含应计入的免税收入。免征成立时测算应缴为0，不再重复享受减征。VAT起征点与水利免征不是同一规则。",
            "https://fgk.chinatax.gov.cn/zcfgk/c102416/c5194616/content.html"),
        new("安徽费率与基数 · 皖政〔2012〕54号等","安徽公开政府收费清单",
            "一般单位、个体及非银机构0.6‰，银行利息/保险保费收入口径0.4‰。公开政策列上年销售/营业收入。请另填认定的本期计费基数和分摊依据，不把当期免征销售额或上年全年收入直接反复套到每期。国家重大水利工程基金、电量计征和用地按次项目不使用本收入公式。",
            "https://www.ahlx.gov.cn/OpennessContent/show/3674935.html")
    ];
    public static void OpenOfficial(string url)
    {
        var uri=new Uri(url);
        if(uri.Scheme!="https" || !(uri.Host.EndsWith(".gov.cn",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("仅允许打开HTTPS政府网站政策链接。");
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute=true });
    }
}
