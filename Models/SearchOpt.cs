using System;
using System.Collections.Generic;

namespace OrionCE.Models
{
    public sealed record SearchOpt(string Id, string Name, string Template, string Tag)
    {
        // GOOGLE, BING, AND CURATED PRIVACY SEARCH ENGINES
        public static IReadOnlyList<SearchOpt> All { get; } = new[]
        {
            new SearchOpt("google", "Google", "https://www.google.com/search?q={0}", "Estándar"),
            new SearchOpt("bing", "Bing", "https://www.bing.com/search?q={0}", "Estándar"),
            new SearchOpt("ddg", "DuckDuckGo", "https://duckduckgo.com/?q={0}", "Privacidad"),
            new SearchOpt("sp", "Startpage", "https://www.startpage.com/sp/search?query={0}", "Privacidad"),
            new SearchOpt("brave", "Brave Search", "https://search.brave.com/search?q={0}", "Privacidad")
        };

        public static SearchOpt Find(string? id)
        {
            foreach (SearchOpt opt in All)
            {
                if (string.Equals(opt.Id, id, StringComparison.OrdinalIgnoreCase))
                    return opt;
            }
            return All[0];
        }

        public string BuildUrl(string query)
        {
            return string.Format(Template, Uri.EscapeDataString(query));
        }

        public override string ToString() => Name;
    }
}
