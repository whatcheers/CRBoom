using System.Collections.Generic;
using UnityEngine;

namespace CedarRally
{
    /// <summary>The campaign's words, from Resources/Campaign/campaign_lines.txt: key|speaker|text. A missing key is logged and shows nothing.</summary>
    static class CampaignText
    {
        static Dictionary<string, (string speaker, string text)> lines;

        static Dictionary<string, (string speaker, string text)> Lines
        {
            get
            {
                if (lines != null) return lines;
                lines = new();
                var file = Resources.Load<TextAsset>("Campaign/campaign_lines");
                if (!file) return lines;
                foreach (var row in file.text.Split('\n'))
                {
                    var p = row.Trim().Split(new[] { '|' }, 3);
                    if (p.Length == 3 && !p[0].StartsWith("#")) lines[p[0]] = (p[1], p[2]);
                }
                return lines;
            }
        }

        public static bool Has(string key) => Lines.ContainsKey(key);
        public static string Speaker(string key) => Lines.TryGetValue(key, out var x) ? x.speaker : "";

        /// <summary>The line, with its speaker in front where it has one.</summary>
        public static string T(string key, params object[] with)
        {
            if (!Lines.TryGetValue(key, out var x)) { Debug.LogWarning("CAMPAIGN missing text key " + key); return ""; }
            string text = with.Length > 0 ? string.Format(x.text, with) : x.text;
            return x.speaker.Length > 0 ? $"{x.speaker}: {text}" : text;
        }

        /// <summary>name_1, name_2 and so on, for as long as they go.</summary>
        public static IEnumerable<string> Numbered(string name)
        {
            for (int i = 1; Has($"{name}_{i}"); i++) yield return $"{name}_{i}";
        }
    }
}
