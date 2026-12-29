using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DesktopPet.Wpf;

namespace DesktopPet
{
    /// <summary>
    /// 本机媒体会话读取器：通过 WinRT SMTC 反射读取当前正在播放/暂停的媒体标题与歌手。
    /// 零第三方依赖、不拉外部进程；平台不支持或无媒体会话时安全返回 null。
    /// </summary>
    internal static class SystemMediaSessionReader
    {
        private const string SessionManagerTypeName =
            "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType=WindowsRuntime";
        private const string MediaPropertiesTypeName =
            "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties, Windows.Media.Control, ContentType=WindowsRuntime";
        private const string WinRtExtensionsAssemblyName =
            "System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";

        private static readonly object initLock = new object();
        private static bool initialized;
        private static bool supported;
        private static Type managerType;
        private static Type mediaPropsType;
        private static MethodInfo asTaskGenericMethod;
        private static MethodInfo requestAsyncMethod;
        private static object cachedManager;
        private static bool loggedUnavailable;

        /// <summary>
        /// 获取供 AI 对话或离线回复使用的当前媒体摘要；无有效会话或标题为空时返回 null。
        /// 注意：内部等待 WinRT 异步操作，建议在后台线程调用。
        /// </summary>
        internal static string GetListeningSummary()
        {
            try
            {
                if (!EnsureInitialized()) return null;

                object manager = EnsureManager();
                if (manager == null) return null;

                MethodInfo getSessionMethod = manager.GetType().GetMethod("GetCurrentSession", Type.EmptyTypes);
                object session = getSessionMethod != null ? getSessionMethod.Invoke(manager, null) : null;
                if (session == null) return null;

                string status = ReadPlaybackStatus(session);
                bool isPlaying = string.Equals(status, "Playing", StringComparison.OrdinalIgnoreCase);
                bool isPaused = string.Equals(status, "Paused", StringComparison.OrdinalIgnoreCase);
                if (!isPlaying && !isPaused) return null;

                MethodInfo tryGetPropsMethod = session.GetType().GetMethod("TryGetMediaPropertiesAsync", Type.EmptyTypes);
                if (tryGetPropsMethod == null) return null;

                object asyncOp = tryGetPropsMethod.Invoke(session, null);
                object props = AwaitWinRtOperation(asyncOp, mediaPropsType, 800);
                if (props == null) return null;

                string title = CleanText(ReadStringProperty(props, "Title"), 80);
                if (string.IsNullOrEmpty(title)) return null;

                string artist = CleanText(ReadStringProperty(props, "Artist"), 50);
                string media = string.IsNullOrEmpty(artist)
                    ? ("《" + title + "》")
                    : ("《" + title + "》 - " + artist);

                return isPlaying
                    ? ("当前正在播放：" + media)
                    : ("当前媒体已暂停：" + media);
            }
            catch (Exception ex)
            {
                lock (initLock) { cachedManager = null; }
                LogOnce("读取本机媒体会话失败：" + ex.Message);
                return null;
            }
        }

        private static bool EnsureInitialized()
        {
            lock (initLock)
            {
                if (initialized) return supported;
                initialized = true;

                try
                {
                    managerType = Type.GetType(SessionManagerTypeName, false);
                    mediaPropsType = Type.GetType(MediaPropertiesTypeName, false);
                    if (managerType == null || mediaPropsType == null)
                    {
                        supported = false;
                        return false;
                    }

                    Assembly winRtAsm = Assembly.Load(WinRtExtensionsAssemblyName);
                    Type extType = winRtAsm != null
                        ? winRtAsm.GetType("System.WindowsRuntimeSystemExtensions", false)
                        : null;
                    if (extType == null)
                    {
                        supported = false;
                        return false;
                    }

                    asTaskGenericMethod = extType
                        .GetMethods(BindingFlags.Public | BindingFlags.Static)
                        .FirstOrDefault(m =>
                        {
                            if (m.Name != "AsTask" || !m.IsGenericMethodDefinition) return false;
                            ParameterInfo[] p = m.GetParameters();
                            return p.Length == 1 && p[0].ParameterType.Name == "IAsyncOperation`1";
                        });

                    requestAsyncMethod = managerType.GetMethod(
                        "RequestAsync",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        Type.EmptyTypes,
                        null);

                    supported = asTaskGenericMethod != null && requestAsyncMethod != null;
                }
                catch (Exception ex)
                {
                    supported = false;
                    LogOnce("初始化 SMTC 媒体会话接口失败：" + ex.Message);
                }

                return supported;
            }
        }

        private static object EnsureManager()
        {
            lock (initLock)
            {
                if (cachedManager != null) return cachedManager;
                if (!supported || requestAsyncMethod == null) return null;

                object asyncOp = requestAsyncMethod.Invoke(null, null);
                cachedManager = AwaitWinRtOperation(asyncOp, managerType, 1200);
                return cachedManager;
            }
        }

        private static object AwaitWinRtOperation(object asyncOp, Type resultType, int timeoutMs)
        {
            if (asyncOp == null || resultType == null || asTaskGenericMethod == null) return null;
            MethodInfo genericAsTask = asTaskGenericMethod.MakeGenericMethod(resultType);
            var task = genericAsTask.Invoke(null, new[] { asyncOp }) as Task;
            if (task == null) return null;
            if (!task.Wait(timeoutMs)) return null;
            PropertyInfo resultProp = task.GetType().GetProperty("Result");
            return resultProp != null ? resultProp.GetValue(task, null) : null;
        }

        private static string ReadPlaybackStatus(object session)
        {
            MethodInfo getInfoMethod = session.GetType().GetMethod("GetPlaybackInfo", Type.EmptyTypes);
            object info = getInfoMethod != null ? getInfoMethod.Invoke(session, null) : null;
            if (info == null) return null;
            PropertyInfo statusProp = info.GetType().GetProperty("PlaybackStatus");
            object statusVal = statusProp != null ? statusProp.GetValue(info, null) : null;
            return statusVal != null ? statusVal.ToString() : null;
        }

        private static string ReadStringProperty(object target, string propertyName)
        {
            PropertyInfo prop = target.GetType().GetProperty(propertyName);
            object val = prop != null ? prop.GetValue(target, null) : null;
            return val as string;
        }

        private static string CleanText(string text, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string cleaned = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (cleaned.Length > maxLen)
                cleaned = cleaned.Substring(0, maxLen).TrimEnd() + "…";
            return cleaned;
        }

        private static void LogOnce(string message)
        {
            if (loggedUnavailable) return;
            loggedUnavailable = true;
            DesktopPetLogger.Warn("媒体感知", message);
        }
    }
}
