using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;
using OrionCE.Bridge;
using OrionCE.Core;
using OrionCE.Models;

namespace OrionCE.Services
{
    public sealed class DnrSvc
    {
        private readonly HashSet<string> activeIds = new(StringComparer.OrdinalIgnoreCase);
        private int syncVersion;
        private const int MaxRules = 15000;

        public async Task SyncExtensionsAsync(IEnumerable<ExtItem> items, Dispatcher disp)
        {
            int version = ++syncVersion;
            var snap = new List<ExtItem>(items);
            var compiled = await Task.Run(() => BuildAll(snap));

            await disp.InvokeAsync(() =>
            {
                if (version != syncVersion) return;
                var nextIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (ruleId, name, json, cnt) in compiled)
                {
                    _ = nextIds.Add(ruleId);
                    NativeApi.ApplyContentRules(ruleId, json, 1);
                    Program.Log($"DNR SYNC: {name} -> {cnt} RULES");
                }

                foreach (string oldId in activeIds)
                {
                    if (!nextIds.Contains(oldId))
                        NativeApi.ApplyContentRules(oldId, string.Empty, 0);
                }

                activeIds.Clear();
                foreach (string id in nextIds)
                    _ = activeIds.Add(id);
            });
        }

        private static List<(string RuleId, string Name, string Json, int Count)> BuildAll(List<ExtItem> items)
        {
            var list = new List<(string, string, string, int)>();
            foreach (ExtItem ext in items)
            {
                if (!ext.IsEnabled || ext.SiteAccess != "all" || string.IsNullOrEmpty(ext.UnpackDir)) continue;
                var rules = ExtractWebKitRules(ext.UnpackDir);
                if (rules.Count == 0) continue;

                var actions = new List<Dictionary<string, object>>(rules.Count * 2);
                foreach (var rule in rules)
                {
                    actions.Add(rule);
                    actions.Add(new() { ["trigger"] = rule["trigger"],
                        ["action"] = new { type = "notify", notification = "orionce-block" } });
                }
                string json = JsonSerializer.Serialize(actions);
                list.Add(($"ext-{ext.Id}", ext.Name, json, rules.Count));
            }
            return list;
        }

