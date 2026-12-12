using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DesktopPet.Wpf
{
    internal sealed class MojangSkinFetchResult
    {
        public bool Success { get; set; }
        public string CanonicalName { get; set; }
        public string FilePath { get; set; }
        public string Error { get; set; }
    }

    internal static class MojangSkinFetcher
    {
        private static readonly Regex UsernamePattern = new Regex("^[A-Za-z0-9_]{1,16}$", RegexOptions.Compiled);
        private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        internal static Task<MojangSkinFetchResult> FetchAsync(string username)
        {
            return Task.Run(() => FetchCore(username));
        }

        private static MojangSkinFetchResult FetchCore(string username)
        {
            string trimmed = (username ?? "").Trim();
            if (!UsernamePattern.IsMatch(trimmed))
            {
                return Fail("正版玩家 ID 仅支持 1~16 位字母、数字或下划线。");
            }

            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var serializer = new JavaScriptSerializer();

                // 1. 查询正版玩家 UUID 与规范大小写名称
                string profileUrl = "https://api.mojang.com/users/profiles/minecraft/" + Uri.EscapeDataString(trimmed);
                int statusCode;
                string profileJson = HttpGetString(profileUrl, out statusCode);
                if (statusCode == 204 || statusCode == 404 || string.IsNullOrWhiteSpace(profileJson))
                {
                    return Fail("未找到正版玩家「" + trimmed + "」，请检查拼写。");
                }
                if (statusCode == 429)
                {
                    return Fail("Mojang 接口请求过于频繁，请稍后再试。");
                }

                var profileDict = serializer.DeserializeObject(profileJson) as Dictionary<string, object>;
                string uuid = profileDict != null && profileDict.ContainsKey("id") ? Convert.ToString(profileDict["id"]) : "";
                string canonicalName = profileDict != null && profileDict.ContainsKey("name") ? Convert.ToString(profileDict["name"]) : trimmed;
                if (string.IsNullOrWhiteSpace(uuid))
                {
                    return Fail("Mojang 返回的玩家信息缺少 UUID。");
                }

                // 2. 查询 Session Profile 获取 textures Base64
                string sessionUrl = "https://sessionserver.mojang.com/session/minecraft/profile/" + Uri.EscapeDataString(uuid);
                int sessionCode;
                string sessionJson = HttpGetString(sessionUrl, out sessionCode);
                if (sessionCode == 429)
                {
                    return Fail("Mojang 皮肤服务请求过于频繁，请稍后再试。");
                }
                if (string.IsNullOrWhiteSpace(sessionJson))
                {
                    return Fail("未能获取玩家「" + canonicalName + "」的皮肤信息。");
                }

                var sessionDict = serializer.DeserializeObject(sessionJson) as Dictionary<string, object>;
                string texValueB64 = ExtractTexturesBase64(sessionDict);
                if (string.IsNullOrWhiteSpace(texValueB64))
                {
                    return Fail("该玩家当前未设置自定义皮肤或数据为空。");
                }

                string texJson = Encoding.UTF8.GetString(Convert.FromBase64String(texValueB64));
                var texDict = serializer.DeserializeObject(texJson) as Dictionary<string, object>;
                string skinUrl = ExtractSkinUrl(texDict);
                if (string.IsNullOrWhiteSpace(skinUrl))
                {
                    return Fail("该正版账号当前使用默认皮肤，未找到皮肤链接。");
                }

                Uri skinUri;
                if (!Uri.TryCreate(skinUrl, UriKind.Absolute, out skinUri) ||
                    (!string.Equals(skinUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(skinUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)) ||
                    (!skinUri.Host.EndsWith(".minecraft.net", StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(skinUri.Host, "textures.minecraft.net", StringComparison.OrdinalIgnoreCase)))
                {
                    return Fail("皮肤下载地址不在 Mojang 官方域名下，已拒绝加载。");
                }

                // 3. 下载 PNG 并校验文件头
                byte[] pngBytes = HttpGetBytes(skinUri.AbsoluteUri, 2 * 1024 * 1024);
                if (!IsValidPng(pngBytes))
                {
                    return Fail("下载的皮肤文件不是有效的 PNG 图像。");
                }

                // 4. 缓存到本地 %LOCALAPPDATA%\DeskCraft\skins\{name}_{hash8}.png
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DeskCraft",
                    "skins");
                Directory.CreateDirectory(dir);

                string safeName = string.IsNullOrWhiteSpace(canonicalName) ? trimmed : canonicalName;
                string hash8 = ComputeShortHash(pngBytes);
                string filePath = Path.Combine(dir, safeName + "_" + hash8 + ".png");

                try
                {
                    foreach (string oldFile in Directory.GetFiles(dir, safeName + "_*.png"))
                    {
                        if (!string.Equals(oldFile, filePath, StringComparison.OrdinalIgnoreCase))
                        {
                            try { File.Delete(oldFile); } catch { }
                        }
                    }
                }
                catch { }

                File.WriteAllBytes(filePath, pngBytes);

                return new MojangSkinFetchResult
                {
                    Success = true,
                    CanonicalName = safeName,
                    FilePath = filePath
                };
            }
            catch (WebException wex)
            {
                int code = 0;
                try
                {
                    using (var resp = wex.Response as HttpWebResponse)
                    {
                        if (resp != null) code = (int)resp.StatusCode;
                    }
                }
                catch { }
                if (code == 404 || code == 204)
                    return Fail("未找到正版玩家「" + trimmed + "」，请检查拼写。");
                if (code == 429)
                    return Fail("Mojang 接口请求过于频繁，请稍后再试。");
                return Fail("网络请求失败：" + wex.Message);
            }
            catch (Exception ex)
            {
                return Fail("拉取皮肤失败：" + ex.Message);
            }
        }

        private static string HttpGetString(string url, out int statusCode)
        {
            statusCode = 0;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            req.UserAgent = "DeskCraft";

            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    statusCode = (int)resp.StatusCode;
                    if (statusCode == 204) return "";
                    using (var stream = resp.GetResponseStream())
                    {
                        byte[] bytes = DesktopPetAiService.ReadBytesBounded(stream, 512 * 1024);
                        return Encoding.UTF8.GetString(bytes);
                    }
                }
            }
            catch (WebException wex)
            {
                using (var resp = wex.Response as HttpWebResponse)
                {
                    if (resp != null)
                    {
                        statusCode = (int)resp.StatusCode;
                        if (statusCode == 404 || statusCode == 204 || statusCode == 429)
                            return "";
                    }
                }
                throw;
            }
        }

        private static byte[] HttpGetBytes(string url, int maxBytes)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            req.UserAgent = "DeskCraft";
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            {
                return DesktopPetAiService.ReadBytesBounded(stream, maxBytes);
            }
        }

        private static string ExtractTexturesBase64(Dictionary<string, object> sessionDict)
        {
            if (sessionDict == null || !sessionDict.ContainsKey("properties")) return null;
            var props = sessionDict["properties"] as object[];
            if (props == null) return null;
            foreach (var pObj in props)
            {
                var p = pObj as Dictionary<string, object>;
                if (p == null) continue;
                string name = p.ContainsKey("name") ? Convert.ToString(p["name"]) : "";
                if (string.Equals(name, "textures", StringComparison.OrdinalIgnoreCase))
                {
                    return p.ContainsKey("value") ? Convert.ToString(p["value"]) : null;
                }
            }
            return null;
        }

        private static string ExtractSkinUrl(Dictionary<string, object> texDict)
        {
            if (texDict == null || !texDict.ContainsKey("textures")) return null;
            var textures = texDict["textures"] as Dictionary<string, object>;
            if (textures == null || !textures.ContainsKey("SKIN")) return null;
            var skin = textures["SKIN"] as Dictionary<string, object>;
            if (skin == null || !skin.ContainsKey("url")) return null;
            return Convert.ToString(skin["url"]);
        }

        private static bool IsValidPng(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 64) return false;
            for (int i = 0; i < PngSignature.Length; i++)
            {
                if (bytes[i] != PngSignature[i]) return false;
            }
            return true;
        }

        private static string ComputeShortHash(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                var sb = new StringBuilder(8);
                for (int i = 0; i < 4; i++)
                    sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static MojangSkinFetchResult Fail(string error)
        {
            return new MojangSkinFetchResult { Success = false, Error = error };
        }
    }
}
