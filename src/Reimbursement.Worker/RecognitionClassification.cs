using System.Text.RegularExpressions;

internal sealed record RecognitionFeatures(bool Passenger, bool Fuel, string[] TransportTypes);
internal sealed record RecognitionCategory(string Category, string Subtype);

/// <summary>Only item descriptions and validated business features cross this boundary. No invoice text, seller or route addresses.</summary>
internal static class RecognitionClassification
{
    internal static bool IsAgencyAirfare(string name) =>
        Regex.IsMatch(name, @"^\*经纪代理服务\*代订机票(?:产品|服务|费)?$");

    public static RecognitionCategory Classify(IReadOnlyList<InvoiceItem> items, RecognitionFeatures features)
    {
        if (items.Count == 0) throw new InvalidDataException("分类无法确定：没有完整项目明细");
        var categories = items.Select(item => ClassifyItem(item.Name, features)).ToArray();
        var groups = categories.Select(c => c.Category).Distinct().ToArray();
        if (groups.Length > 1) return new("其他费用", "混合消费");
        var subtypes = categories.Select(c => c.Subtype).Distinct().ToArray();
        return new(groups[0], subtypes.Length == 1 ? subtypes[0] : "同类多项目");
    }

    private static RecognitionCategory ClassifyItem(string name, RecognitionFeatures features)
    {
        var match = Regex.Match(name, @"^\*([^*]+)\*(.+)$");
        if (!match.Success) throw new InvalidDataException("分类无法确定：项目缺少可确认的商品或服务类别");
        string group = match.Groups[1].Value, detail = match.Groups[2].Value;
        var hits = new List<RecognitionCategory>();
        void Add(bool condition, string category, string subtype) { if (condition) hits.Add(new(category, subtype)); }
        bool Has(string pattern) => Regex.IsMatch(detail, pattern);
        bool lifeServices = Regex.IsMatch(group, "^(生产生活服务|生活服务|住宿服务|餐饮服务|餐饮住宿服务)$");
        bool lodging = lifeServices && Has("住宿费|住宿服务|客房费|酒店房费|^房费$") && !Has("会议室|租赁|租金");
        bool dining = lifeServices && Has("餐饮|餐费|用餐费");
        bool fuel = Has("汽油|柴油|车用燃油") && Regex.IsMatch(group, "^(汽油|柴油|成品油|石油制品)$");
        bool parking = Regex.IsMatch(group, "^(停车服务|车辆停放服务|经营租赁|不动产经营租赁|现代服务|生活服务|生产生活服务)$") && Has("停车费|停车服务|车辆停放|停放服务");
        bool toll = Regex.IsMatch(group, "^(通行费|经营租赁|不动产经营租赁|道路通行服务)$") && Has("高速公路通行|道路通行|车辆通行|过路费|过桥费|^通行费$");
        bool transport = group == "交通运输服务";
        bool passenger = transport && Has("客运服务费|客运服务") && features.Passenger;
        bool taxi = transport && (Has("出租车|网约车") || passenger && features.TransportTypes.Length > 0 && features.TransportTypes.All(t => t == "出租车" || t == "网约车"));
        Add(lodging, "住宿费", "住宿"); Add(dining, "其他费用", "餐饮");
        Add(fuel, "车辆费", "加油"); Add(parking, "车辆费", "停车"); Add(toll, "车辆费", "道路通行");
        Add(transport && taxi, "交通票据", "打车");
        Add(passenger && !taxi, "交通票据", "旅客运输（工具未细分）");
        Add(transport && Has("航空旅客运输|航空客运|机票") || IsAgencyAirfare(name), "交通票据", "航空乘机");
        Add(transport && Has("铁路旅客运输|铁路客运"), "交通票据", "铁路");
        Add(transport && Has("长途客运|公路班线客运"), "交通票据", "长途客运");
        Add(transport && Has("公交|地铁|轨道交通"), "交通票据", "市内公共交通");
        Add(Regex.IsMatch(group, "^(酒|酒类)$") && Has("白酒|啤酒|葡萄酒|黄酒|酒"), "其他费用", "其他商品或服务");
        Add(Regex.IsMatch(group, "^(办公用品|文具|纸制品|办公耗材)$") && !Has("维修|租赁"), "其他费用", "办公用品");
        Add(Regex.IsMatch(group, "^(电信服务|通信服务|通讯服务)$") && Has("通信|通讯|电话|话费|宽带|互联网接入"), "其他费用", "通讯");
        Add(Regex.IsMatch(group, "^(生产生活服务|生活服务|会议服务|会务服务|现代服务|商务辅助服务|其他现代服务)$") && Has("会议服务|会务服务|会议费|会务费"), "其他费用", "会议");
        // Explicitly understood goods/services outside the three template-specific categories.
        Add(Regex.IsMatch(group, "^(研发和技术服务|信息技术服务|电子计算机|其他电子设备|计算机配套产品|计算机网络设备|水果|焙烤食品|其他食品)$"), "其他费用", "其他商品或服务");
        if (hits.Count > 1) throw new InvalidDataException("分类冲突：同一项目同时满足多个消费子类标准");
        // 结构一致性校验先于兜底：成品油/旅客运输的票面结构特征必须与项目内容一致，不能因兜底而放行异常票。
        if (features.Fuel && !fuel) throw new InvalidDataException("分类冲突：成品油标识与项目内容不一致");
        if (features.Passenger && (hits.Count == 0 || hits[0].Category != "交通票据")) throw new InvalidDataException("分类冲突：旅客运输结构与项目内容不一致");
        // 通用兜底：项目名已是合法的“*大类*明细”格式（上方 match.Success 已校验），但大类未命中任何已支持子类规则时，
        // 归到“其他费用/其他商品或服务”，避免正常发票因税收分类编码大类不在白名单而识别失败。
        // 连“*大类*明细”格式都不具备的项目（无税收分类前缀）仍在上方拒绝，不会进入此处兜底。
        if (hits.Count == 0) return new("其他费用", "其他商品或服务");
        string? supportedDescription = hits[0].Subtype switch
        {
            "住宿" => @"(?:住宿费|住宿服务|客房费|酒店房费|房费)",
            "餐饮" => @"(?:餐饮|餐饮费|餐饮服务|餐费|用餐费)",
            "加油" => @"(?:\d{1,2}号)?(?:车用)?(?:汽油|柴油|燃油)",
            "停车" => @"(?:停车费|停车服务费?|车辆停放服务费?|车辆停放费|车辆停放|停放服务费?)",
            "道路通行" => @"(?:高速公路通行费|道路通行费|车辆通行费|通行费|过路费|过桥费)",
            "打车" => @"(?:客运服务费?|出租车(?:客运)?服务费?|网约车(?:客运)?服务费?)",
            "旅客运输（工具未细分）" => @"客运服务费?",
            "其他商品或服务" when Regex.IsMatch(group, "^(酒|酒类)$") => @"(?:白酒|啤酒|葡萄酒|黄酒|果酒|洋酒|酒)",
            "航空乘机" => @"(?:航空旅客运输(?:服务)?费?|航空客运(?:服务)?费?|机票|代订机票(?:产品|服务|费)?)",
            "铁路" => @"(?:铁路旅客运输(?:服务)?费?|铁路客运(?:服务)?费?)",
            "长途客运" => @"(?:长途客运(?:服务)?费?|公路班线客运(?:服务)?费?)",
            "市内公共交通" => @"(?:公交(?:客运|服务)?费?|地铁(?:客运|服务)?费?|轨道交通(?:服务)?费?)",
            "通讯" => @"(?:通信费|通讯费|电话费|话费|宽带费|互联网接入服务费|移动通信服务费|通信服务费)",
            "会议" => @"(?:会议服务|会议费|会务服务|会务费)",
            _ => null
        };
        if (supportedDescription != null && !Regex.IsMatch(detail, "^(?:" + supportedDescription + @")(?:\([^)]*\))?$"))
            throw new InvalidDataException("分类无法确定：项目完整名称未满足子类标准，不能只凭局部词语认定");
        return hits[0];
    }
}
