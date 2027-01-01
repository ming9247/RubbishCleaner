using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RubbishCleaner.Core.BackupHistory;

/// <summary>
/// 备份历史的扫描与回滚（v0.6）。
///
/// <para><b>数据来源只有一个</b>：备份目录里的 .reg 文件（v0.4.1 起由
/// <c>RegistryKeyBackupWriter</c> 写出，文件名 <c>orphan-{键名}-{yyyyMMddHHmmss}.reg</c>、
/// UTF-16LE+BOM、段头是物理路径）。刻意不建索引数据库——备份目录本身已是事实的
/// 单一来源，再建索引迟早失同步。</para>
///
/// <para><b>回滚的三层防线</b>（契约注释里的承诺，一条都不能少）：</para>
/// <list type="number">
/// <item><b>前置检查</b>：目标键当前已存在 → 拒绝。备份是「删除前的原样」，
/// 但从备份到回滚之间，用户或系统可能新建了同名键——直接 import 会把它覆盖掉；</item>
/// <item><b>执行</b>：<c>reg import</c>——与用户双击 .reg 完全同路径。
/// 不用 RegistryKey API 自己写回：那等于第二套写注册表的实现，编码/子键/值类型
/// 每一处都要重新踩 v0.4.1 已经踩过的坑（UTF-16LE、WOW6432Node、递归子键）；</item>
/// <item><b>复核</b>：import 后键必须真的回来。这与 v0.4「删除后复核键确实不存在」
/// 是同一约定——写操作不以退出码为准，以注册表实际状态为准。</item>
/// </list>
/// </summary>
public sealed class BackupHistoryStore : IBackupHistoryStore
{
    /// <summary>备份文件名的时间戳格式（RegistryKeyBackupWriter 写出的形态）。</summary>
    private const string TimestampFormat = "yyyyMMddHHmmss";

    /// <summary>reg.exe 单次调用的超时。import 是本地文件解析，正常毫秒级。</summary>
    private const int ImportTimeoutMs = 20000;

