using Aqua.Core;
using Aqua.S1;
using Aqua.S3;
using Aqua.S4;
using Aqua.S2;
using UnityEngine.InputSystem;
using UnityEngine;

namespace Aqua.Presentation
{
    [RequireComponent(typeof(S4RegionExpeditionController))]
    public sealed class AquaS4HudCanvas : AquaCanvasHud
    {
        private S4RegionExpeditionController region;
        private S1GameManager manager;
        private S3BuildController ship;
        // Navigation text shares the S1 information panel and must sit above its opaque background.
        protected override int CanvasSortingOrder => 52;
        protected override string PrewarmGlyphs => "连续海域海图东南西北浅滩红树林垃圾洋流带摩天楼废墟木筏位置边界驾驶驶入驶出航行采集开箱抓钩雨衣基础工具潮汐避开礁石沿开阔水道预警危险橙色低潮接触宽限维修完成宝箱变异鲨鱼船体空间受阻缺少预计约分钟秒区域内绕行不含";
        protected override void OnReady()
        {
            region = GetComponent<S4RegionExpeditionController>();
            region.ImguiSuppressed = true;
        }
        protected override void OnTeardown()
        {
            if (region != null) region.ImguiSuppressed = false;
        }
        protected override bool TryDraw()
        {
            if (manager == null) manager = FindFirstObjectByType<S1GameManager>();
            if (ship == null) ship = FindFirstObjectByType<S3BuildController>();
            if (region == null || manager == null || ship == null || !manager.CanAct || manager.InventoryPanelOpen) return false;
            var hint = AquaHudLayout.InformationPanel;
            var scale = AquaHudLayout.Scale;
            Label(new Rect(hint.x + 10 * scale, hint.y + 32 * scale, hint.width - 20 * scale, 20 * scale), region.NavigationHint, HudFontSize(12), AccentColor);
            Label(new Rect(hint.x + 10 * scale, hint.y + 52 * scale, hint.width - 20 * scale, 20 * scale), region.HazardHint, HudFontSize(12),
                region.HazardWarningLevel == S4HazardWarningLevel.Penalty ? new Color(1f, 0.32f, 0.18f) :
                region.HazardWarningLevel == S4HazardWarningLevel.Warning ? NightColor : TextColor);
            if (region.StatusVisible)
            {
                var bubbleWidth = Mathf.Min(520f * scale, Screen.width - 32f);
                var bubble = new Rect((Screen.width - bubbleWidth) * 0.5f, hint.y - 52f * scale, bubbleWidth, 38f * scale);
                Panel(bubble, new Color(0.06f, 0.12f, 0.15f, 0.94f));
                var statusColor = region.Status.Contains("危险") || region.Status.Contains("预警") ?
                    new Color(1f, 0.62f, 0.22f) : TextColor;
                Label(bubble, region.Status, HudFontSize(13), statusColor, TextAnchor.MiddleCenter);
            }
            var chart = AquaHudLayout.MapPanel;
            Frame(chart);
            Label(new Rect(chart.x + 10 * scale, chart.y + 8 * scale, 80 * scale, 20 * scale), "海图 ↑ 北", HudFontSize(14), AccentColor);
            if (region.InExpedition)
            {
                var definition = region.Balance?.Database?.routes;
                for (var i = 0; i < 2; i++)
                {
                    var type = i == 0 ? "safe" : "high_value";
                    var route = System.Array.Find(definition ?? System.Array.Empty<S4BalanceRouteDefinition>(), x => x.regionId == region.ActiveRegionId && x.routeType == type);
                    if (route == null) continue;
                    var rect = new Rect(chart.xMax - (144 - i * 68) * scale, chart.y + 5 * scale, 64 * scale, 26 * scale);
                    Frame(rect, route.id == region.ActiveRouteId ? ButtonSelected : ButtonColor);
                    Label(rect, i == 0 ? "安全路线" : "深入路线", HudFontSize(11), TextColor, TextAnchor.MiddleCenter);
                    Hover(rect, FormatRouteDuration(route) + "（区域内绕行，不含驶入） · " + (i == 0 ? "绕开危险，基础材料" : "危险更高，稀有材料") + " · 选择后显示补给建议");
                    if (Mouse.current?.leftButton.wasPressedThisFrame == true && !S1GameManager.PointerActionConsumed)
                    {
                        var p = Mouse.current.position.ReadValue();
                        if (rect.Contains(new Vector2(p.x, Screen.height - p.y)))
                        { S1GameManager.ConsumePointerAction(); region.SelectRoute(route.id, out _); }
                    }
                }
            }
            var plot = new Rect(chart.x + 10 * scale, chart.y + 36 * scale, chart.width - 20 * scale, chart.height - 104 * scale);
            Panel(plot, new Color(.08f, .19f, .23f, .95f));
            for (var i = 1; i < 4; i++)
            {
                Panel(new Rect(plot.x + plot.width * i / 4f, plot.y, 1, plot.height), new Color(.35f, .65f, .66f, .15f));
                Panel(new Rect(plot.x, plot.y + plot.height * i / 4f, plot.width, 1), new Color(.35f, .65f, .66f, .15f));
            }
            DrawArea(plot, S4RegionIds.Shallows, "浅滩", "poi_salvage");
            DrawArea(plot, S4RegionIds.Mangrove, "红树林", "poi_discovered");
            DrawArea(plot, S4RegionIds.GarbageCurrent, "洋流带", "poi_danger");
            DrawArea(plot, S4RegionIds.SkylineRuins, "废墟", "poi_landmark");
            if (manager.Player != null)
            {
                var position = manager.Player.Position;
                var point = ChartPoint(plot, position);
                var raftPoint = ChartPoint(plot, ship.RaftRoot.position);
                if (plot.Contains(raftPoint)) Panel(new Rect(raftPoint.x - 3, raftPoint.y - 3, 6, 6), new Color(.60f, .76f, .74f));
                Panel(new Rect(point.x - 5, point.y - 5, 10, 10), PanelColor);
                Panel(new Rect(point.x - 3, point.y - 3, 6, 6), AccentColor);
                Label(new Rect(chart.x + 10 * scale, plot.yMax + 6 * scale, chart.width - 20 * scale, 19 * scale),
                    "X " + position.x.ToString("0.0") + "   Y " + position.z.ToString("0.0") + "  ·  " + region.RegionNameAt(position), HudFontSize(12), TextColor);
                var day = (int)(manager.GameSeconds / S1ConfigRuntime.Current.gameDaySeconds) + 1;
                var clock = manager.GameSeconds % S1ConfigRuntime.Current.gameDaySeconds;
                var timeOfDay = ((int)clock / 60).ToString("00") + ":" + ((int)clock % 60).ToString("00");
                Label(new Rect(chart.x + 10 * scale, plot.yMax + 29 * scale, chart.width - 20 * scale, 19 * scale),
                    "第 " + day + " 日 · " + timeOfDay + " · " + (S2GameplayController.Current?.TopStatusLine ?? (manager.IsNight ? "夜晚 / 晴天" : "白天 / 晴天")), HudFontSize(12), TextColor);
            }
            return true;
        }

