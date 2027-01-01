using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace RubbishCleaner.Core.DiskCleanup.Backup;

public sealed record TaskStateBackup(
    string TaskPathName,
    string RuleId,
    string FriendlyName,
    bool WasEnabled,
    DateTimeOffset DisabledAtUtc,
    string XmlFileName)
{
    public string XmlFilePath(string jsonPath)
        => Path.Combine(Path.GetDirectoryName(jsonPath) ?? string.Empty, XmlFileName);
}

public sealed class TaskStateBackupStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Action<string, string> _writeText;
    private readonly Func<string, string?> _readText;

    public TaskStateBackupStore(Action<string, string>? writeText = null, Func<string, string?>? readText = null)
    {
        _writeText = writeText ?? ((path, content) =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, Encoding.UTF8);
        });
        _readText = readText ?? (path =>
            File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null);
    }

    public static string DefaultDirectory()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RubbishCleaner", "task-backups");

    public string DirectoryPath { get; init; } = DefaultDirectory();

    /// <summary>先写 XML 再写 JSON，并回读校验非空可解析；任一步失败即抛异常（绝不进入 /DISABLE）。</summary>
    public string Save(string taskPathName, string ruleId, string friendlyName, bool wasEnabled, string taskXml)
    {
        if (string.IsNullOrWhiteSpace(taskXml) || XDocument.Parse(taskXml.TrimStart('﻿')) is null)
        {
            throw new InvalidOperationException("计划任务 XML 备份内容为空或格式非法");
        }

        var stamp = DateTimeOffset.Now.ToString("yyyyMMddHHmmss");
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var baseName = $"task-{stamp}-{suffix}";
        var xmlPath = Path.Combine(DirectoryPath, baseName + ".xml");
        var jsonPath = Path.Combine(DirectoryPath, baseName + ".json");

        _writeText(xmlPath, taskXml);
        var savedXml = _readText(xmlPath);
        if (string.IsNullOrWhiteSpace(savedXml) || !savedXml.Contains("<Task", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("计划任务 XML 备份回读校验失败（文件为空或不可读）");
        }

        var backup = new TaskStateBackup(taskPathName, ruleId, friendlyName, wasEnabled, DateTimeOffset.UtcNow, Path.GetFileName(xmlPath));
        var json = JsonSerializer.Serialize(backup, JsonOptions);
        _writeText(jsonPath, json);

        var savedJson = _readText(jsonPath);
        if (string.IsNullOrWhiteSpace(savedJson) || JsonSerializer.Deserialize<TaskStateBackup>(savedJson) is null)
        {
            throw new InvalidOperationException("计划任务元数据备份回读校验失败");
        }

        return jsonPath;
    }

    public TaskStateBackup? Load(string jsonPath)
    {
        try
        {
            var json = _readText(jsonPath);
            if (string.IsNullOrWhiteSpace(json)) return null;
            var backup = JsonSerializer.Deserialize<TaskStateBackup>(json);
            if (backup is null || string.IsNullOrWhiteSpace(backup.TaskPathName)) return null;
            var xmlPath = backup.XmlFilePath(jsonPath);
            var xml = _readText(xmlPath);
            if (string.IsNullOrWhiteSpace(xml)) return null;
            return backup;
        }
        catch
        {
            return null;
        }
    }

    public bool IsBackupFileValid(string jsonPath)
        => Load(jsonPath) is not null;

    public bool IsBackupReadable(string jsonPath, out string? reason)
    {
        var b = Load(jsonPath);
        if (b is null)
        {
            reason = "任务备份文件或其配套 XML 缺失、损坏或为空";
            return false;
        }
        reason = null;
        return true;
    }

    public IReadOnlyList<string> EnumerateBackupJsonFiles(string directory)
        => Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "task-*.json", SearchOption.TopDirectoryOnly).OrderByDescending(f => f).ToList()
            : [];
}
