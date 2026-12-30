using RubbishCleaner.App.ViewModels;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.App.Tests;

/// <summary>
/// 启动项检测页「卸载此软件」的测试（v0.9.8）。
///
/// 用户反馈：扫描页看得到 360 安全卫士/360 壁纸，却没有卸载按钮；
/// 而「已安装软件」页又扫不到它们，导致自带卸载器无从调用。
/// 这里验证整条链路：解析目标 → 确认 → 结束进程/禁用任务 → 执行卸载 → 报告结果。
///
/// 所有环节都通过可注入委托替换，测试绝不结束真实进程、不启动真实卸载器、不做真实扫描。
/// </summary>
public class ScanPageUninstallTests
{
    private static SoftwareItemViewModel Item(string name, string path) => new(new SoftwareProfile
    {
        Key = path.ToLowerInvariant(),
        DisplayName = name,
        ExecutablePath = path,
    });

    private static InstalledApp App(string name) => new()
    {
        Id = "test:" + name,
        DisplayName = name,
        RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + name,
        UninstallCommand = @"C:\Fake\uninst.exe",
        InstallLocation = @"C:\Program Files\Test",
    };

    private static (MainViewModel Vm, List<string> Commands, List<string> Notifications) Create()
    {
        var commands = new List<string>();
        var notifications = new List<string>();
        var vm = new MainViewModel { RescanAfterUninstall = false };
        vm.ConfirmHandler = (_, _) => true;
        vm.NotifyHandler = (title, message) => notifications.Add(title + "|" + message);
        vm.InstalledAppsProvider = () => [App("360安全卫士")];
        vm.ResolveUninstallHandler = (_, apps) => new UninstallDiscovery(apps[0], null);
        vm.ExecuteUninstallHandler = command =>
        {
            commands.Add(command!);
            return new UninstallOutcome(true, true, 0, "卸载程序已正常结束", TimeSpan.Zero);
        };
        return (vm, commands, notifications);
    }

    [Fact]
    public async Task UninstallFromScan_PreparesBeforeExecuting_AndReportsPreparation()
    {
        var (vm, commands, notifications) = Create();
        var order = new List<string>();
        vm.PrepareUninstallHandler = _ =>
        {
            order.Add("prepare");
            return new UninstallPreparationResult(["360safe.exe"], ["\\360ScheduledTask"], []);
        };
        vm.ExecuteUninstallHandler = command =>
        {
            order.Add("execute");
            commands.Add(command!);
            return new UninstallOutcome(true, true, 0, "卸载程序已正常结束", TimeSpan.Zero);
        };

        await vm.UninstallFromScanAsync(Item("360安全卫士", @"C:\Program Files\360\360Safe\360Safe.exe"));

        Assert.Equal(["prepare", "execute"], order);
        Assert.Single(commands);
        Assert.Contains("C:\\Fake\\uninst.exe", commands[0]);
        Assert.Contains("已结束 1 个相关进程", vm.StatusText);
        Assert.Contains("已禁用 1 个计划任务", vm.StatusText);
        Assert.Contains(notifications, n => n.StartsWith("卸载程序已结束"));
    }

    [Fact]
    public async Task NoUninstallTarget_ReportsReason_AndExecutesNothing()
    {
        var (vm, commands, _) = Create();
        vm.ResolveUninstallHandler = (_, _) => new UninstallDiscovery(null, "程序目录里也没有找到卸载器");

        await vm.UninstallFromScanAsync(Item("某软件", @"C:\Unknown\app.exe"));

        Assert.Empty(commands);
        Assert.Contains("程序目录里也没有找到卸载器", vm.StatusText);
    }

    [Fact]
    public async Task CancelledConfirmation_ExecutesNothing()
    {
        var (vm, commands, _) = Create();
        vm.ConfirmHandler = (_, _) => false;

        await vm.UninstallFromScanAsync(Item("某软件", @"C:\Unknown\app.exe"));

        Assert.Empty(commands);
        Assert.Equal("已取消卸载", vm.StatusText);
    }

    [Fact]
    public async Task FailedUninstall_IsReported()
    {
        var (vm, _, notifications) = Create();
        vm.ExecuteUninstallHandler = _ => new UninstallOutcome(true, false, null, "卸载程序超时未结束", TimeSpan.Zero);

        await vm.UninstallFromScanAsync(Item("某软件", @"C:\Unknown\app.exe"));

        Assert.Contains("卸载未完成", vm.StatusText);
        Assert.Contains("卸载程序超时未结束", vm.StatusText);
        Assert.Contains(notifications, n => n.StartsWith("卸载未完成"));
    }

    [Fact]
    public async Task PreparationFailure_DoesNotBlockUninstall()
    {
        var (vm, commands, _) = Create();
        vm.PrepareUninstallHandler = _ => throw new InvalidOperationException("准备阶段炸了");

        await vm.UninstallFromScanAsync(Item("某软件", @"C:\Unknown\app.exe"));

        Assert.Single(commands);
        Assert.Contains("卸载程序已结束", vm.StatusText);
    }
}