        private static List<Dictionary<string, object>> ExtractWebKitRules(string unpDir)
        {
            var outList = new List<Dictionary<string, object>>(MaxRules);
            string manPath = Path.Combine(unpDir, "manifest.json");
            if (!File.Exists(manPath)) return outList;

            try
            {
                using JsonDocument manDoc = JsonDocument.Parse(File.ReadAllText(manPath));
                if (manDoc.RootElement.TryGetProperty("browser_specific_settings", out var settings)
                    && settings.TryGetProperty("gecko", out var gecko)
                    && gecko.TryGetProperty("id", out var identifier)
                    && identifier.GetString() == "uBlock0@raymondhill.net"
                    && manDoc.RootElement.TryGetProperty("permissions", out var permissions)
                    && permissions.ToString().Contains("<all_urls>", StringComparison.Ordinal))
                {
                    AppendThirdPartyHosts(unpDir, outList);
                    AppendEasyList(unpDir, outList);
                }
                if (!manDoc.RootElement.TryGetProperty("declarative_net_request", out JsonElement dnr) ||
                    !dnr.TryGetProperty("rule_resources", out JsonElement resArr) ||
                    resArr.ValueKind != JsonValueKind.Array)
                {
                    return outList;
                }

                foreach (JsonElement res in resArr.EnumerateArray())
                {
                    if (outList.Count >= MaxRules) break;
                    bool en = !res.TryGetProperty("enabled", out JsonElement enEl) || enEl.GetBoolean();
                    string? rel = res.TryGetProperty("path", out JsonElement pEl) ? pEl.GetString() : null;
                    if (!en || string.IsNullOrWhiteSpace(rel)) continue;

                    string ruleFile = Path.GetFullPath(Path.Combine(unpDir, rel.TrimStart('/', '\\')));
                    if (!ruleFile.StartsWith(Path.GetFullPath(unpDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase) || !File.Exists(ruleFile)) continue;
                    AppendRuleFile(ruleFile, outList);
                }
            }
            catch
            {
                // IGNORE MALFORMED DNR MANIFESTS
            }

            return outList;
        }

        // MV2 webRequest blocking is unavailable on the Windows port. Compile
        // the add-on's bundled hosts file as third-party subresource rules.
        private static void AppendThirdPartyHosts(string root, List<Dictionary<string, object>> rules)
        {
            var path = Path.Combine(root, "assets", "thirdparties", "pgl.yoyo.org", "as", "serverlist");
            if (!File.Exists(path)) return;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadLines(path))
            {
                var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 2 || fields[0] is not ("127.0.0.1" or "0.0.0.0")) continue;
                string domain = fields[1].ToLowerInvariant();
                if (domain.Length > 253 || !domain.Contains('.') || domain.Contains("..")
                    || !System.Text.RegularExpressions.Regex.IsMatch(domain, @"^[a-z0-9][a-z0-9.-]*[a-z0-9]$")
                    || !seen.Add(domain)) continue;
                rules.Add(new Dictionary<string, object>
                {
                    ["trigger"] = new Dictionary<string, object>
                    {
                        ["url-filter"] = @"^https?://([a-z0-9-]+\.)*" + domain.Replace(".", @"\.") + "[/:]",
                        ["load-type"] = new[] { "third-party" }
                    },
                    ["action"] = new { type = "block" }
                });
                if (rules.Count >= 8000) break;
            }
        }

        // Only translate literal resource paths with explicit type constraints.
        // Domain-specific, wildcard and procedural rules require the full MV2 runtime.
        private static void AppendEasyList(string root, List<Dictionary<string, object>> rules)
        {
            string file = Path.Combine(root, "assets", "thirdparties", "easylist", "easylist.txt");
            if (!File.Exists(file) || new FileInfo(file).Length > 8_000_000) return;
            var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var candidates = new List<(string Path, string Options)>();
            var exceptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadLines(file))
            {
                if (line.StartsWith("@@", StringComparison.Ordinal))
                {
                    exceptions.Add(line[2..].Split('$')[0]);
                    continue;
                }
                if (hosts.Count < 2500 && line.Length < 260 && line.StartsWith("||", StringComparison.Ordinal)
                    && line.EndsWith("^$third-party", StringComparison.Ordinal)
                    && System.Text.RegularExpressions.Regex.IsMatch(line, @"^\|\|[a-z0-9-]+(\.[a-z0-9-]+)+\^\$third-party$"))
                {
                    hosts.Add(line[..line.IndexOf('$')]);
                    continue;
                }
                if (line.Length is < 10 or > 160 || line[0] != '/' || candidates.Count >= 3000) continue;
                int i = line.IndexOf('$');
                if (i < 7 || !System.Text.RegularExpressions.Regex.IsMatch(line[..i], @"^/[a-zA-Z0-9._/-]+$")) continue;
                candidates.Add((line[..i], line[(i+1)..]));
            }
            foreach (var filter in hosts)
            {
                if (exceptions.Contains(filter)) continue;
                rules.Add(new() { ["trigger"] = new Dictionary<string, object>
                {
                    ["url-filter"] = @"^https?://([a-z0-9-]+\.)*" + filter[2..^1].Replace(".", @"\.") + "[/:]",
                    ["load-type"] = new[] { "third-party" }
                }, ["action"] = new { type = "block" } });
            }
            foreach (var (path, options) in candidates)
            {
                if (exceptions.Contains(path)) continue;
                var types = new List<string>();
                bool third = false, supported = true;
                foreach (var flag in options.Split(','))
                {
                    switch (flag)
                    {
                        case "third-party": case "3p": third = true; break;
                        case "script": case "image": case "media": types.Add(flag); break;
                        case "stylesheet": types.Add("style-sheet"); break;
                        default: supported = false; break;
                    }
                }
                if (!supported || types.Count == 0) continue;
                var trigger = new Dictionary<string, object>
                {
                    ["url-filter"] = path.Replace(".", @"\."),
                    ["resource-type"] = types
                };
                if (third) trigger["load-type"] = new[] { "third-party" };
                rules.Add(new() { ["trigger"] = trigger, ["action"] = new { type = "block" } });
            }
        }

        private static void AppendRuleFile(string ruleFile, List<Dictionary<string, object>> outList)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(ruleFile));
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return;

                foreach (JsonElement el in doc.RootElement.EnumerateArray())
                {
                    if (outList.Count >= MaxRules) break;
                    AppendTranslatedRules(el, outList);
                }
            }
            catch
            {
                // IGNORE MALFORMED RULESET FILES
            }
        }

        private static void AppendTranslatedRules(JsonElement el, List<Dictionary<string, object>> outList)
        {
            if (!el.TryGetProperty("action", out JsonElement act) ||
                !act.TryGetProperty("type", out JsonElement actType) ||
                !string.Equals(actType.GetString(), "block", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!el.TryGetProperty("condition", out JsonElement cond)) return;

            string? urlPat = cond.TryGetProperty("urlFilter", out JsonElement uf) ? uf.GetString() : null;
            string? regPat = cond.TryGetProperty("regexFilter", out JsonElement rf) ? rf.GetString() : null;
            // WebKit if-domain scopes the top page. DNR requestDomains scopes the resource.
            foreach (var property in cond.EnumerateObject())
                if (property.Name is not ("urlFilter" or "regexFilter" or "initiatorDomains" or "excludedInitiatorDomains"
                    or "domains" or "excludedDomains" or "requestDomains" or "resourceTypes" or "domainType"
                    or "isUrlFilterCaseSensitive")) return;
            string[]? ifDom = ReadDomList(cond, "initiatorDomains", "domains");
            string[]? noDom = ReadDomList(cond, "excludedInitiatorDomains", "excludedDomains");
            if (ifDom != null && noDom != null || noDom?.Length > 64) return;
            if (ifDom != null && ifDom.Length > 64) return;

            bool caseSens = cond.TryGetProperty("isUrlFilterCaseSensitive", out var sensitive) && sensitive.ValueKind == JsonValueKind.True;
            string[]? resTypes = MapResTypes(cond);
            if (resTypes == null && cond.TryGetProperty("resourceTypes", out _)) return;
            string[]? loadType = null;
            if (cond.TryGetProperty("domainType", out JsonElement dt))
            {
                string? dv = dt.GetString();
                if (dv == "thirdParty") loadType = new[] { "third-party" };
                else if (dv == "firstParty") loadType = new[] { "first-party" };
            }

            // EXPAND MULTI-HOST REQUESTDOMAINS ARRAYS USED BY MV3 ADBLOCKERS.
            if (cond.TryGetProperty("requestDomains", out var hosts))
            {
                if (hosts.ValueKind != JsonValueKind.Array || urlPat != null || regPat != null) return;
                foreach (JsonElement hEl in hosts.EnumerateArray())
                {
                    if (outList.Count >= MaxRules) break;
                    if (hEl.GetString() is not string dom || !System.Text.RegularExpressions.Regex.IsMatch(dom, @"^[A-Za-z0-9.-]+$"))
                        continue;
                    string wk = ConvertUrlFilter("||" + dom + "^");
                    if (string.IsNullOrEmpty(wk) || wk.Contains('|')) continue;
                    outList.Add(BuildRule(wk, ifDom, noDom, caseSens, resTypes, loadType));
                }
                return;
            }

            string wkUrl;
            if (!string.IsNullOrEmpty(urlPat))
            {
                wkUrl = ConvertUrlFilter(urlPat);
            }
            else if (!string.IsNullOrEmpty(regPat) && IsAscii(regPat) && !regPat.Contains('|'))
            {
                wkUrl = regPat;
            }
            else if (ifDom != null && ifDom.Length > 0)
            {
                wkUrl = "^https?://";
            }
            else
            {
                return;
            }

            if (string.IsNullOrEmpty(wkUrl) || wkUrl.Contains('|') || (wkUrl == ".*" && (ifDom == null || ifDom.Length == 0)))
                return;

            outList.Add(BuildRule(wkUrl, ifDom, noDom, caseSens, resTypes, loadType));
        }

        private static Dictionary<string, object> BuildRule(
            string wkUrl,
            string[]? ifDom,
            string[]? noDom,
            bool caseSens,
            string[]? resTypes,
            string[]? loadType)
        {
            var trig = new Dictionary<string, object> { ["url-filter"] = wkUrl };
            if (ifDom != null && ifDom.Length > 0) trig["if-domain"] = ifDom;
            else if (noDom != null && noDom.Length > 0) trig["unless-domain"] = noDom;
            if (caseSens) trig["url-filter-is-case-sensitive"] = true;
            if (resTypes != null && resTypes.Length > 0) trig["resource-type"] = resTypes;
            if (loadType != null) trig["load-type"] = loadType;
            return new Dictionary<string, object>
            {
                ["trigger"] = trig,
                ["action"] = new Dictionary<string, object> { ["type"] = "block" }
            };
        }

        private static string ConvertUrlFilter(string pat)
        {
            if (!IsAscii(pat)) return string.Empty;
            var sb = new StringBuilder(pat.Length + 24);
            int idx = 0;

            if (pat.StartsWith("||", StringComparison.Ordinal))
            {
                _ = sb.Append(@"^https?://([a-z0-9-]+\.)*");
                idx = 2;
            }
            else if (pat.StartsWith("|", StringComparison.Ordinal))
            {
                _ = sb.Append('^');
                idx = 1;
            }

            bool endAnchor = pat.EndsWith("|", StringComparison.Ordinal) && pat.Length > idx + 1;
            int endIdx = endAnchor ? pat.Length - 1 : pat.Length;

            for (int i = idx; i < endIdx; i++)
            {
                char ch = pat[i];
                if (ch == '|') return string.Empty;
                if (ch == '*') _ = sb.Append(".*");
                else if (ch == '^') _ = sb.Append("[^a-zA-Z0-9_.%-]");
                else if (".+?()[]{}\\$".IndexOf(ch) >= 0) _ = sb.Append('\\').Append(ch);
                else _ = sb.Append(ch);
            }

            if (endAnchor) _ = sb.Append('$');
            return sb.ToString();
        }

        private static string[]? ReadDomList(JsonElement cond, string k1, string k2)
        {
            var set = new List<string>();
            AddDomProp(cond, k1, set);
            if (set.Count == 0) AddDomProp(cond, k2, set);
            return set.Count == 0 ? null : set.ToArray();
        }

        private static void AddDomProp(JsonElement cond, string key, List<string> list)
        {
            if (!cond.TryGetProperty(key, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array) return;
            foreach (JsonElement el in arr.EnumerateArray())
            {
                string? d = el.GetString()?.Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(d) && IsAscii(d))
                    list.Add(d.StartsWith('*') ? d : $"*{d}");
            }
        }

        private static string[]? MapResTypes(JsonElement cond)
        {
            if (!cond.TryGetProperty("resourceTypes", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array) return null;
            var res = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement el in arr.EnumerateArray())
            {
                string? mapped = el.GetString() switch
                {
                    "script" => "script",
                    "image" => "image",
                    "stylesheet" => "style-sheet",
                    "font" => "font",
                    "media" => "media",
                    "xmlhttprequest" or "fetch" or "other" or "ping" or "websocket" => "raw",
                    "main_frame" or "sub_frame" => "document",
                    _ => null
                };
                if (mapped != null) _ = res.Add(mapped);
            }
            if (res.Count == 0) return null;
            var arrOut = new string[res.Count];
            res.CopyTo(arrOut);
            return arrOut;
        }

        private static bool IsAscii(string s)
        {
            foreach (char ch in s)
            {
                if (ch < 0x20 || ch > 0x7E) return false;
            }
            return true;
        }
    }
}
