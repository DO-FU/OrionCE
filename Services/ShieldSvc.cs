using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;
using OrionCE.Bridge;
using OrionCE.Core;

namespace OrionCE.Services
{
    public sealed class ShieldSvc : IDisposable
    {
        private readonly HttpClient http;
        private readonly string rulesPath;
        private readonly HashSet<string> popHosts = new(StringComparer.OrdinalIgnoreCase);
        private const int MaxRules = 15000;

        private static readonly string[] ListUrls =
        {
            "https://easylist.to/easylist/easylist.txt",
            "https://filters.adtidy.org/extension/ublock/filters/2.txt",
            "https://ublockorigin.github.io/uAssets/filters/filters.txt",
            "https://easylist.to/easylist/easyprivacy.txt"
        };

        private static readonly string[] CoreAdHosts =
        {
            "doubleclick.net", "googlesyndication.com", "googleadservices.com",
            "pagead2.googlesyndication.com", "adservice.google.com", "tpc.googlesyndication.com",
            "ads.youtube.com", "imasdk.googleapis.com", "google-analytics.com",
            "googletagmanager.com", "adnxs.com", "adsafeprotected.com",
            "scorecardresearch.com", "criteo.com", "criteo.net", "pubmatic.com",
            "rubiconproject.com", "openx.net", "amazon-adsystem.com", "casalemedia.com",
            "advertising.com", "adform.net", "smartadserver.com", "bidswitch.net",
            "sharethrough.com", "triplelift.com", "yieldmo.com", "33across.com",
            "indexww.com", "lijit.com", "spotxchange.com", "teads.tv", "zedo.com",
            "taboola.com", "outbrain.com", "mgid.com", "revcontent.com",
            "quantserve.com", "hotjar.com", "fullstory.com", "mixpanel.com",
            "segment.io", "amplitude.com", "clarity.ms", "moatads.com",
            "doubleverify.com", "chartbeat.com", "bam.nr-data.net",
            "popads.net", "popcash.net", "propellerads.com", "adsterra.com",
            "monetag.com", "exoclick.com", "clickadu.com", "hilltopads.net",
            "juicyads.com", "trafficjunky.net", "admaven.com", "onclkds.com",
            "acscdn.com", "alwingulla.com", "glizaufa.net",
            "bescornsummas.cyou", "s8ey.com", "w1fky.com", "m1rs.com"
        };

        private static readonly string[] PopSubstrs =
        {
            "/afu.php", "zoneid=", "clickid=", "bescornsummas",
            "s8ey.com", "w1fky.com", "m1rs.com", "popads.", "popcash.",
            "propellerads.", "adsterra.", "exoclick.", "clickadu.",
            "hilltopads.", "alwingulla.", "onclkds.", "doubleclick.net",
            "googleadservices.com", ".cyou/"
        };

        public int RuleCount { get; private set; }
        public string LastStatus { get; private set; } = "Shield listo";

        public ShieldSvc()
        {
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(ThemeSvc.DefUa);
            string dir = Path.Combine(PortableEnv.DataDir, "ContentRules");
            _ = Directory.CreateDirectory(dir);
            rulesPath = Path.Combine(dir, "shield_lists.json");
            SeedCoreHosts();
        }

        private void SeedCoreHosts()
        {
            popHosts.Clear();
            foreach (string h in CoreAdHosts)
                _ = popHosts.Add(h);
        }

        public void Apply(bool enabled)
        {
            string json = LoadOrBuildJson(out int cnt);
            RuleCount = cnt;
            NativeApi.ApplyContentRules("orionce-shield", enabled ? json : string.Empty, enabled ? 1 : 0);
            LastStatus = enabled
                ? $"Activo: {cnt} reglas bloqueando anuncios y rastreadores"
                : "Desactivado por el usuario";
            Program.Log($"SHIELD APPLY: ENABLED={enabled} RULES={cnt}");
        }