    /// <summary>.reg 段头行（物理路径）。用中括号锚定，避免匹配到注释或值行。</summary>
    private static readonly Regex SectionHeaderPattern = new(
        @"^\s*\[(.+?)\]\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    /// <summary>DisplayName 值行。v0.4 写出的形态：\`"DisplayName"="值"\`。</summary>
    private static readonly Regex DisplayNamePattern = new(
        @"^""DisplayName""=""(.*)""\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    /// <summary>孤儿条目键名 → .reg 文件名前缀（RegistryKeyBackupWriter 的命名规则）。</summary>
    private const string FileNamePrefix = "orphan-";

    private readonly string _directory;
    private readonly Func<string, bool> _fileExists;
    private readonly Func<string, RegImportRunResult> _importRunner;
    private readonly Func<string, (RegistryView View, string SubKeyPath)?> _keyPathMapper;
    /// <summary>回滚<b>前</b>的目标键存在性检查（防线：键已存在则拒绝，防覆盖新键）。
    /// 参数是 .reg 段头原文（hive 信息在其中）。</summary>
    private readonly Func<string, RegistryView, string, bool> _preRollbackKeyExists;

    /// <summary>回滚<b>后</b>的复核（防线：键必须真的回来，不以退出码为准）。
    /// 两个必须是独立依赖——同一个委托在语义上自相矛盾（先要求不存在、再要求存在），
    /// 测试也无法同时构造两条防线。v0.6 开发中实测踩过（第一版两者共用一个委托，
    /// SuccessPath 与 TargetKeyExists 两条测试互斥失败）。</summary>
    private readonly Func<string, RegistryView, string, bool> _postImportKeyExists;

    /// <summary>生产构造：真实目录、真实 reg.exe、真实注册表。</summary>
    public BackupHistoryStore()
        : this(null, null, null)
    {
    }

    public BackupHistoryStore(string? directory, string? taskBackupDirectory = null, DiskCleanup.Tasks.UpdaterTaskManager? taskManager = null)
        : this(
            directory ?? OrphanDefaultBackupDirectory(),
            fileExists: null,
            importRunner: null,
            keyPathMapper: null,
            preRollbackKeyExists: null,
            postImportKeyExists: null)
    {
        _taskBackupDirectory = taskBackupDirectory ?? (directory is null ? DiskCleanup.Backup.TaskStateBackupStore.DefaultDirectory() : null);
        _taskManager = taskManager;
    }

    private readonly string? _taskBackupDirectory;
    private DiskCleanup.Tasks.UpdaterTaskManager? _taskManager;

    private DiskCleanup.Tasks.UpdaterTaskManager TaskManager => _taskManager ??= new DiskCleanup.Tasks.UpdaterTaskManager();

    /// <summary>测试构造：全部依赖可注入，绝不真 import。
    /// 「回滚前检查」与「回滚后复核」是两个独立依赖（语义见字段注释）；
    /// 两者第一个参数都是 .reg 段头原文（hive 从这里解析，见 DefaultKeyExists 的真机教训）。</summary>
    public BackupHistoryStore(
        string directory,
        Func<string, bool>? fileExists,
        Func<string, int>? importRunner,
        Func<string, (RegistryView View, string SubKeyPath)?>? keyPathMapper,
        Func<string, RegistryView, string, bool>? preRollbackKeyExists,
        Func<string, RegistryView, string, bool>? postImportKeyExists)
        : this(directory, fileExists, importRunner, keyPathMapper, preRollbackKeyExists, postImportKeyExists, richImportRunner: null)
    {
    }

    internal BackupHistoryStore(
        string directory,
        Func<string, bool>? fileExists,
        Func<string, int>? importRunner,
        Func<string, (RegistryView View, string SubKeyPath)?>? keyPathMapper,
        Func<string, RegistryView, string, bool>? preRollbackKeyExists,
        Func<string, RegistryView, string, bool>? postImportKeyExists,
        Func<string, RegImportRunResult>? richImportRunner)
    {
        _directory = directory;
        _fileExists = fileExists ?? File.Exists;
        _importRunner = richImportRunner
            ?? (importRunner is not null
                ? path =>
                {
                    var code = importRunner(path);
                    return new RegImportRunResult(code, false, null);
                }
                : RunRegImport);
        _keyPathMapper = keyPathMapper ?? MapPhysicalKeyPath;
        _preRollbackKeyExists = preRollbackKeyExists ?? DefaultKeyExists;
        _postImportKeyExists = postImportKeyExists ?? DefaultKeyExists;
    }

    /// <summary>
    /// 默认的键存在性检查。<b>hive 必须来自段头原文</b>——
    /// 真机教训（v0.6 回滚验证暴露）：v0.6 第一版只开 <c>LocalMachine</c> 基键，
    /// HKCU 的备份复核永远失败、重复回滚防线永远失效。
    /// </summary>
    private static bool DefaultKeyExists(string regSectionPath, RegistryView view, string subKeyPath)
    {
        try
        {
            var hive = ParseHive(regSectionPath);
            if (hive is null)
            {
                return false;
            }

            using var baseKey = RegistryKey.OpenBaseKey(hive.Value, view);
            return baseKey.OpenSubKey(subKeyPath) is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>从 .reg 段头前缀解析 hive；不支持的形式返回 null（与 MapPhysicalKeyPath 同口径）。</summary>
    private static RegistryHive? ParseHive(string regSectionPath)
    {
        if (string.IsNullOrWhiteSpace(regSectionPath))
        {
            return null;
        }

        if (regSectionPath.StartsWith(@"HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase))
        {
            return RegistryHive.LocalMachine;
        }

        if (regSectionPath.StartsWith(@"HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase))
        {
            return RegistryHive.CurrentUser;
        }

        return null;
    }

    /// <summary>生产默认目录与 OrphanCleaner 同源（复用，不复制逻辑）。</summary>
    internal static string OrphanDefaultBackupDirectory()
        => RegistryCleanup.OrphanCleaner.DefaultBackupDirectory;

    /// <inheritdoc />
    public Task<BackupHistoryResult> ListAsync(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() => List(progress, cancellationToken), cancellationToken);

    private BackupHistoryResult List(IProgress<string>? progress, CancellationToken ct)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        progress?.Report("正在读取备份目录…");

        bool hasRegDir = Directory.Exists(_directory);
        bool hasTaskDir = _taskBackupDirectory is not null && Directory.Exists(_taskBackupDirectory);
        if (!hasRegDir && !hasTaskDir)
        {
            return new BackupHistoryResult
            {
                Entries = [],
                Directory = _directory,
                DegradedReason = $"备份目录不存在：{_directory}",
                Duration = watch.Elapsed,
            };
        }

        var entries = new List<BackupHistoryEntry>();
        var unreadable = 0;

        foreach (var file in hasRegDir ? Directory.EnumerateFiles(_directory, "*" + ".reg") : [])
        {
            ct.ThrowIfCancellationRequested();

            var entry = Parse(file);
            if (entry is null)
            {
                // 非 orphan- 前缀或段头解析不出来的文件：不计入也不吞掉，降级说明里给数
                unreadable++;
                continue;
            }

            entries.Add(entry);
        }

        if (_taskBackupDirectory is not null && Directory.Exists(_taskBackupDirectory))
        {
            var store = new DiskCleanup.Backup.TaskStateBackupStore();
            foreach (var jsonFile in store.EnumerateBackupJsonFiles(_taskBackupDirectory))
            {
                ct.ThrowIfCancellationRequested();
                var backup = store.Load(jsonFile);
                if (backup is null)
                {
                    unreadable++;
                    continue;
                }
                entries.Add(new BackupHistoryEntry
                {
                    Kind = BackupHistoryKind.ScheduledTaskState,
                    FilePath = jsonFile,
                    FileName = Path.GetFileName(jsonFile),
                    KeyPath = backup.TaskPathName,
                    DisplayName = $"[计划任务] {backup.FriendlyName}",
                    BackedUpAt = backup.DisabledAtUtc.ToLocalTime(),
                    FileSizeBytes = new FileInfo(jsonFile).Length,
                    CompanionXmlPath = backup.XmlFilePath(jsonFile),
                    RollbackBlockReason = store.IsBackupFileValid(jsonFile) ? null : "备份 JSON 或配套 XML 不完整",
                });
            }
        }

        progress?.Report($"读取到 {entries.Count} 个备份");

        var degradedParts = new List<string>();
        if (unreadable > 0) degradedParts.Add($"{unreadable} 个文件无法识别（已跳过）");
        if (!hasRegDir) degradedParts.Add($"注册表备份目录不存在：{_directory}");

        return new BackupHistoryResult
        {
            Entries = entries.OrderByDescending(e => e.BackedUpAt).ToList(),
            Directory = _directory,
            DegradedReason = degradedParts.Count > 0 ? string.Join("；", degradedParts) : null,
            Duration = watch.Elapsed,
        };
    }

    /// <summary>解析一个 .reg 备份文件；不符合孤儿备份形态返回 null。</summary>
    private BackupHistoryEntry? Parse(string filePath)
    {
        try
        {
            var fileName = Path.GetFileName(filePath);
            if (!fileName.StartsWith(FileNamePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // 编码必须是 UTF-16LE（RegistryKeyBackupWriter 的既有行为）；
            // 用 ReadAllText 让 .NET 按 BOM 自动判，读坏了内容会是乱码、段头匹配不上，自然降级
            var text = File.ReadAllText(filePath, Encoding.Unicode);
            var header = SectionHeaderPattern.Match(text);
            if (!header.Success)
            {
                return null;
            }

            var keyPath = header.Groups[1].Value.Trim();

            var display = DisplayNamePattern.Match(text);
            var displayName = display.Success ? display.Groups[1].Value : null;

            return new BackupHistoryEntry
            {
                FilePath = filePath,
                FileName = fileName,
                KeyPath = keyPath,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName,
                BackedUpAt = ParseTimestampFromFileName(fileName) ?? File.GetLastWriteTime(filePath),
                FileSizeBytes = new FileInfo(filePath).Length,
                RollbackBlockReason = ComputeRollbackBlockReason(filePath, keyPath,
                    (path, view, sub) => _preRollbackKeyExists(path, view, sub)),
            };
        }
        catch (Exception ex)
        {
            Common.Logging.Log.Warn($"备份文件解析失败：{filePath}（{ex.Message}）");
            return null;
        }
    }

    /// <summary>从文件名取时间戳；解析不出返回 null（调用方回退到文件修改时间）。</summary>
    private static DateTimeOffset? ParseTimestampFromFileName(string fileName)
    {
        // orphan-{键名}-{yyyyMMddHHmmss}.reg —— 键名本身可能含连字符，
        // 所以从右边找 14 位纯数字段，而不是按连字符切
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var parts = stem.Split('-');
        for (var i = parts.Length - 1; i >= 0; i--)
        {
            var part = parts[i];
            if (part.Length != 14 || !part.All(char.IsDigit))
            {
                continue;
            }

            if (DateTimeOffset.TryParseExact(
                    part, TimestampFormat, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeLocal,
                    out var value))
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>回滚前检查：文件还在吗？目标键是不是已经被谁建回来了？</summary>
    private string? ComputeRollbackBlockReason(
        string filePath, string keyPath, Func<string, RegistryView, string, bool> keyExists)
    {
        if (!_fileExists(filePath))
        {
            return "备份文件已不存在";
        }

        var mapped = _keyPathMapper(keyPath);
        if (mapped is null)
        {
            return "无法从段头解析出注册表位置";
        }

        if (keyExists(keyPath, mapped.Value.View, mapped.Value.SubKeyPath))
        {
            // 这正是回滚最危险的场景：删掉之后的原键位被新建过。
            // 此时 import 会覆盖新内容，必须交给人核对。
            return "目标键当前已存在（可能是被重新创建的），自动回滚会覆盖它";
        }

        return null;
    }

    /// <inheritdoc />
    public Task<BackupRollbackResult> RollbackAsync(
        BackupHistoryEntry entry,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() => Rollback(entry, progress, cancellationToken), cancellationToken);

    private BackupRollbackResult Rollback(BackupHistoryEntry entry, IProgress<string>? progress, CancellationToken ct)
    {
        if (entry.Kind == BackupHistoryKind.ScheduledTaskState)
        {
            progress?.Report($"正在恢复计划任务 {entry.KeyPath}…");
            var res = TaskManager.RestoreTask(entry.FilePath, allowRecreate: false, ct);
            Common.Logging.Log.Info($"计划任务恢复备份 {entry.FileName}：{(res.Success ? "成功" : "失败")} - {res.Message}");
            return new BackupRollbackResult
            {
                Entry = entry,
                Success = res.Success,
                Message = res.Message,
                LogHint = entry.FileName,
            };
        }

        progress?.Report($"正在回滚 {entry.FileName}…");

        // 防线 1：回滚前的状态必须重新检查——List 到 Rollback 之间状态可能变化
        if (!_fileExists(entry.FilePath))
        {
            return new BackupRollbackResult
            {
                Entry = entry, Success = false, Message = "备份文件已不存在，无法回滚",
            };
        }

        var mapped = _keyPathMapper(entry.KeyPath);
        if (mapped is null)
        {
            return new BackupRollbackResult
            {
                Entry = entry, Success = false, Message = $"无法从段头解析注册表位置：{entry.KeyPath}",
            };
        }

        if (_preRollbackKeyExists(entry.KeyPath, mapped.Value.View, mapped.Value.SubKeyPath))
        {
            return new BackupRollbackResult
            {
                Entry = entry,
                Success = false,
                Message = $"目标键已存在（{entry.KeyPath}），为避免覆盖未执行回滚；请人工核对该键内容",
            };
        }

        // 防线 2：reg import——与用户双击 .reg 完全同路径
        progress?.Report("正在导入注册表…");
        var run = _importRunner(entry.FilePath);
        if (run.TimedOut)
        {
            return new BackupRollbackResult
            {
                Entry = entry,
                Success = false,
                Message = $"reg import 超时（{ImportTimeoutMs / 1000} 秒未完成），已终止导入进程，注册表可能处于部分导入状态，请检查后再试"
                          + AppendDetail(run.Detail),
                LogHint = entry.FileName,
            };
        }

        if (run.ExitCode != 0)
        {
            var message = run.ExitCode is -1 or -3 && !string.IsNullOrWhiteSpace(run.Detail)
                ? $"无法启动 reg import：{run.Detail}"
                : $"reg import 失败（退出码 {run.ExitCode}）{AppendDetail(run.Detail)}";
            return new BackupRollbackResult
            {
                Entry = entry,
                Success = false,
                Message = message,
                LogHint = entry.FileName,
            };
        }

        ct.ThrowIfCancellationRequested();

        // 防线 3：复核键确实回来了
        if (!_postImportKeyExists(entry.KeyPath, mapped.Value.View, mapped.Value.SubKeyPath))
        {
            return new BackupRollbackResult
            {
                Entry = entry,
                Success = false,
                Message = $"reg import 退出码为 0，但复核发现键仍未恢复（{entry.KeyPath}）",
                LogHint = entry.FileName,
            };
        }

        progress?.Report("回滚完成");
        return new BackupRollbackResult
        {
            Entry = entry,
            Success = true,
            Message = $"已把 {entry.KeyPath} 原样写回（备份：{entry.FileName}）",
            LogHint = entry.FileName,
        };
    }

    internal sealed record RegImportRunResult(int ExitCode, bool TimedOut, string? Detail);

    private static string AppendDetail(string? detail)
        => string.IsNullOrWhiteSpace(detail) ? string.Empty : $"：{detail.Trim()}";

    private static RegImportRunResult RunRegImport(string filePath)
    {
        var psi = new ProcessStartInfo("reg.exe", $"import \"{filePath}\"");
        return RunProcessWithTimeoutAsync(psi, ImportTimeoutMs).GetAwaiter().GetResult();
    }

    /// <summary>
    /// 执行导入子进程：立即异步读 stdout/stderr（避免管道填满死锁），等待上限 <paramref name="timeoutMs"/>；
    /// 超时强杀整个进程树并做有上限退出确认，非零退出回传 stderr/stdout 尾部详情。
    /// </summary>
    internal static async Task<RegImportRunResult> RunProcessWithTimeoutAsync(ProcessStartInfo startInfo, int timeoutMs)
    {
        startInfo.UseShellExecute = false;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.CreateNoWindow = true;

        Process? process;
        try
        {
            process = Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            Common.Logging.Log.Warn($"启动导入进程失败：{ex}");
            return new RegImportRunResult(-3, false, ex.Message);
        }

        if (process is null)
        {
            return new RegImportRunResult(-1, false, "系统未能创建导入进程");
        }

        using (process)
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            var exitTask = process.WaitForExitAsync();

            var first = await Task.WhenAny(exitTask, Task.Delay(timeoutMs)).ConfigureAwait(false);
            if (first != exitTask)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (Exception ex)
                {
                    Common.Logging.Log.Warn($"终止超时的导入进程失败：{ex.Message}");
                }

                try
                {
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Common.Logging.Log.Warn($"等待超时导入进程退出未确认：{ex.Message}");
                }

                var timeoutDetail = await ReadDetailAsync(stdoutTask, stderrTask).ConfigureAwait(false);
                var code = SafeExitCode(process);
                return new RegImportRunResult(code == 0 ? -2 : code, true, timeoutDetail);
            }

            await Task.WhenAny(Task.WhenAll(stdoutTask, stderrTask), Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            return new RegImportRunResult(SafeExitCode(process), false, await ReadDetailAsync(stdoutTask, stderrTask).ConfigureAwait(false));
        }
    }

    private static int SafeExitCode(Process process)
    {
        try
        {
            return process.HasExited ? process.ExitCode : -2;
        }
        catch
        {
            return -2;
        }
    }

    private static async Task<string?> ReadDetailAsync(Task<string> stdoutTask, Task<string> stderrTask)
    {
        static string CompletedText(Task<string> task) => task.IsCompletedSuccessfully ? task.Result : string.Empty;

        try
        {
            var stdout = CompletedText(stdoutTask);
            var stderr = CompletedText(stderrTask);
            var chosen = !string.IsNullOrWhiteSpace(stderr) ? stderr.Trim() : stdout.Trim();
            if (chosen.Length == 0)
            {
                return null;
            }

            return chosen.Length <= 500 ? chosen : chosen[^500..];
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 把 .reg 段头的物理路径映射回 (视图, 子键路径)。
    ///
    /// <para>ADR-049 的逆运算：32 位视图的备份段头写的是
    /// <c>HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\...</c>（物理路径），
    /// 查键时要映射回 <c>RegistryView.Registry32</c> + 去 WOW6432Node 的原路径。
    /// HKCU 不做重定向，保持原样（ADR-049 的 HKCU 依据）。</para>
    /// </summary>
    internal static (RegistryView View, string SubKeyPath)? MapPhysicalKeyPath(string regSectionPath)
    {
        if (string.IsNullOrWhiteSpace(regSectionPath))
        {
            return null;
        }

        var trimmed = regSectionPath.Trim().TrimEnd('\\');
        const string Hklm = @"HKEY_LOCAL_MACHINE\";
        const string Hkcu = @"HKEY_CURRENT_USER\";
        const string Wow = @"SOFTWARE\WOW6432Node\";
        const string Software = @"SOFTWARE\";

        if (trimmed.StartsWith(Hklm, StringComparison.OrdinalIgnoreCase))
        {
            var sub = trimmed[Hklm.Length..];
            // WOW6432Node 只在 SOFTWARE 子树下才是重定向（system32\drivers 形态的 Wll 不在此列）
            if (sub.StartsWith(Wow, StringComparison.OrdinalIgnoreCase))
            {
                return (RegistryView.Registry32, Software + sub[Wow.Length..]);
            }

            return (RegistryView.Registry64, sub);
        }

        if (trimmed.StartsWith(Hkcu, StringComparison.OrdinalIgnoreCase))
        {
            return (RegistryView.Registry64, trimmed[Hkcu.Length..]);
        }

        // HKEY_USERS 等其他 hive：v0.4 的备份不会出现，出现即是异常数据，保守不处理
        return null;
    }

    /// <summary>
    /// 清理旧备份文件(v0.7)。
    /// 
    /// <para>保留策略：只针对本目录中可识别的 <c>orphan-*.reg</c> 注册表孤儿备份，
    /// 按备份时间降序排列保留最近 <paramref name="keepCount"/> 个，其余移入回收站（可还原）。启动项备份不在此目录也不在此范围内。</para>
    /// 
    /// <para>默认保留30个备份。这能覆盖一个月的日常使用，
    /// 同时控制备份目录大小在合理范围（每个 .reg 约 1KB，30个约30KB）。</para>
    /// </summary>
    /// <param name="keepCount">保留数量（必须≥1，建议10-50）</param>
    /// <param name="progress">进度回调</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>清理结果</returns>
    public Task<BackupCleanupResult> CleanOldBackupsAsync(
        int keepCount = 30,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() => CleanAllOldBackups(keepCount, progress, cancellationToken), cancellationToken);

    private BackupCleanupResult CleanAllOldBackups(int keepCount, IProgress<string>? progress, CancellationToken ct)
    {
        var regResult = CleanOldBackups(keepCount, progress, ct);
        if (keepCount < 1 || _taskBackupDirectory is null || !Directory.Exists(_taskBackupDirectory))
        {
            return regResult;
        }

        var store = new DiskCleanup.Backup.TaskStateBackupStore();
        var files = store.EnumerateBackupJsonFiles(_taskBackupDirectory);
        if (files.Count <= keepCount)
        {
            return new BackupCleanupResult
            {
                Success = regResult.Success,
                Message = regResult.Message + $"；任务状态备份 {files.Count} 个，未超过保留数量 {keepCount}",
                TotalBackups = regResult.TotalBackups + files.Count,
                KeptBackups = regResult.KeptBackups + files.Count,
                RemovedBackups = regResult.RemovedBackups,
                FailedFiles = regResult.FailedFiles,
                Duration = regResult.Duration,
            };
        }

        var failed = new List<string>(regResult.FailedFiles ?? []);
        var removed = 0;
        foreach (var json in files.Skip(keepCount))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var backup = store.Load(json);
                var xml = backup?.XmlFilePath(json);
                var m1 = Common.Win32.RecycleBin.MoveToRecycleBin(json);
                if (m1.Success) removed++;
                else failed.Add($"{Path.GetFileName(json)}: {m1.Message}");
                if (xml is not null && File.Exists(xml))
                {
                    var m2 = Common.Win32.RecycleBin.MoveToRecycleBin(xml);
                    if (!m2.Success) failed.Add($"{Path.GetFileName(xml)}: {m2.Message}");
                }
            }
            catch (Exception ex)
            {
                failed.Add($"{Path.GetFileName(json)}: {ex.Message}");
            }
        }

        return new BackupCleanupResult
        {
            Success = regResult.Success && failed.Count == 0,
            Message = $"已清理旧备份：注册表备份清理结果「{regResult.Message}」；另保留最近 {keepCount} 个计划任务备份，移除 {removed} 个旧任务备份",
            TotalBackups = regResult.TotalBackups + files.Count,
            KeptBackups = regResult.KeptBackups + Math.Min(files.Count, keepCount),
            RemovedBackups = regResult.RemovedBackups + removed,
            FailedFiles = failed.Count > 0 ? failed : null,
            Duration = regResult.Duration,
        };
    }

    private BackupCleanupResult CleanOldBackups(int keepCount, IProgress<string>? progress, CancellationToken ct)
    {
        if (keepCount < 1)
        {
            return new BackupCleanupResult
            {
                Success = false,
                Message = "保留数量必须至少为1"
            };
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        progress?.Report("正在扫描备份文件...");

        if (!Directory.Exists(_directory))
        {
            return new BackupCleanupResult
            {
                Success = true,
                Message = "备份目录不存在，无需清理",
                Duration = watch.Elapsed
            };
        }

        var allBackups = new List<(string FilePath, DateTimeOffset BackedUpAt)>();
        var unparsedOrphans = 0;

        foreach (var file in Directory.EnumerateFiles(_directory, "*" + ".reg"))
        {
            ct.ThrowIfCancellationRequested();

            var entry = Parse(file);
            if (entry is null)
            {
                if (Path.GetFileName(file).StartsWith(FileNamePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    unparsedOrphans++;
                }
                continue; // 无法识别的文件跳过，但仍留在磁盘上
            }

            allBackups.Add((file, entry.BackedUpAt));
        }

        var unparsedNote = unparsedOrphans > 0 ? $"，另有 {unparsedOrphans} 个无法识别的孤儿备份文件已保留未动" : string.Empty;

        if (allBackups.Count <= keepCount)
        {
            return new BackupCleanupResult
            {
                Success = true,
                Message = $"当前有 {allBackups.Count} 个备份，未超过保留数量 {keepCount}，无需清理{unparsedNote}",
                TotalBackups = allBackups.Count,
                KeptBackups = allBackups.Count + unparsedOrphans,
                RemovedBackups = 0,
                Duration = watch.Elapsed
            };
        }

        // 按时间降序排列，保留最近的keepCount个
        var sorted = allBackups.OrderByDescending(b => b.BackedUpAt).ToList();
        var toKeep = sorted.Take(keepCount).Select(b => b.FilePath).ToHashSet();
        var toRemove = sorted.Skip(keepCount).Select(b => b.FilePath).ToList();

        progress?.Report($"准备清理 {toRemove.Count} 个旧备份...");

        var removed = 0;
        var failed = new List<string>();

        foreach (var file in toRemove)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                // 使用RecycleBin移入回收站（与残留清理一致）
                var moveResult = Common.Win32.RecycleBin.MoveToRecycleBin(file);

                if (moveResult.Success)
                {
                    removed++;
                    progress?.Report($"已移除: {Path.GetFileName(file)} ({removed}/{toRemove.Count})");
                }
                else
                {
                    failed.Add($"{Path.GetFileName(file)}: {moveResult.Message}");
                }
            }
            catch (Exception ex)
            {
                failed.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        var message = (removed == toRemove.Count
            ? $"已清理 {removed} 个旧注册表孤儿备份，保留最近 {keepCount} 个"
            : $"已清理 {removed}/{toRemove.Count} 个旧注册表孤儿备份，{failed.Count} 个失败") + unparsedNote;

        return new BackupCleanupResult
        {
            Success = failed.Count == 0,
            Message = message,
            TotalBackups = allBackups.Count,
            KeptBackups = allBackups.Count - removed + unparsedOrphans,
            RemovedBackups = removed,
            FailedFiles = failed.Count > 0 ? failed : null,
            Duration = watch.Elapsed
        };
    }
}