using System;
using System.IO;
using Microsoft.Win32;

namespace DesktopPet.Wpf
{
    /// <summary>
    /// 开机自启动：只写 HKCU 的 Run 项。
    /// 选它而不是任务计划，是因为不需要管理员权限、设置里一关立刻生效、卸载时随用户配置一并清理。
    /// 写入失败只回报错误，不尝试其他机制——被系统策略拦住的环境应当让用户知道，而不是偷偷换一套。
    /// </summary>
    internal static class AutoStartService
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "DesktopPet";

        private static string ExePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DesktopPet.exe"); }
        }

        /// <summary>注册表里写入的命令：exe 绝对路径 + --autostart（引号用于容忍带空格的路径）。</summary>
        internal static string BuildCommand()
        {
            return "\"" + ExePath + "\" --autostart";
        }

        internal static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    return !string.IsNullOrWhiteSpace(key.GetValue(ValueName) as string);
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("自启动", "读取启动项失败", ex);
                return false;
            }
        }

        /// <summary>写入或修正启动项。返回 null 表示成功，否则为错误说明。</summary>
        internal static string Enable()
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) return "无法打开注册表启动项。";
                    string desired = BuildCommand();
                    string actual = key.GetValue(ValueName) as string;
                    if (!string.Equals(actual, desired, StringComparison.OrdinalIgnoreCase))
                    {
                        key.SetValue(ValueName, desired, RegistryValueKind.String);
                        DesktopPetLogger.Info("自启动", "已写入开机启动项：" + desired);
                    }
                    return null;
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("自启动", "写入开机启动项失败（可能被系统或安全软件限制）", ex);
                return ex.Message;
            }
        }

        internal static string Disable()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null && key.GetValue(ValueName) != null)
                    {
                        key.DeleteValue(ValueName, false);
                        DesktopPetLogger.Info("自启动", "已移除开机启动项。");
                    }
                    return null;
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("自启动", "移除开机启动项失败", ex);
                return ex.Message;
            }
        }

        /// <summary>让注册表状态与用户偏好一致。</summary>
        internal static string Apply(bool enabled)
        {
            return enabled ? Enable() : Disable();
        }
    }
}