        public bool ShouldBlockPopup(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            {
                string host = uri.Host;
                if (host.EndsWith(".cyou", StringComparison.OrdinalIgnoreCase))
                    return true;
                foreach (string bad in popHosts)
                {
                    if (host.Equals(bad, StringComparison.OrdinalIgnoreCase)
                        || host.EndsWith("." + bad, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

            foreach (string pat in PopSubstrs)
            {
                if (url.Contains(pat, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public async Task<(bool Ok, string Msg)> UpdateListsAsync(bool enabled, Dispatcher disp)
        {
            try
            {
                List<Dictionary<string, object>> rules = BuildCoreRuleObjects();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string h in CoreAdHosts) _ = seen.Add("net:" + h);

                var newHosts = new HashSet<string>(CoreAdHosts, StringComparer.OrdinalIgnoreCase);
                int fetched = 0;
                int baseCount = rules.Count;
                int perList = Math.Max(1000, (MaxRules - baseCount) / ListUrls.Length);

                for (int i = 0; i < ListUrls.Length; i++)
                {
                    if (rules.Count >= MaxRules) break;
                    string listUrl = ListUrls[i];
                    int listCap = i == ListUrls.Length - 1 ? MaxRules : Math.Min(MaxRules, rules.Count + perList);
                    try
                    {
                        string raw = await http.GetStringAsync(listUrl);
                        fetched++;
                        ParseFilterList(raw, rules, seen, newHosts, listCap);
                    }
                    catch (Exception ex)
                    {
                        Program.Log($"SHIELD FETCH ERR ({listUrl}): {ex.Message}");
                    }
                }

                string json = JsonSerializer.Serialize(rules);
                await File.WriteAllTextAsync(rulesPath, json);

                await disp.InvokeAsync(() =>
                {
                    popHosts.Clear();
                    foreach (string h in newHosts) _ = popHosts.Add(h);
                    RuleCount = rules.Count;
                    NativeApi.ApplyContentRules("orionce-shield", enabled ? json : string.Empty, enabled ? 1 : 0);
                    LastStatus = $"Listas actualizadas ({fetched}/{ListUrls.Length}): {rules.Count} reglas activas";
                });

                Program.Log($"SHIELD UPDATED: {rules.Count} RULES");
                return (true, LastStatus);
            }
            catch (Exception ex)
            {
                LastStatus = $"Error al actualizar listas: {ex.Message}";
                return (false, LastStatus);
            }
        }

        private string LoadOrBuildJson(out int count)
        {
            if (File.Exists(rulesPath))
            {
                try
                {
                    string json = File.ReadAllText(rulesPath);
                    using JsonDocument doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        count = doc.RootElement.GetArrayLength();
                        if (count > 0) return json;
                    }
                }
                catch
                {
                    // FALL BACK TO CORE BUNDLED RULES ON CORRUPT CACHE
                }
            }

            List<Dictionary<string, object>> core = BuildCoreRuleObjects();
            count = core.Count;
            return JsonSerializer.Serialize(core);
        }

        private static List<Dictionary<string, object>> BuildCoreRuleObjects()
        {
            var list = new List<Dictionary<string, object>>(128);
            foreach (string h in CoreAdHosts)
            {
                string esc = Regex.Escape(h);
                list.Add(MakeBlockRule($"^https?://([^/]+\\.)?{esc}[/:?]"));
                list.Add(MakeBlockRule($"^https?://([^/]+\\.)?{esc}$"));
            }

            string[] pathRegexes =
            {
                "^https?://[^/]+/afu\\.php",
                "^https?://[^/]+/cx/.*zoneid=",
                "^https?://[^/]+/.*zoneid=",
                "^https?://[^/]+/.*clickid=",
                "^https?://[^/]+/.*popunder=",
                "^https?://([^/]+\\.)?s\\.click\\.aliexpress\\.com/",
                "^https?://([^/]+\\.)?youtube\\.com/api/stats/ads",
                "^https?://([^/]+\\.)?youtube\\.com/pagead/",
                "^https?://([^/]+\\.)?youtube\\.com/ptracking",
                "^https?://([^/]+\\.)?youtube\\.com/get_midroll_",
                "^https?://[^/]+/pagead/",
                "^https?://[^/]+/doubleclick/"
            };
            foreach (string pr in pathRegexes)
                list.Add(MakeBlockRule(pr));

            string[] selectors =
            {
                ".adsbygoogle", "ins.adsbygoogle", "[id^=\"div-gpt-ad\"]",
                "[class*=\"ad-banner\"]", "[class*=\"ad_banner\"]",
                "[id*=\"popunder\"]", ".sponsored-ad",
                "ytd-ad-slot-renderer", "ytd-in-feed-ad-layout-renderer",
                "ytd-banner-promo-renderer", "ytd-promoted-sparkles-web-renderer",
                "ytd-display-ad-renderer", "ytd-companion-slot-renderer",
                "ytd-action-companion-ad-renderer", "ytd-promoted-video-renderer",
                "ytd-merch-shelf-renderer", "#offer-module",
                "ytd-engagement-panel-section-list-renderer[target-id=\"engagement-panel-ads\"]",
                ".ytp-ad-overlay-container", "#masthead-ad", "#player-ads"
            };
            foreach (string sel in selectors)
                list.Add(MakeCssRule(".*", sel));

            return list;
        }

        private static bool IsAsciiText(string s)
        {
            foreach (char ch in s)
                if (ch < 0x20 || ch > 0x7E) return false;
            return true;
        }

        private static void ParseFilterList(
            string raw,
            List<Dictionary<string, object>> rules,
            HashSet<string> seen,
            HashSet<string> hosts,
            int maxLimit)
        {
            using var rdr = new StringReader(raw);
            string? line;
            while ((line = rdr.ReadLine()) != null)
            {
                if (rules.Count >= maxLimit) break;
                string ln = line.Trim();
                if (ln.Length < 4 || ln[0] == '!' || ln[0] == '[' || ln.StartsWith("@@")) continue;
                if (ln.Contains("#@#") || ln.Contains("#?#") || ln.Contains("#$#") || ln.Contains("+js(")) continue;

                int cosIdx = ln.IndexOf("##", StringComparison.Ordinal);
                if (cosIdx >= 0)
                {
                    string domPart = ln[..cosIdx].Trim();
                    string sel = ln[(cosIdx + 2)..].Trim();
                    if (string.IsNullOrEmpty(sel) || !IsAsciiText(sel)
                        || sel.Contains(":has") || sel.Contains(":is(") || sel.Contains(":where(")
                        || sel.Contains(":-abp-") || sel.Contains("::") || sel.Contains('\\')
                        || !seen.Add("css:" + ln))
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(domPart))
                    {
                        rules.Add(MakeCssRule(".*", sel));
                    }
                    else
                    {
                        string dom = domPart.Split(',')[0].Trim().TrimStart('~');
                        if (dom.Length >= 4 && IsAsciiText(dom) && !dom.Contains('*') && !dom.Contains('|'))
                            rules.Add(MakeCssRule($"^https?://([^/]+\\.)?{Regex.Escape(dom)}[/:?]", sel));
                    }
                    continue;
                }

                if (ln.StartsWith("||"))
                {
                    int optIdx = ln.IndexOf('$');
                    string core = optIdx > 2 ? ln[2..optIdx] : ln[2..];
                    string opts = optIdx > 2 ? ln[(optIdx + 1)..] : string.Empty;

                    // SKIP RULES WITH DOMAIN-SCOPED OR UNSUPPORTED MODIFIERS TO AVOID OVERBLOCKING.
                    bool thirdOnly = false;
                    if (opts.Length > 0)
                    {
                        bool skipRule = false;
                        foreach (string tok in opts.Split(','))
                        {
                            string t = tok.Trim().ToLowerInvariant();
                            if (t is "third-party" or "3p") thirdOnly = true;
                            else if (t is "script" or "image" or "stylesheet" or "xmlhttprequest" or "subdocument" or "media" or "other") continue;
                            else { skipRule = true; break; }
                        }
                        if (skipRule) continue;
                    }

                    core = core.TrimEnd('^', '|', '*');
                    if (!IsAsciiText(core) || core.Contains('|') || core.Contains('(') || core.Contains('{')) continue;
                    int slash = core.IndexOf('/');
                    string host = slash >= 0 ? core[..slash] : core;
                    if (host.Length < 4 || host.Contains('*') || !host.Contains('.')) continue;
                    if (!seen.Add("net:" + core + (thirdOnly ? "|3p" : ""))) continue;

                    if (slash < 0 && !thirdOnly) _ = hosts.Add(host);
                    string pat = slash >= 0
                        ? $"^https?://([^/]+\\.)?{Regex.Escape(host)}{Regex.Escape(core[slash..]).Replace("\\*", ".*")}"
                        : $"^https?://([^/]+\\.)?{Regex.Escape(host)}[/:?]";
                    rules.Add(MakeBlockRule(pat, thirdOnly));
                }
            }
        }

        private static Dictionary<string, object> MakeBlockRule(string urlFilter, bool thirdParty = false)
        {
            var trig = new Dictionary<string, object> { ["url-filter"] = urlFilter };
            if (thirdParty) trig["load-type"] = new[] { "third-party" };
            return new Dictionary<string, object>
            {
                ["trigger"] = trig,
                ["action"] = new Dictionary<string, object> { ["type"] = "block" }
            };
        }

        private static Dictionary<string, object> MakeCssRule(string urlFilter, string selector) =>
            new()
            {
                ["trigger"] = new Dictionary<string, object> { ["url-filter"] = urlFilter },
                ["action"] = new Dictionary<string, object> { ["type"] = "css-display-none", ["selector"] = selector }
            };

        public void Dispose()
        {
            http.Dispose();
        }
    }
}
