using System.ComponentModel;
using RubbishCleaner.Common.Logging;

namespace RubbishCleaner.Core.Uninstall;

/// <summary>
/// 卸载链路异常的统一中文文案：不把非中文系统的英文系统消息直接塞进弹窗/状态栏；
/// 原始异常全文只写入日志供诊断。
/// </summary>
public static class UninstallErrorFormatter
{
    public static string FormatException(Exception ex, string chinesePrefix)
    {
        ArgumentNullException.ThrowIfNull(ex);
        Log.Warn($"{chinesePrefix}：{ex}");

        if (ex is Win32Exception win32)
        {
            var known = win32.NativeErrorCode switch
            {
                2 => "找不到指定的文件，请确认卸载程序是否已被删除或移动",
                3 => "找不到指定的路径",
                5 => "拒绝访问或权限不足，请尝试以管理员身份运行",
                740 => "需要管理员权限才能运行该卸载程序",
                1223 => "操作已取消（用户拒绝了 UAC 提权）",
                _ => null,
            };

            return known is not null
                ? $"{chinesePrefix}：{known}"
                : $"{chinesePrefix}（系统错误码 {win32.NativeErrorCode}）";
        }

        return chinesePrefix;
    }
}
