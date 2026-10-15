using UnityEngine;

namespace Aqua.Core
{
    // Shared screen geometry keeps the rendered HUD and world-input shielding aligned.
    public static class AquaHudLayout
    {
        public static float Scale => Mathf.Min(1.25f, Mathf.Min(Screen.width / 1280f, Screen.height / 720f));
        public static Rect StatusPanel => new Rect(12 * Scale, 12 * Scale, 206 * Scale, 170 * Scale);
        public static Rect MapPanel => new Rect(Screen.width - 258 * Scale, 12 * Scale, 246 * Scale, 248 * Scale);
        public static Rect InformationPanel => new Rect(12 * Scale, Screen.height - 116 * Scale,
            Mathf.Min(580 * Scale, CommandPanel.x - 24 * Scale), 104 * Scale);
        // Station details sit beside the status HUD, leaving the player's center view clear.
        public static Rect FacilityPanel => new Rect(12 * Scale, StatusPanel.yMax + 12 * Scale,
            390 * Scale, 396 * Scale);
        public static Rect InspectionToggle => new Rect(MapPanel.x, MapPanel.yMax + 8 * Scale, MapPanel.width, 28 * Scale);
        public static Rect InspectionPanel => new Rect(Mathf.Max(12 * Scale, MapPanel.x - 408 * Scale),
            Mathf.Clamp(MapPanel.y, 12 * Scale, Screen.height - 372f), 396f, 360f);
        public static Rect CommandPanel => new Rect(Screen.width - 318 * Scale, Screen.height - 228 * Scale, 306 * Scale, 216 * Scale);
        public static Rect CommandButton(int index)
        {
            var panel = CommandPanel;
            return new Rect(panel.x + (10 + index % 3 * 98) * Scale, panel.y + (10 + index / 3 * 66) * Scale, 88 * Scale, 60 * Scale);
        }
        public static Rect SurvivalPanel => new Rect(Screen.width - 318 * Scale, Screen.height - 102 * Scale, 306 * Scale, 90 * Scale);
        public static Rect SurvivalButton(int index)
        {
            var panel = SurvivalPanel;
            return new Rect(panel.x + (10 + index * 98) * Scale, panel.y + 10 * Scale, 88 * Scale, 68 * Scale);
        }
        public static bool IsHudPoint(Vector2 point) => StatusPanel.Contains(point) || MapPanel.Contains(point) ||
            CommandPanel.Contains(point) || SurvivalPanel.Contains(point);
    }
}
