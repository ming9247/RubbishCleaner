## RubbishCleaner v0.9.7

这版不加检测能力，只把**反馈渠道**备好——仓库目前还是 0 issue / 0 PR，真有人反馈时别手忙脚乱。

### 程序内的反馈入口

设置页 →「关于软件」新增两个按钮（都只是外链，不弹窗、不收集任何信息）：

| 按钮 | 行为 |
|---|---|
| 反馈问题（GitHub Issue） | 用系统浏览器打开本项目的 Issues 页；旁边印出地址，打不开时可手动复制 |
| 打开项目主页 | 打开仓库主页 |

### 仓库侧：Issue / PR 模板

| 文件 | 作用 |
|---|---|
| `.github/ISSUE_TEMPLATE/bug_report.yml` | Bug 表单：版本号、Windows 版本与架构、是否提权、现象与期望、复现步骤、**判定依据 / 日志 / 导出 CSV**，并强制勾选"搜索过重复""无敏感信息" |
| `.github/ISSUE_TEMPLATE/feature_request.yml` | 功能建议：先讲场景与痛点、所属模块、可选方案、强制查重 |
| `.github/ISSUE_TEMPLATE/config.yml` | 关闭空白 issue，引导到 Discussions / 最新 Release / README |
| `.github/PULL_REQUEST_TEMPLATE.md` | PR 自查：构建 / 测试 / UiProbe / 安全约定（先备份、只进回收站、绝不静默删除）/ 特征库 `version` 加一 |

> Bug 模板把「判定依据 / 日志 / CSV」列为引导项——没有这些，误报类问题基本没法复现。

### 测试

App 新增 4 项（Issues URL、两个按钮的命令、打开失败不抛且给出可复制链接）；
UI 探针新增断言「关于软件里必须有反馈按钮且绑定了命令」。
总计 **715 passed / 0 failed**（Core 498 + App 217）。

### 产物

| 文件 | 说明 |
|---|---|
| `RubbishCleaner.exe` | 自包含单文件，**71,032,136 字节（67.7 MB）**，`ProductVersion 0.9.7+c845d77`，已带时间戳签名 |
| `signature-info.json` | 本次签名回读信息 |

`SHA256 = AC645704A98C8328FAA33D17C0593015378392515EEF610788FAD4325AA34796`

> 仍用自签名开发证书（指纹 `A50D82FF8CDA43F860D584BE555CACBBFDB2D5C6`），SmartScreen 会提示「未知发布者」。