        private static string FormatRouteDuration(S4BalanceRouteDefinition route)
        {
            var seconds = route == null ? 0 : S4BalanceValidator.RouteSeconds(route);
            if (seconds <= 0) return "预计时长未知";
            if (seconds % 60 == 0) return "预计约 " + (seconds / 60) + " 分钟";
            return "预计约 " + seconds + " 秒";
        }
        private void DrawArea(Rect chart, string id, string label, string iconKey)
        {
            var point = ChartPoint(chart, region.RegionWorldOrigin(id));
            if (!chart.Contains(point)) return;
            var area = new Rect(point.x - 34, point.y - 18, 68, 36);
            area.x = Mathf.Clamp(area.x, chart.x, chart.xMax - area.width);
            area.y = Mathf.Clamp(area.y, chart.y, chart.yMax - area.height);
            Panel(area, region.ActiveRegionId == id ? ButtonSelected : ButtonColor);
            SpriteIcon(new Rect(area.x + 3f, area.y + 6f, 24f, 24f), AquaSpriteFactory.Get(iconKey));
            Label(new Rect(area.x + 29f, area.y, area.width - 30f, area.height), label,
                HudFontSize(10), TextColor, TextAnchor.MiddleCenter);
        }
        private Vector2 ChartPoint(Rect chart, Vector3 world)
        {
            var center = manager.Player.Position;
            return new Vector2(chart.center.x + (world.x - center.x) * chart.width / 100f,
                chart.center.y - (world.z - center.z) * chart.height / 80f);
        }
    }
}
