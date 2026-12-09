# 两个财务税费工具实施计划

目标：四卡片工作台、独立劳务税费测算和安徽水利测算/台账、各自政策说明与政府下载链接。用户已批准，直接在当前工作区实施，保留其他在途修改，不发布线上版本。

1. 新建tests/FinanceTaxChecks无第三方依赖控制台，引用Core。先验证新API缺失的红灯，再覆盖VAT起征点、各个税档、预缴抵扣、反算回代、附加免征线、水利0.9/1跨年、月季门槛、独立基数及非法输入。
2. Core/FinanceTaxCalculators.cs拆分金额工具、劳务输入输出与分段反算、水利输入输出。所有税额decimal按分，反算调用同一正算，分段避免VAT/附加门槛跳变。
3. Desktop新增TaxCalculatorViewModels.cs、WaterLedgerStore.cs、TaxPolicyCatalog.cs。字符串金额输入保留空值和错误，不把格式错误当0；台账JSON原子保存，损坏文件不覆盖，历史参数快照不重算。
4. 复用DesignTokens建立TaxTools.xaml局部共享样式；新增LaborTaxWindow、WaterFundWindow和TaxPolicyWindow。四个水利页签、政策独立可滚动弹窗、官方链接错误反馈、复制结果。登录会话登记和返回同现有窗口。
5. 修改FinanceAccessWindow为2×2卡片及两新单例入口。真实WPF检查名称/入口/单例/校验/参数联动/台账恢复/政策链接来源，默认和最小窗口截图；跑完整--self-test --capture和Core检查。
6. 原始结果存artifacts/finance-tax-tools-20261209/，检查截图和diff，更新docs/validation.md和根状态，明确未发布及政策/实际申报边界。
