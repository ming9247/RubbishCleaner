using System.Xml.Linq;
using RubbishCleaner.Common.Win32;
using RubbishCleaner.Core.Detection;
using RubbishCleaner.Core.DiskCleanup.Backup;

namespace RubbishCleaner.Core.DiskCleanup.Tasks;

public sealed record TaskInspection(
    string TaskPathName,
    bool IsRegistered,
    bool IsEnabled,
    string TriggersSummary,
    string Command,
    string RawXml);

public sealed record TaskOperationResult(
    string TaskPathName,
    bool Success,
    string Message,
    string? BackupPath = null,
    bool Changed = false)
{
    public DiskCleanupItemResult ToItemResult(string itemId) =>
        new(itemId, Success, 0, 0, Success ? 0 : 1, Message, BackupPath);
}

/// <summary>
/// 计划任务可逆治理（D8）：
/// 先备份原 XML + 状态 JSON 并回读校验，再 schtasks /Change /DISABLE，最后复核 &lt;Enabled&gt;=false。
/// 永不删除任务定义；恢复优先 /ENABLE，仅显式允许时才 /Create /F 重建。
/// </summary>
public sealed class UpdaterTaskManager
{
    private readonly IProcessRunner _runner;
    private readonly Func<bool> _isElevated;
    private readonly Func<string, bool?> _isRegistered;
    private readonly string _windowsDir;
    private readonly TaskStateBackupStore _backupStore;
    private readonly Func<string, string?> _fileReader;

