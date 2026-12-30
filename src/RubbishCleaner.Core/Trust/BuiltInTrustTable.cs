using RubbishCleaner.Core.Models;

namespace RubbishCleaner.Core.Trust;

/// <summary>
/// 编译进程序的内置确认表，作为最后兜底：即使外部 JSON 丢失也不会失去判定能力。
///
/// <b>签名者黑名单必须在这里也有一份</b>：把 exe 单独拷进虚拟机运行时没有
/// <c>Resources\trust-table.json</c>，只剩文件名模式时，快压这类"进程名正常、只能靠签名识别"
/// 的软件会被判成"未收录"，核心能力直接丢失（沙箱实测）。
///
/// 合规说明：黑名单只收录公开可查的 PUP/PUA 特征（签名主体、进程名模式、路径特征），
/// 不做主观定性，用户可在 %ProgramData%\RubbishCleaner\trust-table.json 中自行增删。
/// </summary>
public static class BuiltInTrustTable
{
    public static TrustTable Create() => new()
    {
        // 版本号不随内置内容调整而抬高：它只用于和远程表比较大小，
        // 抬高会让「内置表比用户层新」成为常态，干扰在线更新的版本判断。
        Version = 1,
        Updated = "2026-12-28",
        Source = "builtin",
        Whitelist =
        [
            new TrustRule(TrustRuleType.Signer, "Microsoft Corporation", "微软签名"),
            new TrustRule(TrustRuleType.Signer, "Microsoft Windows", "Windows 组件"),

            // 已知正规厂商。产品文档 §7.1.4 明确要求"知名厂商签名 → 直接标安全"。
            // Autodesk：AdskAccessService 等是无界面的自启动云服务，
            // 天然没有桌面/开始菜单入口，照启发式打分会稳定误报（实测 60 分"疑似"）。
            new TrustRule(TrustRuleType.Signer, "Autodesk", "Autodesk 正规厂商签名"),

            // Broadcom 收购 VMware 后，VMware Tools（vmtoolsd）改为 Broadcom Inc 签名。
            // 漏掉它会让每一台装了 VMware Tools 的虚拟机都稳定误报高风险（沙箱实测 85 分）。
            new TrustRule(TrustRuleType.Signer, "Broadcom Inc", "Broadcom（含 VMware Tools）正规厂商签名"),
            new TrustRule(TrustRuleType.Signer, "VMware, Inc.", "VMware 正规厂商签名"),

            new TrustRule(TrustRuleType.Path, @"%SystemRoot%\System32\", "系统目录"),
            new TrustRule(TrustRuleType.Path, @"%SystemRoot%\SysWOW64\", "系统目录（32 位）"),
            new TrustRule(TrustRuleType.Path, @"%SystemRoot%\explorer.exe", "资源管理器"),
            new TrustRule(TrustRuleType.Name, "ctfmon", "输入法框架"),
            new TrustRule(TrustRuleType.Name, "explorer", "资源管理器"),
            new TrustRule(TrustRuleType.Name, "SecurityHealthSystray", "Windows 安全中心"),
        ],
        Blacklist =
        [
            // 公开 PUP 的进程名特征
            new TrustRule(TrustRuleType.NamePattern, "*hao123*", "捆绑导航"),
            new TrustRule(TrustRuleType.NamePattern, "*2345*", "捆绑推广"),
            new TrustRule(TrustRuleType.NamePattern, "*sogou*push*", "推送组件"),
            new TrustRule(TrustRuleType.NamePattern, "*.流氓*", "名称含明显恶意字样"),
            new TrustRule(TrustRuleType.NamePattern, "svch0st*", "伪装系统进程"),
            new TrustRule(TrustRuleType.NamePattern, "scvhost*", "伪装系统进程"),
            new TrustRule(TrustRuleType.NamePattern, "lsasss*", "伪装系统进程"),

            // 签名者特征。与 Resources\trust-table.json 保持同一份名单，
            // 保证"只拷一个 exe"的单文件分发场景下黑名单不缩水。
            new TrustRule(TrustRuleType.Signer, "上海广乐网络科技有限公司", "快压 KuaiZip，捆绑安装并静默推装全家桶"),
            new TrustRule(TrustRuleType.Signer, "上海展盟网络科技有限公司", "7654 浏览器、小黑记事本，捆绑安装并劫持主页"),
            new TrustRule(TrustRuleType.Signer, "Shanghai Oriental Webcasting Co. Ltd.", "东方输入法、头条视频，捆绑安装并弹窗推广"),
            new TrustRule(TrustRuleType.Signer, "Shanghai 2345 Mobile Technology Co., Ltd.", "2345 浏览器、2345 看图王，捆绑安装与主页篡改"),
            new TrustRule(TrustRuleType.Signer, "Chongqing Zhongcheng Network Technology Co. Ltd.", "重橙「国内版 Flash」，冒充 Adobe 并常驻弹广告"),
            new TrustRule(TrustRuleType.Signer, "Shenzhen Chongcheng Yuanshun Technology Co. Ltd", "起点小说推广客户端，捆绑安装与弹窗推广"),
            new TrustRule(TrustRuleType.Signer, "Shenzhen Drive The Life Technology Co.,Ltd.", "驱动人生，捆绑安装、驱动推广弹窗"),
            new TrustRule(TrustRuleType.Signer, "Qingdao Ruanmei Network Technology Co.,Ltd.", "软媒魔方，捆绑安装、弹窗推广、篡改主页"),
            new TrustRule(TrustRuleType.Signer, "Chengdu Aishang Office Technology Co., Ltd.", "迅读 PDF 大师，捆绑安装并常驻广告组件"),
            new TrustRule(TrustRuleType.Signer, "Anhui Shabake Network Technology Co., Ltd.", "沙巴克系 P2P 下载器与广告推广组件"),
            new TrustRule(TrustRuleType.Signer, "Guangdong Fengqi Technology Co., Ltd.", "风启推广组件，捆绑安装与静默推广"),
            new TrustRule(TrustRuleType.Signer, "Tuling Times Information Technology (Beijing) Co., Ltd.", "图灵时代推广组件，静默安装"),
            new TrustRule(TrustRuleType.Signer, "合肥听风雨网络科技有限公司", "听风雨推广组件，随风行系软件捆绑安装"),
            new TrustRule(TrustRuleType.Signer, "Hefei Yunbiao Information Technology Co., Ltd.", "云表，捆绑安装与推广弹窗"),
            new TrustRule(TrustRuleType.Signer, "风尚云起文化传媒（北京）有限公司", "6789 游戏盒子、6789 压缩，捆绑安装与推广弹窗"),
            new TrustRule(TrustRuleType.Signer, "Beijing Funshion Online Technologies Ltd.", "风行视频加速器，捆绑安装并常驻推广"),
            new TrustRule(TrustRuleType.Signer, "暴风集团股份有限公司", "暴风影音，捆绑安装、弹窗广告，公司破产后仍残留升级服务"),
            new TrustRule(TrustRuleType.Signer, "Guangxi Yunao Network Technology Co., Ltd.", "WindSoul 推广组件，静默安装"),
            new TrustRule(TrustRuleType.Signer, "Shanghai Shaji Network Technology Co., Ltd", "永楚推广组件，捆绑安装"),
        ],
    };
}
