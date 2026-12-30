using System;
using System.IO;
using System.Threading.Tasks;
using RubbishCleaner.App.Infrastructure;
using RubbishCleaner.App.ViewModels;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Trust;

namespace RubbishCleaner.App.Tests;

public class Tier2SettingsTrustTests
{
    private static AppSettings TempSettings()
        => new() { SettingsPathOverride = Path.Combine(Path.GetTempPath(), $"rc-tier2-settings-{Guid.NewGuid():N}.json") };

    [Fact]
    public async Task SettingsViewModel_EditSuccess_RaisesTrustTableChangedAndReloadsList()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rc-tier2-editor-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var userPath = Path.Combine(dir, "trust-table.json");
            var appPath = Path.Combine(dir, "app-trust.json");
            var editor = new TrustTableEditor(userPath, appPath);
            var vm = new SettingsViewModel(
                settings: TempSettings(),
                trustEditor: editor);

            TrustTable? changed = null;
            var raised = 0;
            vm.TrustTableChanged += (_, table) =>
            {
                raised++;
                changed = table;
            };

            vm.SelectedRuleType = TrustRuleTypeOption.From(TrustRuleType.Name);
            vm.RuleValueText = "hot-reload-demo";
            vm.RuleIsBlacklist = true;
            await vm.AddTrustRuleAsync();

            Assert.Equal(1, raised);
            Assert.NotNull(changed);
            Assert.Contains(userPath, changed!.Source);
            Assert.Contains(changed.Blacklist, r => r.Value == "hot-reload-demo");
            Assert.True(vm.UserTableExists);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void SettingsViewModel_ApplyUpdateSuccess_NotifiesImmediatelyAndAvoidsRestartCopy()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rc-tier2-update-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var userPath = Path.Combine(dir, "trust-table.json");
            File.WriteAllText(userPath, """{"version":9,"blacklist":[{"type":"Name","value":"online-rule"}]}""");
            var editor = new TrustTableEditor(userPath, Path.Combine(dir, "app.json"));
            var vm = new SettingsViewModel(settings: TempSettings(), trustEditor: editor);

            TrustTable? changed = null;
            vm.TrustTableChanged += (_, table) => changed = table;

            vm.ApplyUpdateSuccess(new UpdateResult
            {
                Success = true,
                Message = "ok",
                OldVersion = 3,
                NewVersion = 4,
            });

            Assert.Contains("v3 → v4", vm.UpdateStatusText);
            Assert.Contains("已立即生效", vm.UpdateStatusText);
            Assert.DoesNotContain("重启应用后生效", vm.UpdateStatusText);
            Assert.NotNull(changed);
            Assert.Contains(userPath, changed!.Source);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void MainViewModel_SubscribesToSettingsTrustTableChanged_AndNotifiesProperty()
    {
        var vm = new MainViewModel(TempSettings());
        var notified = false;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.TrustTableInfo))
            {
                notified = true;
            }
        };

        var eventField = typeof(SettingsViewModel).GetField(
            "TrustTableChanged",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(eventField);
        var handler = (EventHandler<TrustTable>)eventField!.GetValue(vm.Settings)!;
        handler.Invoke(vm.Settings, new TrustTable { Source = "updated-trust-source-v2" });

        Assert.True(notified);
        Assert.Equal("updated-trust-source-v2", vm.TrustTableInfo);
    }
}