    public UpdaterTaskManager(
        IProcessRunner? runner = null,
        Func<bool>? isElevated = null,
        Func<string, bool?>? isRegistered = null,
        string? windowsDirectory = null,
        TaskStateBackupStore? backupStore = null,
        Func<string, string?>? fileReader = null)
    {
        _runner = runner ?? new ProcessRunner();
        _isElevated = isElevated ?? (() => PrivilegeHelper.IsElevated);
        _isRegistered = isRegistered ?? ScheduledTaskRegistration.IsRegistered;
        _windowsDir = windowsDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        _backupStore = backupStore ?? new TaskStateBackupStore();
        _fileReader = fileReader ?? (path =>
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; }
            catch { return null; }
        });
    }

    public TaskStateBackupStore BackupStore => _backupStore;

    public TaskInspection? Inspect(UpdaterTaskRule rule, CancellationToken ct = default)
        => InspectByName(rule.TaskPathName, ct);

    public TaskInspection? InspectByName(string taskPathName, CancellationToken ct = default)
    {
        var registered = _isRegistered(taskPathName);
        if (registered == false)
        {
            return null;
        }

        // 非管理员可能读不到 TaskCache 注册表（registered == null），文件存在即可认为已注册
        var xml = ReadTaskXml(taskPathName, ct);
        if (xml is null)
        {
            return null;
        }

        var parsed = TryParseXml(xml);
        if (parsed is null)
        {
            return null;
        }

        return new TaskInspection(taskPathName, true, parsed.Value.Enabled, parsed.Value.Triggers, parsed.Value.Command, xml);
    }

    public async Task<TaskOperationResult> DisableTaskAsync(UpdaterTaskRule rule, CancellationToken ct = default)
    {
        return await Task.Run(() => DisableTask(rule, ct), ct).ConfigureAwait(false);
    }

    public TaskOperationResult DisableTask(UpdaterTaskRule rule, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (!_isElevated())
        {
            return new TaskOperationResult(rule.TaskPathName, false, "需要管理员权限才能禁用计划任务，请使用「重启并提权」后再试");
        }

        var inspection = Inspect(rule, ct);
        if (inspection is null || !inspection.IsRegistered)
        {
            return new TaskOperationResult(rule.TaskPathName, false, $"计划任务未注册或无法读取：{rule.TaskPathName}");
        }

        if (!inspection.IsEnabled)
        {
            return new TaskOperationResult(rule.TaskPathName, true, $"{rule.FriendlyName} 当前已处于禁用状态，无需重复操作", Changed: false);
        }

        string backupJsonPath;
        try
        {
            backupJsonPath = _backupStore.Save(rule.TaskPathName, rule.RuleId, rule.FriendlyName, inspection.IsEnabled, inspection.RawXml);
        }
        catch (Exception ex)
        {
            return new TaskOperationResult(rule.TaskPathName, false, $"备份写入失败，为安全起见已中止，未禁用任何任务：{ex.Message}");
        }

        ct.ThrowIfCancellationRequested();
        var run = _runner.Run("schtasks.exe", ["/Change", "/TN", rule.TaskPathName, "/DISABLE"], TimeSpan.FromSeconds(15), ct);
        if (!run.Success)
        {
            var reason = run.TimedOut ? "执行超时" : $"退出码 {run.ExitCode}：{Clean(run.StandardError) ?? Clean(run.StandardOutput) ?? "未知错误"}";
            return new TaskOperationResult(rule.TaskPathName, false, $"禁用计划任务失败（{reason}）。任务原状态备份已保留在 {backupJsonPath}", backupJsonPath);
        }

        var verifyXml = ReadTaskXml(rule.TaskPathName, ct);
        var verified = verifyXml is null ? null : TryParseXml(verifyXml);
        if (verified is null || verified.Value.Enabled)
        {
            return new TaskOperationResult(rule.TaskPathName, false, "禁用命令已返回成功，但复核发现任务仍处于启用状态，未判定为成功", backupJsonPath);
        }

        return new TaskOperationResult(rule.TaskPathName, true, $"已禁用「{rule.FriendlyName}」，可随时在「备份历史」页恢复", backupJsonPath, Changed: true);
    }

    public async Task<TaskOperationResult> RestoreTaskAsync(string backupJsonPath, bool allowRecreate = false, CancellationToken ct = default)
        => await Task.Run(() => RestoreTask(backupJsonPath, allowRecreate, ct), ct).ConfigureAwait(false);

    public TaskOperationResult RestoreTask(string backupJsonPath, bool allowRecreate = false, CancellationToken ct = default)
    {
        if (!_isElevated())
        {
            return new TaskOperationResult("", false, "需要管理员权限才能恢复计划任务，请以管理员身份运行本工具");
        }

        var backup = _backupStore.Load(backupJsonPath);
        if (backup is null)
        {
            return new TaskOperationResult("", false, $"任务备份文件缺失、损坏或配套 XML 为空：{backupJsonPath}");
        }

        var xmlPath = backup.XmlFilePath(backupJsonPath);
        var currentXml = ReadTaskXml(backup.TaskPathName, ct);
        var registeredNow = currentXml is not null && _isRegistered(backup.TaskPathName) != false;

        if (!registeredNow)
        {
            if (!allowRecreate)
            {
                return new TaskOperationResult(backup.TaskPathName, false,
                    "该计划任务当前不存在或已被移除。为防止覆盖软件自身改动，默认不自动重建；如确认要用备份 XML 重新创建任务，请勾选允许重建后重试。");
            }

            var create = _runner.Run("schtasks.exe", ["/Create", "/TN", backup.TaskPathName, "/XML", xmlPath, "/F"], TimeSpan.FromSeconds(20), ct);
            if (!create.Success)
            {
                return new TaskOperationResult(backup.TaskPathName, false,
                    $"根据备份重建计划任务失败（退出码 {create.ExitCode}）：{Clean(create.StandardError) ?? Clean(create.StandardOutput)}");
            }
        }

        if (!backup.WasEnabled)
        {
            return new TaskOperationResult(backup.TaskPathName, true, $"已恢复任务定义（备份时即为禁用状态）：{backup.TaskPathName}");
        }

        var enable = _runner.Run("schtasks.exe", ["/Change", "/TN", backup.TaskPathName, "/ENABLE"], TimeSpan.FromSeconds(15), ct);
        if (!enable.Success)
        {
            return new TaskOperationResult(backup.TaskPathName, false,
                $"启用计划任务失败（退出码 {enable.ExitCode}）：{Clean(enable.StandardError) ?? Clean(enable.StandardOutput)}");
        }

        var verifyXml = ReadTaskXml(backup.TaskPathName, ct);
        var verified = verifyXml is null ? null : TryParseXml(verifyXml);
        if (verified is null || !verified.Value.Enabled)
        {
            return new TaskOperationResult(backup.TaskPathName, false, "启用命令已返回，但复核任务仍为禁用状态", backupJsonPath);
        }

        return new TaskOperationResult(backup.TaskPathName, true, $"已恢复并启用计划任务「{backup.FriendlyName}」", backupJsonPath);
    }

    private string? ReadTaskXml(string taskPathName, CancellationToken ct)
    {
        var relative = taskPathName.TrimStart('\\');
        var filePath = Path.Combine(_windowsDir, "System32", "Tasks", relative.Replace('/', '\\'));
        var fromFile = _fileReader(filePath);
        if (!string.IsNullOrWhiteSpace(fromFile) && fromFile.Contains("<Task", StringComparison.OrdinalIgnoreCase))
        {
            return fromFile;
        }

        var run = _runner.Run("schtasks.exe", ["/Query", "/TN", taskPathName, "/XML"], TimeSpan.FromSeconds(10), ct);
        if (run.Success && !string.IsNullOrWhiteSpace(run.StandardOutput) && run.StandardOutput.Contains("<Task", StringComparison.OrdinalIgnoreCase))
        {
            return run.StandardOutput;
        }

        return null;
    }

    internal static (bool Enabled, string Triggers, string Command)? TryParseXml(string rawXml)
    {
        try
        {
            var doc = XDocument.Parse(rawXml.Trim().TrimStart('﻿'));
            if (doc.Root is null) return null;

            var settings = doc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "Settings");
            var enabledElement = settings?.Elements().FirstOrDefault(e => e.Name.LocalName == "Enabled");
            var enabled = enabledElement is null
                || !enabledElement.Value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase);

            string triggers = "无触发器（手动/事件）";
            var repetitionInterval = doc.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "Repetition")?
                .Elements().FirstOrDefault(e => e.Name.LocalName == "Interval")?.Value;
            var firstTrigger = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.EndsWith("Trigger", StringComparison.Ordinal) && e.Name.LocalName != "Repetition");
            var startBoundary = firstTrigger?.Elements().FirstOrDefault(e => e.Name.LocalName == "StartBoundary")?.Value;
            var repeatText = FormatInterval(repetitionInterval);
            if (!string.IsNullOrWhiteSpace(startBoundary) && DateTimeOffset.TryParse(startBoundary, out var sb))
            {
                triggers = $"从 {sb.ToLocalTime():yyyy-MM-dd HH:mm} 起，{repeatText ?? "按触发器计划运行"}";
            }
            else
            {
                triggers = repeatText ?? "按系统触发器计划运行";
            }

            var commandEl = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Command")?.Value ?? "";
            var argsEl = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Arguments")?.Value ?? "";
            var command = string.IsNullOrWhiteSpace(argsEl) ? commandEl : $"{commandEl} {argsEl}".Trim();

            return (enabled, triggers, command);
        }
        catch
        {
            return null;
        }
    }

    private static string? FormatInterval(string? pt)
    {
        if (string.IsNullOrWhiteSpace(pt)) return null;
        var span = System.Xml.XmlConvert.ToTimeSpan(pt.Trim());
        if (span.TotalMinutes < 60)
        {
            return $"每 {(int)span.TotalMinutes} 分钟";
        }
        if (span.TotalHours < 24)
        {
            return span.TotalMinutes % 60 == 0 ? $"每 {(int)span.TotalHours} 小时" : $"每 {(int)span.TotalHours} 小时 {(int)(span.TotalMinutes % 60)} 分钟";
        }
        return $"每 {(int)span.TotalDays} 天";
    }

    private static string? Clean(string? s)
        => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
