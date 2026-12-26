using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// The look of everything on the screen, taken from the project's own billboard: cream signs with a river and grass stripe,
    /// navy condensed letters, sun yellow for what is worth getting, red only for danger and the rival.
    /// Measures are in a screen 900 high (GameMenu.Scale); letters are drawn at the screen's true size, so they stay sharp in 4K.
    /// </summary>
    public static class Ui
    {
        public static readonly Color Navy = new Color32(18, 48, 90, 255), Cream = new Color32(255, 249, 234, 255),
            River = new Color32(47, 134, 171, 255), Teal = new Color32(45, 104, 126, 255), Sun = new Color32(247, 174, 51, 255),
            Green = new Color32(109, 167, 68, 255), Red = new Color32(224, 69, 47, 255), Night = new Color32(10, 28, 54, 255);

        public const float Small = 20, Body = 24, Large = 40;                     // letter sizes; 20 is the least that reads easily at 1080p

        static Font plain, bold;
        static readonly Dictionary<(int, bool, bool, TextAnchor), GUIStyle> styles = new();
        static readonly GUIContent content = new();
        static Texture2D dot, edge, arrow;

        static float Scale => GameMenu.Scale;
        static Rect Real(Rect r) => new Rect(r.x * Scale, r.y * Scale, r.width * Scale, r.height * Scale);
        public static Color Fade(Color c, float a) => new Color(c.r, c.g, c.b, c.a * a);

        static GUIStyle Style(float size, bool heavy, bool wrap, TextAnchor at)
        {
            var key = (Mathf.Max(8, Mathf.RoundToInt(size * Scale)), heavy, wrap, at);
            if (styles.TryGetValue(key, out var s)) return s;
            if (!plain) plain = Resources.Load<Font>("UI/BarlowCondensed-SemiBold");
            if (!bold) bold = Resources.Load<Font>("UI/BarlowCondensed-Bold");
            if (styles.Count > 200) styles.Clear();                               // the window was dragged through many sizes
            return styles[key] = new GUIStyle { font = heavy ? bold : plain, fontSize = key.Item1, wordWrap = wrap, richText = true, alignment = at, clipping = TextClipping.Overflow };
        }

        // Unity draws letters darker than the colour asked for when the game works in linear light; shapes come out right
        static Color Ink(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.gamma : c;
        /// <summary>A colour for a <color> tag inside a text.</summary>
        public static string Tag(Color c) => "#" + ColorUtility.ToHtmlStringRGB(Ink(c));

        public static float Width(string text, float size, bool heavy = false)
        {
            content.text = text;
            return Style(size, heavy, false, TextAnchor.MiddleLeft).CalcSize(content).x / Scale;
        }

        public static float Height(string text, float size, float width)
        {
            content.text = text;
            return Style(size, false, true, TextAnchor.MiddleCenter).CalcHeight(content, width * Scale) / Scale;
        }

        /// <summary>Letters on a sign.</summary>
        public static void Text(Rect at, string text, float size, Color ink, TextAnchor anchor = TextAnchor.MiddleLeft, bool heavy = false, bool wrap = false)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            var style = Style(size, heavy, wrap, anchor);
            style.normal.textColor = Ink(ink);
            GUI.Label(Real(at), text, style);
            GUI.matrix = matrix;
        }

        /// <summary>Letters straight on the city, with a dark edge so that they read on snow white concrete too. No colour tags in these.</summary>
        public static void Over(Rect at, string text, float size, Color ink, TextAnchor anchor = TextAnchor.MiddleLeft, bool heavy = true)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            var style = Style(size, heavy, false, anchor);
            var r = Real(at);
            float far = Mathf.Max(1.2f, size * .055f * Scale);
            foreach (var (reach, dark) in new[] { (2f, .16f), (1f, .5f) })
            {
                style.normal.textColor = Ink(Fade(Night, dark * ink.a));
                for (int i = 0; i < 8; i++)
                {
                    float a = i * Mathf.PI / 4;
                    GUI.Label(new Rect(r.x + Mathf.Cos(a) * far * reach, r.y + (Mathf.Sin(a) + .3f) * far * reach, r.width, r.height), text, style);
                }
            }
            style.normal.textColor = Ink(ink);
            GUI.Label(r, text, style);
            GUI.matrix = matrix;
        }

        /// <summary>A filled shape with round corners: top left, top right, bottom right, bottom left.</summary>
        public static void Round(Rect at, Color c, Vector4 corners, float line = 0)
        {
            if (Event.current.type != EventType.Repaint) return;
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            GUI.DrawTexture(Real(at), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, c, Vector4.one * line * Scale, corners * Scale);
            GUI.matrix = matrix;
        }
        public static void Round(Rect at, Color c, float corner, float line = 0) => Round(at, c, Vector4.one * corner, line);

        /// <summary>A cream sign with the billboard's stripe along the bottom.</summary>
        public static void Sign(Rect at, float alpha = 1)
        {
            for (int i = 3; i > 0; i--) Round(new Rect(at.x - i, at.y - i + 2, at.width + i * 2, at.height + i * 2), Fade(Night, .1f * alpha), 7 + i);
            var top = new Vector4(7, 7, 0, 0);
            Round(at, Fade(Green, alpha), 7);
            Round(new Rect(at.x, at.y, at.width, at.height - 3.5f), Fade(River, alpha), top);
            Round(new Rect(at.x, at.y, at.width, at.height - 6.5f), Fade(Cream, alpha), top);
        }

        public static void Bar(Rect at, float share, Color ink)
        {
            share = Mathf.Clamp01(share);
            Round(at, Fade(Night, .7f), at.height / 2);
            float wide = at.width * share;
            if (wide >= 1) Round(new Rect(at.x, at.y, wide, at.height), ink, Mathf.Min(wide, at.height) / 2);
        }

        public static float KeyWidth(string key, float size = Body) => Mathf.Max(size * 1.35f, Width(key, size, true) + size * .75f);

        /// <summary>A key to press.</summary>
        public static void Key(float x, float middle, string key, float size = Body, bool dark = false)
        {
            float w = KeyWidth(key, size), h = size * 1.35f;
            var at = new Rect(x, middle - h / 2, w, h);
            Round(new Rect(at.x, at.y + 2.5f, w, h), dark ? Night : Teal, 5);
            Round(at, dark ? Navy : Cream, 5);
            Text(at, key, size, dark ? Cream : Navy, TextAnchor.MiddleCenter, true);
        }

        /// <summary>A key and a word or two, round the middle x.</summary>
        public static void Prompt(float x, float middle, string key, string what)
        {
            float k = KeyWidth(key), gap = string.IsNullOrEmpty(what) ? 0 : 10, w = k + gap + (gap > 0 ? Width(what, Body, true) : 0);
            Key(x - w / 2, middle, key);
            if (gap > 0) Over(new Rect(x - w / 2 + k + gap, middle - 16, w, 32), what, Body, Cream);
        }

        // "SPACE  Jump the gap" is a key and what it does
        static bool Split(string text, out string key, out string rest)
        {
            key = null; rest = text;
            int gap = text.IndexOf("  ", System.StringComparison.Ordinal);
            if (gap < 1 || gap > 14) return false;
            foreach (char c in text.Substring(0, gap)) if (char.IsLower(c)) return false;
            key = text.Substring(0, gap); rest = text.Substring(gap).Trim();
            return true;
        }
        static string Named(string key) => key.Length < 2 ? key : key[0] + key.Substring(1).ToLowerInvariant();

        public static float LineWidth(string text, float size, bool heavy)
            => Split(text, out var key, out var rest) ? KeyWidth(Named(key), size) + 10 + Width(rest, size, heavy) : Width(text, size, heavy);

        /// <summary>A line on a sign, with its key drawn as a key.</summary>
        public static void Line(float x, float middle, string text, float size, Color ink, bool heavy)
        {
            if (Split(text, out var key, out var rest)) { key = Named(key); Key(x, middle, key, size, true); x += KeyWidth(key, size) + 10; }
            Text(new Rect(x, middle - size, 1200, size * 2), rest, size, ink, TextAnchor.MiddleLeft, heavy);
        }

        public static void Diamond(float x, float y, Color ink, float size = 9)
        {
            Turned(x, y, size + 2.5f, 45, Fade(Night, ink.a));
            Turned(x, y, size, 45, ink);
        }
        static void Turned(float x, float y, float half, float angle, Color c)
        {
            var matrix = GUI.matrix;
            half *= .72f;
            GUI.matrix = matrix * Matrix4x4.Translate(new Vector3(x, y)) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, angle));
            GameHUD.DrawRect(new Rect(-half, -half, half * 2, half * 2), c);
            GUI.matrix = matrix;
        }

        public static void Dot(float x, float y, Color ink, float half = 5, Color? rim = null)
        {
            if (!dot) dot = Paint(64, 64, (u, v) => Mathf.Clamp01((1 - new Vector2(u * 2 - 1, v * 2 - 1).magnitude) * 24));
            Tint(new Rect(x - half - 1.5f, y - half - 1.5f, half * 2 + 3, half * 2 + 3), dot, rim ?? Night);
            Tint(new Rect(x - half, y - half, half * 2, half * 2), dot, ink);
        }

        /// <summary>You, on a map.</summary>
        public static void Arrow(Vector2 at, float yaw, float half)
        {
            if (!arrow) arrow = Paint(96, 96, (u, v) =>
            {
                float x = Mathf.Abs(u * 2 - 1), y = v * 2 - 1;
                return Mathf.Clamp01(Mathf.Min((.9f - y) * .42f - x, y + .8f - (.62f - x) * .45f) * 40);
            });
            var matrix = GUI.matrix;
            GUI.matrix = matrix * Matrix4x4.Translate(at) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, yaw));
            foreach (var (h, c) in new[] { (half + 3, Night), (half, Cream) }) Tint(new Rect(-h, -h, h * 2, h * 2), arrow, c);
            GUI.matrix = matrix;
        }

        /// <summary>The edges of the screen, clear in the middle: you are being hurt.</summary>
        public static void Edges(float sw, float sh, Color c)
        {
            if (!edge) edge = Paint(160, 90, (u, v) =>
            {
                float d = new Vector2((u * 2 - 1) * .85f, (v * 2 - 1) * .85f).magnitude;
                return Mathf.Pow(Mathf.Clamp01((d - .55f) / .65f), 1.6f);
            });
            Tint(new Rect(0, 0, sw, sh), edge, c);
        }

        static void Tint(Rect at, Texture2D t, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(at, t);
            GUI.color = Color.white;
        }

        static Texture2D Paint(int w, int h, System.Func<float, float, float> alpha)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = new Color(1, 1, 1, alpha((x + .5f) / w, (y + .5f) / h));
            t.SetPixels(px);
            t.Apply(false, true);
            return t;
        }

        /// <summary>"RIVAL DEVELOPER" as "Rival developer".</summary>
        public static string Calm(string shout) => string.IsNullOrEmpty(shout) || shout.Length < 2 ? shout : char.ToUpperInvariant(shout[0]) + shout.Substring(1).ToLowerInvariant();

        /// <summary>"QUAKER OATS" as "Quaker Oats".</summary>
        public static string Place(string shout)
        {
            if (string.IsNullOrEmpty(shout)) return shout;
            var words = shout.Split(' ');
            for (int i = 0; i < words.Length; i++)
                words[i] = words[i] == "AI" ? "AI" : words[i] == "OF" ? "of" : words[i] == "CAMBOT" ? "CamBot" : Calm(words[i]);
            return string.Join(" ", words);
        }

        // ---------------------------------------------------------------- Hints that go away
        const int Lessons = 5;                                                    // times a hint is shown, ever
        static readonly Dictionary<string, (int count, float last)> taught = new();

        /// <summary>True while this hint is still worth showing: the first few times it applies, then never again.</summary>
        public static bool Teach(string what)
        {
            if (!taught.TryGetValue(what, out var t)) t = (PlayerPrefs.GetInt("Hint_" + what, 0), -99);
            if (Time.unscaledTime > t.last + 3)
            {
                if (t.count >= Lessons) { taught[what] = t; return false; }
                PlayerPrefs.SetInt("Hint_" + what, ++t.count);
            }
            t.last = Time.unscaledTime;
            taught[what] = t;
            return true;
        }
    }
}
