using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The story's captions, bottom centre: who speaks, in their own colour, then the line.</summary>
    public partial class GameHUD
    {
        const float CaptionSize = 27, SmallCaption = 20, CaptionWide = 700;                          // 700 keeps clear of the small map and the speedometer at 1280 across
        static readonly Color Muted = new Color32(146, 66, 64, 255);              // the script's colour for everybody else

        static Color Voice(string speaker) => speaker == "The Mayor" ? Ui.Teal : speaker == "Otto" ? Ui.River
            : speaker == "CamBot" || speaker.StartsWith("Camera") ? Ui.Red : Muted;

        /// <summary>True when something of the story's is where the campaign's notes go.</summary>
        bool DrawStory(float sw, float sh)
        {
            float bottom = sh - 36;
            bool line = StoryTalk.Text.Length > 0;
            bool under = StoryTalk.Above.Length > 0;
            if (line) bottom = DrawCaption(sw, bottom, StoryTalk.Speaker, StoryTalk.Text, under ? SmallCaption : CaptionSize) - 10;
            if (under) bottom = DrawCaption(sw, bottom, StoryTalk.AboveSpeaker, StoryTalk.Above, CaptionSize) - 10;
            if (StoryTalk.Dots != null) DrawCaption(sw, bottom, StoryTalk.Dots, "...", CaptionSize);
            return line || StoryTalk.Dots != null;
        }

        /// <summary>One sign standing on bottom. Returns its top.</summary>
        float DrawCaption(float sw, float bottom, string speaker, string text, float size)
        {
            string said = $"<color={Ui.Tag(Voice(speaker))}><b>{speaker}</b></color>   {text}";
            float wide = Mathf.Min(Ui.Width(said, size) + 4, CaptionWide), high = Ui.Height(said, size, wide);
            var box = new Rect(sw / 2 - wide / 2 - 26, bottom - high - 30, wide + 52, high + 30);
            Ui.Sign(box);
            Ui.Text(new Rect(box.x + 26, box.y + 11, wide, high), said, size, Ui.Navy, TextAnchor.MiddleCenter, false, true);
            return box.y;
        }
    }
}
