// Minimal JSON helpers (JavaScriptSerializer from System.Web.Extensions) plus the
// configuration model. The config file is plain JSON and intentionally shared with the
// earlier script-based prototype, so existing user settings keep working. API keys are
// stored DPAPI-encrypted ("dpapi:..." prefix) whenever they are written by the app.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace BalancePet
{
    internal static class Json
    {
        // 余额/套餐查询会并行跑多个线程，共享一个 JavaScriptSerializer 实例
        // 不能保证线程安全，这里按线程各留一份（创建成本远低于反序列化）。
        [ThreadStatic]
        private static JavaScriptSerializer serializer;

        private static JavaScriptSerializer Serializer
        {
            get { return serializer ?? (serializer = new JavaScriptSerializer()); }
        }

        public static Dictionary<string, object> ReadObject(string path)
        {
            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF');
                return ReadText(text);
            }
            catch
            {
                return new Dictionary<string, object>();
            }
        }

        public static Dictionary<string, object> ReadText(string text)
        {
            try
            {
                if (string.IsNullOrEmpty(text)) return new Dictionary<string, object>();
                Dictionary<string, object> value = Serializer.Deserialize<Dictionary<string, object>>(text.TrimStart('\uFEFF'));
                if (value == null) return new Dictionary<string, object>();
                return value;
            }
            catch
            {
                return new Dictionary<string, object>();
            }
        }

        public static bool WriteObject(string path, object value)
        {
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(path, Serializer.Serialize(value), new UTF8Encoding(false));
                return true;
            }
            catch
            {
                // Saving is best effort: a locked or read-only config must not kill the pet.
                return false;
            }
        }

        public static double ToNumber(object value, double fallback)
        {
            if (value == null) return fallback;
            try
            {
                return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return fallback;
            }
        }

        public static double? ToNumberOrNull(object value)
        {
            if (value == null) return null;
            try
            {
                string text = Convert.ToString(value, CultureInfo.InvariantCulture);
                if (string.IsNullOrEmpty(text)) return null;
                double parsed;
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)) return parsed;
            }
            catch
            {
            }
            return null;
        }

        public static object ReadAny(string text)
        {
            try
            {
                if (string.IsNullOrEmpty(text)) return null;
                return Serializer.DeserializeObject(text.TrimStart('\uFEFF'));
            }
            catch
            {
                return null;
            }
        }

        public static object Get(Dictionary<string, object> data, string key)
        {
            object value;
            if (data != null && data.TryGetValue(key, out value)) return value;
            return null;
        }

        /// <summary>
        /// Walks a compact JSON path: "data.total", "balance_infos[currency=CNY].total_balance",
        /// "items[0].balance". Used by the "custom" provider so users can point the pet at any
        /// OpenAI-compatible relay without touching the code.
        /// </summary>
        public static object Pick(object root, string path)
        {
            if (string.IsNullOrEmpty(path)) return root;
            object current = root;
            string[] parts = path.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                if (current == null) return null;
                string raw = parts[i].Trim();
                if (raw.Length == 0) continue;
                string name = raw;
                string index = null;
                int bracket = raw.IndexOf('[');
                if (bracket >= 0)
                {
                    name = raw.Substring(0, bracket);
                    int close = raw.IndexOf(']', bracket);
                    if (close > bracket) index = raw.Substring(bracket + 1, close - bracket - 1);
                }
                if (name.Length > 0)
                {
                    Dictionary<string, object> dict = current as Dictionary<string, object>;
                    if (dict == null || !dict.ContainsKey(name)) return null;
                    current = dict[name];
                }
                if (!string.IsNullOrEmpty(index))
                {
                    if (index.IndexOf('=') >= 0)
                    {
                        int eq = index.IndexOf('=');
                        string wantKey = index.Substring(0, eq).Trim();
                        string wantValue = index.Substring(eq + 1).Trim().Trim('\'', '"');
                        object match = null;
                        foreach (object item in AsArray(current))
                        {
                            Dictionary<string, object> obj = item as Dictionary<string, object>;
                            if (obj == null) continue;
                            object probe;
                            if (obj.TryGetValue(wantKey, out probe)
                                && string.Equals(Convert.ToString(probe, CultureInfo.InvariantCulture), wantValue, StringComparison.OrdinalIgnoreCase))
                            {
                                match = item;
                                break;
                            }
                        }
                        current = match;
                    }
                    else
                    {
                        int n;
                        if (!int.TryParse(index, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return null;
                        List<object> list = AsArray(current);
                        if (n < 0 || n >= list.Count) return null;
                        current = list[n];
                    }
                }
            }
            return current;
        }

        public static bool ToBool(object value, bool fallback)
        {
            if (value == null) return fallback;
            if (value is bool) return (bool)value;
            try
            {
                return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return fallback;
            }
        }

        public static Dictionary<string, object> AsObject(object value)
        {
            Dictionary<string, object> dict = value as Dictionary<string, object>;
            return dict ?? new Dictionary<string, object>();
        }

        public static List<object> AsArray(object value)
        {
            // JavaScriptSerializer hands arrays back as ArrayList, so anything enumerable that
            // is not a string or a key/value map counts as a list here.
            List<object> items = new List<object>();
            if (value == null) return items;
            if (value is string) return items;
            if (value is System.Collections.IDictionary) return items;
            System.Collections.IEnumerable sequence = value as System.Collections.IEnumerable;
            if (sequence == null) return items;
            foreach (object item in sequence) items.Add(item);
            return items;
        }
    }

    internal static class Log
    {
        private const long MaxBytes = 512 * 1024;

        /// <summary>Appends a line to pet-log.txt (best effort, keeps the file small).</summary>
        public static void Write(string message)
        {
            try
            {
                string path = Path.Combine(AppPaths.DataRoot, "pet-log.txt");
                if (File.Exists(path))
                {
                    FileInfo info = new FileInfo(path);
                    if (info.Length > MaxBytes) File.Delete(path);
                }
                File.AppendAllText(path,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// Shared HTTP plumbing. By default requests go direct (the .NET default would pick up a
    /// stale system proxy and stall); setting network.proxy in pet-config.json routes them
    /// through that proxy instead, which is handy when the OpenAI/Codex route flaps.
    /// </summary>
    internal static class Http
    {
        private static readonly Dictionary<string, HttpClient> cache = new Dictionary<string, HttpClient>();
        private static readonly object cacheLock = new object();

        public static HttpClient For(Config cfg, int timeoutSeconds)
        {
            string proxy = cfg == null ? "" : cfg.GetStringAt("network.proxy", "");
            string key = proxy + "|" + timeoutSeconds;
            HttpClient existing;
            lock (cacheLock)
            {
                if (cache.TryGetValue(key, out existing)) return existing;
            }
            try
            {
                System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
            }
            catch
            {
            }
            HttpClientHandler handler = new HttpClientHandler();
            try
            {
                if (string.IsNullOrEmpty(proxy))
                {
                    handler.UseProxy = false;
                }
                else
                {
                    handler.Proxy = new System.Net.WebProxy(proxy);
                    handler.UseProxy = true;
                }
            }
            catch
            {
            }
            HttpClient client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
            lock (cacheLock)
            {
                // 并发的首个请求可能已经建好同一个 key：复用先到的，丢掉自己这份。
                if (cache.TryGetValue(key, out existing))
                {
                    client.Dispose();
                    return existing;
                }
                cache[key] = client;
            }
            return client;
        }
    }

    internal static class Secret
    {
        private const string Prefix = "dpapi:";

        /// <summary>Encrypts a secret for the current Windows user (DPAPI). Falls back to
        /// plain text when the OS call is unavailable, so the app never loses the key.</summary>
        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return plain;
            try
            {
                byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
                return Prefix + Convert.ToBase64String(data);
            }
            catch
            {
                return plain;
            }
        }

        public static string Unprotect(string value)
        {
            if (string.IsNullOrEmpty(value) || !value.StartsWith(Prefix, StringComparison.Ordinal)) return value;
            try
            {
                byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(value.Substring(Prefix.Length)), null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch
            {
                return "";
            }
        }

        public static bool IsProtected(string value)
        {
            return !string.IsNullOrEmpty(value) && value.StartsWith(Prefix, StringComparison.Ordinal);
        }
    }

    internal sealed class Config
    {
        public string FilePath;
        public Dictionary<string, object> Raw = new Dictionary<string, object>();
        public event Action Saved;

        public static Config Load(string path)
        {
            Config config = new Config();
            config.FilePath = path;
            config.Raw = Json.ReadObject(path);
            config.ApplyDefaults();
            if (!File.Exists(path)) config.Save();
            return config;
        }

        public void Save()
        {
            if (!Json.WriteObject(FilePath, Raw)) return;
            Action handler = Saved;
            if (handler != null) handler();
        }

        public Config Clone(string path)
        {
            Config clone = new Config();
            clone.FilePath = path;
            clone.Raw = CloneRaw(Raw);
            clone.ApplyDefaults();
            return clone;
        }

        public void CopyFrom(Config source)
        {
            if (source == null) return;
            Raw = CloneRaw(source.Raw);
        }

        public string SerializeSnapshot()
        {
            return new JavaScriptSerializer().Serialize(Raw);
        }

        private static Dictionary<string, object> CloneRaw(Dictionary<string, object> source)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            string json = serializer.Serialize(source ?? new Dictionary<string, object>());
            return serializer.Deserialize<Dictionary<string, object>>(json)
                ?? new Dictionary<string, object>();
        }

        /// <summary>Resolves a dotted section path ("providers.deepseek"), creating missing
        /// levels when create is true.</summary>
        private Dictionary<string, object> Node(string path, bool create)
        {
            if (string.IsNullOrEmpty(path)) return Raw;
            Dictionary<string, object> current = Raw;
            string[] parts = path.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                object next;
                Dictionary<string, object> child;
                if (current.TryGetValue(parts[i], out next))
                {
                    child = next as Dictionary<string, object>;
                    if (child == null)
                    {
                        if (!create) return null;
                        child = new Dictionary<string, object>();
                        current[parts[i]] = child;
                    }
                }
                else
                {
                    if (!create) return null;
                    child = new Dictionary<string, object>();
                    current[parts[i]] = child;
                }
                current = child;
            }
            return current;
        }

        private object GetAtRaw(string path)
        {
            if (path == null) return null;
            if (path.Length == 0) return Raw;
            int split = path.LastIndexOf('.');
            if (split < 0)
            {
                object value;
                if (Raw.TryGetValue(path, out value)) return value;
                return null;
            }
            Dictionary<string, object> node = Node(path.Substring(0, split), false);
            if (node == null) return null;
            object item;
            if (node.TryGetValue(path.Substring(split + 1), out item)) return item;
            return null;
        }

        public string GetStringAt(string path, string fallback)
        {
            object value = GetAtRaw(path);
            if (value == null) return fallback;
            string text = Convert.ToString(value, CultureInfo.InvariantCulture);
            return text == null ? fallback : text;
        }

        public double GetNumberAt(string path, double fallback)
        {
            return Json.ToNumber(GetAtRaw(path), fallback);
        }

        public bool GetFlagAt(string path, bool fallback)
        {
            return Json.ToBool(GetAtRaw(path), fallback);
        }

        public void SetAt(string path, object value)
        {
            int split = path.LastIndexOf('.');
            if (split < 0)
            {
                Raw[path] = value;
                return;
            }
            Dictionary<string, object> node = Node(path.Substring(0, split), true);
            node[path.Substring(split + 1)] = value;
        }

        private Dictionary<string, object> Section(string name)
        {
            return Json.AsObject(GetAtRaw(name));
        }

        public string GetString(string section, string key, string fallback)
        {
            object value;
            if (Section(section).TryGetValue(key, out value) && value != null) return Convert.ToString(value, CultureInfo.InvariantCulture);
            return fallback;
        }

        public double GetNumber(string section, string key, double fallback)
        {
            object value;
            if (Section(section).TryGetValue(key, out value)) return Json.ToNumber(value, fallback);
            return fallback;
        }

        public bool GetFlag(string section, string key, bool fallback)
        {
            object value;
            if (Section(section).TryGetValue(key, out value)) return Json.ToBool(value, fallback);
            return fallback;
        }

        public List<string> GetStrings(string section, string key)
        {
            object value;
            if (!Section(section).TryGetValue(key, out value)) return new List<string>();
            List<string> items = new List<string>();
            foreach (object item in Json.AsArray(value))
            {
                if (item != null) items.Add(Convert.ToString(item, CultureInfo.InvariantCulture));
            }
            return items;
        }

        public List<Dictionary<string, object>> GetObjects(string section, string key)
        {
            List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();
            object value;
            if (!Section(section).TryGetValue(key, out value)) return items;
            foreach (object item in Json.AsArray(value))
            {
                items.Add(Json.AsObject(item));
            }
            return items;
        }

        public Dictionary<string, object> GetObject(string section, string key)
        {
            object value;
            if (!Section(section).TryGetValue(key, out value)) return new Dictionary<string, object>();
            return Json.AsObject(value);
        }

        public void Set(string section, string key, object value)
        {
            if (string.IsNullOrEmpty(section))
            {
                Raw[key] = value;
                return;
            }
            Dictionary<string, object> target = Section(section);
            target[key] = value;
            Raw[section] = target;
        }

        private void ApplyDefaults()
        {
            // Data sources. Everything is standalone: balances come from the provider APIs
            // configured below, nothing else on the machine is read.
            SetDefault("", "primaryProvider", "deepseek");
            SetDefault("", "statePath", "");
            SetDefault("", "apiKey", "");
            SetDefault("network", "proxy", "");
            SetDefault("weather", "enabled", true);
            SetDefault("weather", "city", "上海");
            SetDefault("weather", "latitude", 0.0);
            SetDefault("weather", "longitude", 0.0);
            SetDefault("ui", "title", "余额桌宠");   // 设置卡片标题（应用是多平台的，默认用通用名）
            SetDefault("ui", "theme", "system");     // 设置卡片自身的深浅主题，与气泡独立
            SetDefault("ui", "petTopmost", true);    // 桌宠/气泡始终置顶（定时重新声明，防止被别的置顶窗口盖住）
            SetDefault("frames", "activePerSecond", 25.0);   // 动作/散步时的帧率（高性能可拉到 60~120）
            SetDefault("frames", "idlePerSecond", 4.0);      // 闲置时的帧率（省电）
            SetDefault("fx", "enabled", true);               // 特效层（烟花/爱心/闪光/撒花）
            SetDefault("props", "hat", "");                  // 装扮：帽子图片（props\ 目录下，留空 = 不戴）
            SetDefault("props", "hatSize", 0.55);            // 帽子宽度 = 角色宽度 × 这个比例
            SetDefault("props", "hatX", 0.5);                // 帽子中心在角色盒子里的相对位置（0~1）
            SetDefault("props", "hatY", 0.04);
            SetDefault("", "role", "");
            SetDefault("roles", "random", true);
            // 单图网格绑定：一张 PNG 也能呼吸/歪头/眨眼/看鼠标，不需要拆层。
            SetDefault("rig", "mesh", false);
            SetDefault("rig", "intensity", 1.0);
            SetDefault("rig", "blink", true);
            SetDefault("rig", "gaze", true);
            SetDefault("rig", "emotion", false);   // 情绪符号先作为实验项，默认不打扰原图
            SetDefault("rig", "faceX", 0.5);
            SetDefault("rig", "faceY", 0.25);
            SetDefault("rig", "faceW", 0.34);
            SetDefault("rig", "faceH", 0.20);
            SetDefault("", "scale", 1.0);
            SetDefault("", "opacity", 1.0);
            SetDefault("", "maxClones", 6);
            SetDefault("", "dataUrl", "https://api.deepseek.com/user/balance");
            SetDefault("", "pollSeconds", 0);
            SetDefault("bubble", "seconds", 7);
            SetDefault("bubble", "pollSeconds", 60);
            SetDefault("bubble", "style", "light");
            SetDefault("bubble", "theme", "");
            SetDefault("bubble", "accent", "#4B6BFB");
            SetDefault("bubble", "effect", "off");
            SetDefault("bubble", "color1", "#4B6BFB");
            SetDefault("bubble", "color2", "#A855F7");
            SetDefault("bubble", "colors", new string[0]);   // 可选：["#4B6BFB","#22D3EE",...] 自定义混色
            SetDefault("bubble", "mixMax", 6.0);             // 混色上限：超了顶掉最早设置的（FIFO）
            SetDefault("bubble", "speed", 1.0);
            SetDefault("bubble", "effectDepth", 1.0);
            SetDefault("bubble", "effectReverse", false);
            SetDefault("bubble", "fontScale", 1.0);
            SetDefault("bubble", "width", 196.0);
            SetDefault("bubble", "layout", "standard");
            SetDefault("bubble", "customWidth", 228.0);
            SetDefault("bubble", "customHeight", 220.0);
            SetDefault("bubble", "customSplit", false);
            SetDefault("bubble", "customHeader", true);
            SetDefault("bubble", "customIcon", true);
            SetDefault("bubble", "customHero", true);
            SetDefault("bubble", "customDetail", true);
            SetDefault("bubble", "customMetrics", true);
            SetDefault("bubble", "customChart", true);
            SetDefault("bubble", "customQuip", true);
            SetDefault("bubble", "customFooter", true);
            SetDefault("bubble", "radius", 16.0);
            SetDefault("bubble", "opacity", 1.0);
            SetDefault("bubble", "shadow", 0.28);
            SetDefault("bubble", "borderWidth", 1.0);
            SetDefault("bubble", "tailSize", 13.0);
            SetDefault("bubble", "cardColor", "");
            SetDefault("bubble", "textColor", "");
            SetDefault("bubble", "font", "");         // "" = follow the system UI font
            SetDefault("bubble", "numberFont", "");   // "" = follow the same font
            SetDefault("bubble", "glassOpacity", 0.745);
            SetDefault("bubble", "glassHighlight", 0.47);
            SetDefault("bubble", "glassBorder", 0.59);
            SetDefault("bubble", "monetCustomColor", "");
            SetDefault("bubble", "trend", true);
            SetDefault("bubble", "trendDays", 7.0);
            SetDefault("bubble", "tail", true);

            // Provider toggles. Only endpoints with a documented balance API are on-by-default
            // candidates; everything ships off until the user configures a key.
            SetDefault("providers.deepseek", "on", true);
            SetDefault("providers.deepseek", "apiKey", "");
            SetDefault("providers.deepseek", "platformToken", "");
            SetDefault("providers.deepseek", "showKeyUsage", true);
            SetDefault("providers.deepseek", "usageRefreshSec", 180.0);
            SetDefault("providers.moonshot", "on", false);
            SetDefault("providers.moonshot", "apiKey", "");
            SetDefault("providers.moonshot", "baseUrl", "https://api.moonshot.cn");
            SetDefault("providers.siliconflow", "on", false);
            SetDefault("providers.siliconflow", "apiKey", "");
            SetDefault("providers.openrouter", "on", false);
            SetDefault("providers.openrouter", "apiKey", "");
            SetDefault("providers.custom", "on", false);
            SetDefault("providers.custom", "apiKey", "");
            // Coding-plan usage sources (5-hour / weekly windows). All ship off; each row in
            // the settings card takes its own key (Codex reuses the local CLI login).
            foreach (string planId in new string[] { "kimiCode", "codex", "zhipu", "zai", "minimax", "opencode", "custom" })
            {
                SetDefault("plans." + planId, "on", false);
                SetDefault("plans." + planId, "apiKey", "");
            }
            SetDefault("plans.custom", "url", "");
            SetDefault("plans.custom", "path", "");
            SetDefault("custom", "name", "自定义接口");
            SetDefault("custom", "url", "");
            SetDefault("custom", "auth", "bearer");
            SetDefault("custom", "currency", "CNY");
            SetDefault("custom", "path", "");
            SetDefault("walk", "enabled", true);
            SetDefault("walk", "speedPxPerSec", 72.0);
            SetDefault("walk", "pauseMinSec", 1.5);
            SetDefault("walk", "pauseMaxSec", 4.0);
            // 散步从"偶尔溜达"改为持续模式：老配置里的 8~26 秒长站桩迁成 1~4 秒短歇。
            if (GetNumberAt("walk.continuousVersion", 1) < 2)
            {
                double wMin = GetNumberAt("walk.pauseMinSec", 8);
                double wMax = GetNumberAt("walk.pauseMaxSec", 26);
                if (Math.Abs(wMin - 8) < 0.01 && Math.Abs(wMax - 26) < 0.01)
                {
                    SetAt("walk.pauseMinSec", 1.5);
                    SetAt("walk.pauseMaxSec", 4.0);
                }
                SetAt("walk.continuousVersion", 2.0);
                Save();
            }
            SetDefault("walk", "marginPx", 12.0);
            SetDefault("walk", "flip", true);
            SetDefault("throw", "frictionPerSec", 0.35);
            SetDefault("throw", "bounce", 0.78);             // 碰边恢复系数（参考 dsh-pet）
            SetDefault("throw", "gravityPxPerSec2", 1400.0); // 抛掷重力：扔出去会划弧落地
            SetDefault("throw", "groundFrictionPerSec", 2.5); // 接触面切向摩擦（贴地/贴墙滑行）
            SetDefault("throw", "ceilingBounce", true);      // 撞到屏幕顶部是否反弹
            if (GetNumberAt("throw.physicsVersion", 1) < 2)
            {
                // 旧版默认弹性 0.55 偏“塑料”；手调过（不等于旧默认）的值保持不动。
                double oldBounce = GetNumberAt("throw.bounce", 0.55);
                if (Math.Abs(oldBounce - 0.55) < 0.001) SetAt("throw.bounce", 0.78);
                SetAt("throw.physicsVersion", 2.0);
                Save();
            }
            SetDefault("throw", "stopSpeedPxPerSec", 40.0);
            SetDefault("throw", "minSpeedPxPerSec", 900.0);   // 低于这个速度松手 = 放下，不抛出
            SetDefault("throw", "carryFactor", 0.72);        // 撞到别的桌宠时，递出去的动量比例
            SetDefault("", "petsCollide", true);             // 多桌宠互相碰撞 / 被撞的会被带着滑一程
            SetDefault("sleep", "enabled", true);
            SetDefault("sleep", "fromHour", 23);
            SetDefault("sleep", "toHour", 7);
            SetDefault("sleep", "idleEnabled", true);       // 离开电脑一段时间自动睡
            SetDefault("sleep", "idleMinutes", 10.0);
            SetDefault("runway", "windowDays", 7.0);        // 续航估算用最近几天的记录
            SetDefault("runway", "warnDays", 7.0);          // 低于这个天数提醒
            SetDefault("focus", "minutes", 25.0);           // 专注模式默认时长
            SetDefault("tray", "hotkey", true);             // Ctrl+Alt+B 唤起快捷面板
            SetDefault("tray", "notify", true);             // 最小化时用托盘气泡发提醒
            SetDefault("checkin", "lastDay", "");
            SetDefault("checkin", "streak", 0.0);
            SetDefault("checkin", "best", 0.0);
            SetDefault("checkin", "greet", true);
            SetDefault("affection", "value", 0.0);
            SetDefault("clones", "auto", true);
            SetDefault("clones", "max", 6.0);
            SetDefault("clones", "min", 1.0);
            if (GetNumber("clones", "max", 6) > Engine.SafeCloneLimit)
            {
                Set("clones", "max", (double)Engine.SafeCloneLimit);
                Save();
            }
            if (GetNumber("clones", "min", 1) > Engine.SafeCloneLimit)
            {
                Set("clones", "min", (double)Engine.SafeCloneLimit);
                Save();
            }
            SetDefault("clones", "cycle", true);   // 到上限后慢慢收回，再慢慢涨回
            SetDefault("clones", "pauseMinSec", 60.0);
            SetDefault("clones", "pauseMaxSec", 180.0);
            SetDefault("clones", "jitter", 0.5);
            SetDefault("clones", "roleMode", "random");
            SetDefault("clones", "role", "");
            // 分裂间隔的随机幅度独立成百分比；由旧的 min/max 反推一次。
            if (GetNumberAt("clones.jitterVersion", 1) < 2)
            {
                double cMin = GetNumberAt("clones.pauseMinSec", 60);
                double cMax = GetNumberAt("clones.pauseMaxSec", 150);
                double cJitter = cMin > 0 ? (cMax - cMin) / cMin : 0.5;
                if (cJitter < 0) cJitter = 0;
                if (cJitter > 1.5) cJitter = 1.5;
                SetAt("clones.jitter", Math.Round(cJitter, 2));
                SetAt("clones.jitterVersion", 2.0);
                Save();
            }
            SetDefault("alert", "balanceWarn", true);
            SetDefault("alert", "budgetWarn", true);
            SetDefault("alert", "quotaWarn", true);
            SetDefault("alert", "quipsOn", true);
            SetDefault("alert", "below", 0.0);
            SetDefault("alert", "budget", 0.0);
            // 老版本只有一个全局阈值：迁到 DeepSeek 那一行（现在按平台分别设），
            // 迁完把旧键清零，免得下次启动把用户改过的值又搬回去。
            double legacyBelow = GetNumberAt("alert.below", 0);
            if (legacyBelow > 0)
            {
                if (GetNumberAt("alerts.deepseek.below", 0) <= 0) SetAt("alerts.deepseek.below", legacyBelow);
                SetAt("alert.below", 0.0);
            }
            double legacyBudget = GetNumberAt("alert.budget", 0);
            if (legacyBudget > 0)
            {
                if (GetNumberAt("alerts.deepseek.budget", 0) <= 0) SetAt("alerts.deepseek.budget", legacyBudget);
                SetAt("alert.budget", 0.0);
            }
            SetDefault("actions", "enabled", true);
            SetDefault("actions", "pauseMinSec", 14.0);
            SetDefault("actions", "pauseMaxSec", 25.0);
            SetDefault("actions", "durationScale", 1.0);
            SetDefault("actions", "durationJitter", ActionTiming.DurationJitter);
            SetDefault("actions", "pauseJitter", ActionTiming.PauseJitter);
            // Timing variation is now internal and intentionally not user-configurable.
            bool timingChanged = false;
            if (Math.Abs(GetNumberAt("actions.durationJitter", ActionTiming.DurationJitter)
                    - ActionTiming.DurationJitter) > 0.001)
            {
                SetAt("actions.durationJitter", ActionTiming.DurationJitter);
                timingChanged = true;
            }
            if (Math.Abs(GetNumberAt("actions.pauseJitter", ActionTiming.PauseJitter)
                    - ActionTiming.PauseJitter) > 0.001)
            {
                SetAt("actions.pauseJitter", ActionTiming.PauseJitter);
                timingChanged = true;
            }
            if (timingChanged) Save();
            SetDefault("actions", "pool", new string[]
            {
                "hop", "bounce", "spin", "wobble", "nod", "shake", "wave", "clap",
                "stretch", "yawn", "shy", "startle", "look", "greet"
            });
            // 动作池 v2：把特效动作（烟花/爱心/闪光/撒花）补进随机池，老配置一次性升级。
            double poolVersion = GetNumberAt("actions.poolVersion", 1);
            if (poolVersion < 2)
            {
                List<string> pool = GetStrings("actions", "pool");
                foreach (string key in new string[] { "fireworks", "hearts", "sparkles", "confetti" })
                {
                    if (!pool.Contains(key)) pool.Add(key);
                }
                SetAt("actions.pool", pool.ToArray());
                SetAt("actions.poolVersion", 2.0);
            }
            // 台词库 v3：默认池统一放在 QuipLibrary()，顺便按版本号做一次平滑升级
            //（老配置里还是短池子的换成加量版，自己写长了的不动）。
            double quipVersion = GetNumberAt("quips.version", 1);
            foreach (KeyValuePair<string, string[]> pair in QuipLibrary())
            {
                SetDefault("quips", pair.Key, pair.Value);
            }
            SetDefault("quips", "version", 3);
            if (quipVersion < 3)
            {
                foreach (KeyValuePair<string, string[]> pair in QuipLibrary())
                {
                    if (pair.Value.Length > GetStrings("quips", pair.Key).Count)
                    {
                        SetAt("quips." + pair.Key, pair.Value);
                    }
                }
                SetAt("quips.version", 3.0);
            }
        }

        /// <summary>全部台词键（导出时按这个顺序写）。</summary>
        public static string[] QuipKeys()
        {
            List<string> keys = new List<string>();
            foreach (KeyValuePair<string, string[]> pair in QuipLibrary()) keys.Add(pair.Key);
            return keys.ToArray();
        }

        /// <summary>
        /// 导入台词文件（JSON）：{ "打招呼": ["…"], "hop": ["…"] } 或直接一个字符串数组
        /// （按「点击时说的话」处理）。键可以是动作英文名，也可以是面板上的中文名。
        /// 合并去重、不动已有台词，导入过就把 quips.version 钉到 999（不再被内置库升级覆盖）。
        /// 返回导入的行数；-1 = 文件读不出台词。
        /// </summary>
        public int ImportQuips(string path)
        {
            try
            {
                object raw = Json.ReadAny(File.ReadAllText(path, Encoding.UTF8));
                Dictionary<string, object> map = raw as Dictionary<string, object>;
                if (map == null)
                {
                    List<string> direct = new List<string>();
                    foreach (object item in Json.AsArray(raw))
                    {
                        string line = Convert.ToString(item, CultureInfo.InvariantCulture);
                        if (!string.IsNullOrEmpty(line)) direct.Add(line.Trim());
                    }
                    return direct.Count == 0 ? -1 : MergeQuips("greeting", direct);
                }
                int total = 0;
                foreach (KeyValuePair<string, object> pair in map)
                {
                    string key = QuipKey(pair.Key);
                    if (string.IsNullOrEmpty(key)) continue;
                    List<string> lines = new List<string>();
                    foreach (object item in Json.AsArray(pair.Value))
                    {
                        string line = Convert.ToString(item, CultureInfo.InvariantCulture);
                        if (!string.IsNullOrEmpty(line)) lines.Add(line.Trim());
                    }
                    if (lines.Count > 0) total += MergeQuips(key, lines);
                }
                return total == 0 ? -1 : total;
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>把当前全部台词导出成可编辑的 JSON（中文动作名 → 台词数组）。</summary>
        public bool ExportQuips(string path)
        {
            Dictionary<string, object> map = new Dictionary<string, object>();
            foreach (string key in QuipKeys())
            {
                List<string> pool = GetStrings("quips", key);
                if (pool.Count == 0) continue;
                map[QuipLabel(key)] = pool.ToArray();
            }
            return Json.WriteObject(path, map);
        }

        private int MergeQuips(string key, List<string> lines)
        {
            List<string> pool = GetStrings("quips", key);
            int added = 0;
            foreach (string line in lines)
            {
                if (string.IsNullOrEmpty(line) || pool.Contains(line)) continue;
                pool.Add(line);
                added++;
            }
            if (added > 0) SetAt("quips." + key, pool.ToArray());
            SetAt("quips.version", 999.0);   // 导入过的台词不再被内置库升级覆盖
            return added;
        }

        /// <summary>导入时允许的键名：英文动作键或中文动作名，都能对上。</summary>
        private static string QuipKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string text = name.Trim();
            foreach (string key in QuipKeys())
            {
                if (string.Equals(key, text, StringComparison.OrdinalIgnoreCase)) return key;
            }
            switch (text)
            {
                case "点击":
                case "摸头":
                case "待机":
                case "默认":
                    return "greeting";
                case "睡觉":
                case "睡了":
                    return "sleep";
                case "撞人":
                case "被撞":
                case "碰撞":
                    return "bump";
                case "打招呼":
                case "问好":
                    return "greet";
                case "蹦一下":
                case "跳":
                    return "hop";
                case "连蹦":
                    return "bounce";
                case "转圈":
                    return "spin";
                case "打滚":
                    return "roll";
                case "摇摆":
                    return "wobble";
                case "点头":
                    return "nod";
                case "摇头":
                    return "shake";
                case "招手":
                case "挥手":
                    return "wave";
                case "鼓掌":
                    return "clap";
                case "伸懒腰":
                    return "stretch";
                case "打哈欠":
                    return "yawn";
                case "害羞":
                    return "shy";
                case "吓一跳":
                    return "startle";
                case "趴一会":
                case "趴下":
                    return "lie";
                case "左看右看":
                case "张望":
                    return "look";
                case "踱步":
                case "走来走去":
                    return "pace";
                case "探头":
                    return "peek";
                case "溜达":
                case "散步":
                    return "stroll";
                case "冲刺":
                    return "dash";
                case "跟随":
                    return "follow";
                case "烟花":
                case "放烟花":
                    return "fireworks";
                case "爱心":
                case "比心":
                    return "hearts";
                case "闪光":
                case "闪亮":
                    return "sparkles";
                case "撒花":
                    return "confetti";
                default:
                    return "";
            }
        }

        /// <summary>导出时的中文名（导入也认这些名字）。</summary>
        private static string QuipLabel(string key)
        {
            switch (key)
            {
                case "greeting": return "点击";
                case "sleep": return "睡觉";
                case "bump": return "撞人";
                case "greet": return "打招呼";
                case "hop": return "蹦一下";
                case "bounce": return "连蹦";
                case "spin": return "转圈";
                case "roll": return "打滚";
                case "wobble": return "摇摆";
                case "nod": return "点头";
                case "shake": return "摇头";
                case "wave": return "招手";
                case "clap": return "鼓掌";
                case "stretch": return "伸懒腰";
                case "yawn": return "打哈欠";
                case "shy": return "害羞";
                case "startle": return "吓一跳";
                case "lie": return "趴一会";
                case "look": return "左看右看";
                case "pace": return "踱步";
                case "peek": return "探头";
                case "stroll": return "溜达";
                case "dash": return "冲刺";
                case "follow": return "跟随";
                case "fireworks": return "放烟花";
                case "hearts": return "比心";
                case "sparkles": return "闪光";
                case "confetti": return "撒花";
                default: return key;
            }
        }

        /// <summary>内置台词库（动作键 → 台词池）：每个动作都给足几句，随机起来才不重复。</summary>
        private static Dictionary<string, string[]> QuipLibrary()
        {
            Dictionary<string, string[]> map = new Dictionary<string, string[]>();
            map["greeting"] = new string[]
            {
                "今天也一起省点 token 吧～",
                "省着点花，余额我盯着呢",
                "余额我盯着的，你放心",
                "别熬夜了，熬夜真的很贵",
                "摸鱼可以，烧钱不行",
                "这波消费，值不值？",
                "点我干嘛？想花钱了？",
                "先说好，今天额度还剩多少？",
                "你问我就对啦，我最会数钱",
                "又来看余额，说明心里还有数",
                "余额健康，人就不慌",
                "账单不吓人，人才有底气",
                "省一点是一点，蚊子腿也是肉",
                "记得开谷时优惠再冲，半价呢",
                "我在，随时给你报数",
                "今天的钱，花在刀刃上了吗？"
            };
            map["sleep"] = new string[]
            {
                "呼……呼……",
                "（翻了个身）",
                "zzz……半夜便宜，我先睡了",
                "这点儿还干活？我睡了",
                "梦到余额涨了，别叫醒我",
                "睡着了就不用花钱，晚安",
                "呼噜声都是省下来的钱",
                "（裹紧被子）明天再省"
            };
            map["hop"] = new string[] { "嘿咻！", "跳一下～", "蹦！", "轻点蹦，地板贵", "一跳一跳，精神十足", "让开点，我要起了！" };
            map["bounce"] = new string[] { "蹦蹦跳跳～", "看我连跳！", "弹起来啦", "蹦得越高越省电", "一、二、三，再来！" };
            map["spin"] = new string[] { "转圈圈！", "晕了晕了", "原地转三圈", "看我转得圆不圆", "转出个金星来" };
            map["roll"] = new string[] { "打滚！", "滚一圈～", "滚过来又滚过去", "地面凉快", "滚成一团啦" };
            map["wobble"] = new string[] { "左右摇摆～", "看我摇摆", "摇啊摇", "晃晃悠悠", "甩甩胳膊甩甩腿" };
            map["nod"] = new string[] { "嗯嗯！", "点头点头", "说得对", "这个可以有", "同意同意" };
            map["shake"] = new string[] { "不行不行", "摇头", "别了吧", "这么花可不行", "下次一定" };
            map["wave"] = new string[] { "挥手～", "嗨！这里这里", "看到我了吗", "过来打个招呼呀", "挥挥手，不带走一片云彩", "手在这里！" };
            map["clap"] = new string[] { "鼓掌！", "啪啪啪", "干得漂亮", "给你拍拍手", "这波操作满分" };
            map["yawn"] = new string[] { "哈啊——", "困了…", "再撑一会儿就睡", "眼皮打架了", "打工人也是要睡觉的", "哈欠传染给你" };
            map["shy"] = new string[] { "别看我啦…", "有点害羞", "看得我不好意思了", "脸有点烫", "（捂脸）", "别老盯着我嘛" };
            map["startle"] = new string[] { "吓我一跳！", "哇！", "谁！", "心脏要跳出来了", "差点摔一跤", "别突然出声啊" };
            map["look"] = new string[] { "左看看…", "右看看…", "这边没情况", "那边有点亮", "四处张望", "看看有没有人偷花钱" };
            map["lie"] = new string[] { "趴一会儿…", "歇歇脚", "摊平了", "累瘫.jpg", "地上真舒服", "趴着也能盯余额" };
            map["stroll"] = new string[] { "溜达一圈", "随便走走～", "散步去也", "活动活动筋骨", "沿着桌边走两步", "走到哪算哪" };
            map["peek"] = new string[] { "探头看看…", "有人吗？", "悄悄看一眼", "溜边儿走", "别发现我", "探个头就走" };
            map["pace"] = new string[] { "踱两步", "走来走去", "思考人生", "来回转圈想想事", "走到这头又走到那头" };
            map["stretch"] = new string[] { "伸个懒腰～", "啊——舒服", "拉拉伸", "胳膊伸直了", "活动一下才不僵" };
            map["dash"] = new string[] { "冲刺！", "让一让！", "赶时间！", "风一样的速度", "咻——", "别拦我" };
            map["follow"] = new string[] { "跟着你～", "等等我！", "你去哪我去哪", "脚步跟上", "别走太快呀", "我贴着你走" };
            map["bump"] = new string[] { "哎哟！", "谁撞我！", "让一让～", "撞到啦…", "看着点路呀", "骨头都要散了", "你赔我发型", "别挤别挤" };
            map["greet"] = new string[] { "你好呀！", "我在这儿～", "报到！", "看见你啦", "来啦来啦", "今天也关照一下我" };
            map["fireworks"] = new string[] { "看烟花！", "砰——啪！", "给今天放一发", "庆祝一下～", "新年快乐（提前的）" };
            map["hearts"] = new string[] { "比心～", "爱心发射", "偷偷喜欢你", "送你一颗心", "心都给你了", "满眼都是你" };
            map["sparkles"] = new string[] { "闪亮登场！", "闪闪发光", "自带高光", "闪闪惹人爱", "从头闪到脚" };
            map["confetti"] = new string[] { "撒花！", "庆祝一下～", "今天的额度达标啦", "彩带飘飘", "花都开好了" };
            return map;
        }

        private void SetDefault(string section, string key, object value)
        {
            if (string.IsNullOrEmpty(section))
            {
                object current;
                if (Raw.TryGetValue(key, out current) && current != null) return;
                Raw[key] = value;
                return;
            }
            object existing = GetAtRaw(section + "." + key);
            if (existing == null) SetAt(section + "." + key, value);
        }
    }
}
