using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CoursePilot
{
    public sealed class AiConfig
    {
        public string Name, BaseUrl, Model, ApiKey;
        internal bool IsCampus;
    }

    public static class Providers
    {
        const string CampusBase = "http://172.29.22.101/v1";
        const int MaxResponseBytes = 4 * 1024 * 1024;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly string ConfigRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CoursePilot");
        static readonly object ConfigLock = new object();
        static readonly object TlsLock = new object();

        public static AiConfig CampusDefaults()
        {
            return new AiConfig { Name = "campus", BaseUrl = CampusBase, Model = "Qwen3.8-27b", ApiKey = "", IsCampus = true };
        }

        static string ConfigPath(bool campus)
        {
            return Path.Combine(ConfigRoot, campus ? "campus.bin" : "custom.bin");
        }

        static byte[] Entropy(bool campus)
        {
            return Utf8.GetBytes(campus ? "CoursePilot/campus/1" : "CoursePilot/custom/1");
        }

        public static AiConfig Load(bool campus)
        {
            string path = ConfigPath(campus);
            lock (ConfigLock)
            {
                if (!File.Exists(path))
                    return campus ? CampusDefaults() : new AiConfig { Name = "custom", BaseUrl = "", Model = "", ApiKey = "" };

                byte[] clear = null;
                try
                {
                    if (new FileInfo(path).Length > 128 * 1024)
                        throw new InvalidDataException("接口配置过大。");
                    clear = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy(campus), DataProtectionScope.CurrentUser);
                    var cfg = new JavaScriptSerializer().Deserialize<AiConfig>(Utf8.GetString(clear));
                    if (cfg == null) throw new InvalidDataException("接口配置缺少内容。");
                    cfg.IsCampus = campus;
                    return cfg;
                }
                catch (Exception e)
                {
                    if (!(e is IOException || e is CryptographicException || e is ArgumentException ||
                          e is InvalidOperationException || e is UnauthorizedAccessException)) throw;
                    throw new InvalidDataException("无法读取当前 Windows 用户保存的接口配置。请在设置中重新导入或填写。");
                }
                finally { if (clear != null) Array.Clear(clear, 0, clear.Length); }
            }
        }

        public static void Save(bool campus, AiConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            Validate(config, campus, false);
            config.IsCampus = campus;
            string path = ConfigPath(campus);
            lock (ConfigLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                byte[] clear = Utf8.GetBytes(new JavaScriptSerializer().Serialize(config));
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    byte[] data = ProtectedData.Protect(clear, Entropy(campus), DataProtectionScope.CurrentUser);
                    File.WriteAllBytes(temporary, data);
                    if (!File.Exists(path))
                    {
                        try { File.Move(temporary, path); return; }
                        catch (IOException) { if (!File.Exists(path)) throw; }
                    }
                    File.Replace(temporary, path, null);
                }
                finally
                {
                    Array.Clear(clear, 0, clear.Length);
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
            }
        }

        public static AiConfig ImportCampus(string path)
        {
            if (new FileInfo(path).Length > 64 * 1024)
                throw new InvalidDataException("配置说明文件过大，请选择学校提供的文本文件。");
            AiConfig config = CampusDefaults();
            bool hasUrl = false, hasModel = false;
            foreach (string line in File.ReadAllLines(path, Utf8))
            {
                int separator = line.IndexOfAny(new char[] { ':', '：', '=' });
                if (separator <= 0) continue;
                string field = line.Substring(0, separator).Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "");
                string value = line.Substring(separator + 1).Trim().Trim('"');
                if (field.Contains("baseurl") || field.Contains("接口地址")) { config.BaseUrl = value; hasUrl = true; }
                else if (field.Contains("model") || field.Contains("模型名称")) { config.Model = value; hasModel = true; }
                else if (field.Contains("apikey") || field.Contains("密钥") || field.Contains("秘钥")) config.ApiKey = value;
            }
            if (!hasUrl || !hasModel || String.IsNullOrWhiteSpace(config.ApiKey))
                throw new InvalidDataException("配置说明需要包含接口地址、模型名称和 API Key。");
            Validate(config, true, true);
            return config;
        }

        static bool IsLocalAddress(Uri uri)
        {
            if (uri.IsLoopback) return true;
            IPAddress address;
            if (!IPAddress.TryParse(uri.DnsSafeHost.Trim('[', ']'), out address)) return false;
            byte[] bytes = address.GetAddressBytes();
            if (bytes.Length == 16) return (bytes[0] & 0xfe) == 0xfc || address.IsIPv6LinkLocal;
            return bytes[0] == 10 || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168);
        }

        static Uri Validate(AiConfig config, bool campus, bool requireKey)
        {
            Uri uri;
            if (!Uri.TryCreate((config.BaseUrl ?? "").Trim(), UriKind.Absolute, out uri) ||
                (uri.Scheme != "http" && uri.Scheme != "https") || uri.UserInfo.Length != 0 ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new ArgumentException("请填写完整的 HTTP 或 HTTPS 接口地址，不含账号、查询参数或片段。");
            if (campus && !String.Equals(uri.GetLeftPart(UriPartial.Authority),
                                         new Uri(CampusBase).GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("校园密钥仅可用于学校提供的服务器地址。");
            if (uri.Scheme == "http" && !IsLocalAddress(uri))
                throw new ArgumentException("公网接口需使用 HTTPS。本机或局域网 IP 可使用 HTTP。");
            if (String.IsNullOrWhiteSpace(config.Model) || config.Model.Length > 512)
                throw new ArgumentException("请填写有效的模型名称。");
            if (campus && requireKey && String.IsNullOrWhiteSpace(config.ApiKey))
                throw new ArgumentException("请先导入校园配置说明，或在设置中填写校园 API Key。");
            string key = config.ApiKey ?? "";
            if (key.Length > 8192) throw new ArgumentException("API Key 长度无效。");
            foreach (char c in key)
                if (c <= 32 || c >= 127) throw new ArgumentException("API Key 含有空白或无效字符，请重新填写。");
            string target = uri.AbsoluteUri.TrimEnd('/');
            if (!target.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                target += "/chat/completions";
            return new Uri(target);
        }

        static void EnableTls12()
        {
            lock (TlsLock)
            {
                // .NET 4.0 does not name TLS 1.2. Newer runtimes can use the OS default (0).
                var enabled = ServicePointManager.SecurityProtocol;
                if ((int)enabled == 0 || ((int)enabled & 3072) != 0) return;
                try { ServicePointManager.SecurityProtocol = enabled | (SecurityProtocolType)3072; }
                catch (NotSupportedException) { }
            }
        }

        public static string Chat(AiConfig config, string system, string user, CancellationToken token)
        {
            return Chat(config, system, user, token, 0);
        }

        internal static string Chat(AiConfig config, string system, string user, CancellationToken token, int maxTokens)
        {
            if (config == null) throw new ArgumentNullException("config");
            token.ThrowIfCancellationRequested();
            bool campus = config.IsCampus || String.Equals(config.Name, "campus", StringComparison.OrdinalIgnoreCase);
            Uri target = Validate(config, campus, true);
            if (target.Scheme == "https") EnableTls12();
            var serializer = new JavaScriptSerializer { MaxJsonLength = MaxResponseBytes };
            var body = new Dictionary<string, object> {
                { "model", config.Model.Trim() }, { "stream", false },
                { "messages", new[] { new { role = "system", content = system ?? "" },
                                      new { role = "user", content = user ?? "" } } }
            };
            if (maxTokens > 0) body["max_tokens"] = maxTokens;
            byte[] payload = Utf8.GetBytes(serializer.Serialize(body));
            var request = (HttpWebRequest)WebRequest.Create(target);
            request.Method = "POST";
            request.Accept = "application/json";
            request.ContentType = "application/json; charset=utf-8";
            request.AllowAutoRedirect = false;
            request.Timeout = maxTokens > 0 ? 15000 : 180000;
            request.ReadWriteTimeout = request.Timeout;
            request.ContentLength = payload.Length;
            if (IsLocalAddress(target)) request.Proxy = null;
            if (!String.IsNullOrEmpty(config.ApiKey)) request.Headers[HttpRequestHeader.Authorization] = "Bearer " + config.ApiKey;
            try
            {
                using (token.Register(request.Abort))
                {
                    using (Stream upload = request.GetRequestStream()) upload.Write(payload, 0, payload.Length);
                    using (var response = (HttpWebResponse)request.GetResponse())
                    using (Stream stream = response.GetResponseStream())
                    {
                        int status = (int)response.StatusCode;
                        if (status < 200 || status >= 300) throw ResponseFailure(status);
                        string json = ReadReply(stream, token);
                        token.ThrowIfCancellationRequested();
                        return ParseReply(json, serializer);
                    }
                }
            }
            catch (WebException e)
            {
                token.ThrowIfCancellationRequested();
                using (var response = e.Response as HttpWebResponse)
                    if (response != null) throw ResponseFailure((int)response.StatusCode);
                if (e.Status == WebExceptionStatus.Timeout) throw new IOException("模型请求超时，请重试或减少发送的代码。");
                if (e.Status == WebExceptionStatus.SecureChannelFailure || e.Status == WebExceptionStatus.TrustFailure)
                    throw new IOException("HTTPS 安全连接失败。请检查系统时间、服务器证书和系统 TLS 1.2 支持。");
                throw new IOException(campus ? "无法连接校园大模型，请确认电脑已接入校园网。" : "无法连接备用接口，请检查接口地址、网络和服务状态。");
            }
            catch (IOException)
            {
                token.ThrowIfCancellationRequested();
                throw;
            }
        }

        static IOException ResponseFailure(int status)
        {
            string hint = status == 401 || status == 403 ? "请检查 API Key 和模型权限。" :
                          status == 404 ? "请检查接口路径和模型名称。" :
                          status == 429 ? "请求过于频繁或服务额度不足，请稍后再试。" :
                          status >= 300 && status < 400 ? "该接口返回了重定向，请直接填写服务地址。" :
                          status >= 500 ? "模型服务暂时不可用，请稍后再试。" : "请检查模型名称、请求长度与服务配置。";
            return new IOException("接口返回 HTTP " + status + "。" + hint);
        }

        static string ReadReply(Stream stream, CancellationToken token)
        {
            using (var output = new MemoryStream())
            {
                var buffer = new byte[8192];
                int bytes;
                while ((bytes = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (output.Length + bytes > MaxResponseBytes) throw new InvalidDataException("接口返回内容过大，请缩小处理范围。");
                    output.Write(buffer, 0, bytes);
                }
                try { return Utf8.GetString(output.ToArray()); }
                catch (DecoderFallbackException) { throw new InvalidDataException("接口返回的内容不是 UTF-8 文本。"); }
            }
        }

        static object Field(object value, string key)
        {
            var obj = value as IDictionary<string, object>;
            object result;
            return obj != null && obj.TryGetValue(key, out result) ? result : null;
        }

        static string ParseReply(string json, JavaScriptSerializer serializer)
        {
            object root;
            try { root = serializer.DeserializeObject(json); }
            catch (ArgumentException) { throw new InvalidDataException("接口返回了无效的 JSON。"); }
            catch (InvalidOperationException) { throw new InvalidDataException("接口返回的 JSON 无法解析。"); }
            var choices = Field(root, "choices") as IList;
            object choice = choices != null && choices.Count > 0 ? choices[0] : null;
            if ((Field(choice, "finish_reason") as string) == "length")
                throw new InvalidDataException("模型输出达到长度上限，请缩小优化范围后重试。");
            object content = Field(Field(choice, "message"), "content");
            string result = content as string;
            var parts = content as IList;
            if (parts != null)
            {
                var text = new StringBuilder();
                foreach (object part in parts)
                    if ((Field(part, "type") as string) == "text") text.Append(Field(part, "text") as string);
                result = text.ToString();
            }
            if (String.IsNullOrWhiteSpace(result)) throw new InvalidDataException("接口未返回可用的回答，请确认服务支持 Chat Completions 并检查模型名称。");
            return result;
        }
    }
}
