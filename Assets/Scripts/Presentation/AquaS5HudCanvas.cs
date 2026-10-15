using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.Core;
using Aqua.S1;
using Aqua.S3;
using Aqua.S5;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aqua.Presentation
{
    /// <summary>Uses the existing pooled uGUI HUD geometry and pointer-consumption contract.</summary>
    [RequireComponent(typeof(S5BaseRuntimeBridge))]
    public sealed class AquaS5HudCanvas : AquaCanvasHud
    {
        private S5BaseRuntimeBridge bridge;
        private S1GameManager manager;
        private S3BuildController ship;
        private int tab = -1, selectedPlot, marketPage;
        private string fireId;
        private bool placing;
        private string luckyReveal = "";
        private bool luckyRevealJackpot;
        private float luckyRevealUntil;
        private readonly Dictionary<int, GameObject> plotViews = new Dictionary<int, GameObject>();
        private readonly Dictionary<int, string> plotLabels = new Dictionary<int, string>();
        protected override int CanvasSortingOrder => 58;
        protected override string PrewarmGlyphs => "种植箱土豆胡萝卜海风豆盐地香草种子播种浇水除草防虫成熟采收留种升级回收照料施工游戏日市场金币买入卖出预算今日额度昨日变化价格波动最近交易记录船员厨师维修专家驻场离岗关闭烹饪食谱烤汤炖菜加工领取取消余量木材塑料纤维点击空甲板确认右键撤销幸运打捞单次剩保底进度累计获得头奖会VIP天购续费当前开通价值便利非战斗不跳门槛青铜白银横幅外观消耗已侦察护卫瞭望照明围墙技能暂停满必出";
        public static Rect LauncherRect => new Rect(AquaHudLayout.CommandPanel.x, AquaHudLayout.CommandPanel.y - 34 * AquaHudLayout.Scale,
            AquaHudLayout.CommandPanel.width, 28 * AquaHudLayout.Scale);
        public static Rect BasePanelRect
        {
            get {
                var width = Mathf.Min(600 * AquaHudLayout.Scale, Screen.width - 36f);
                var height = Mathf.Min(500 * AquaHudLayout.Scale, Screen.height - 130 * AquaHudLayout.Scale);
                return new Rect((Screen.width - width) / 2, (Screen.height - height) / 2 - 25 * AquaHudLayout.Scale, width, height);
            }
        }
        public bool PanelOpen => tab >= 0;
        public bool IsPlacing => placing;
        protected override void OnReady()
        {
            bridge = GetComponent<S5BaseRuntimeBridge>();
            manager = FindFirstObjectByType<S1GameManager>();
            ship = FindFirstObjectByType<S3BuildController>();
            bridge.CookingRequested += OpenCooking;
            S1GameManager.RegisterPointerBlocker(PointerBlocked);
            S1GameManager.RegisterWorldActionBlocker(WorldBlocked);
        }
        protected override void OnTeardown()
        {
            if (bridge != null) bridge.CookingRequested -= OpenCooking;
            S1GameManager.UnregisterPointerBlocker(PointerBlocked);
            S1GameManager.UnregisterWorldActionBlocker(WorldBlocked);
            S1GameManager.UnregisterPanelCloser(ClosePanel);
            foreach (var view in plotViews.Values) if (view != null) Destroy(view);
        }
        private bool Visible => bridge?.Runtime != null && manager?.CanAct == true && ship?.IsInitialized == true && !manager.InventoryPanelOpen;
        private bool WorldBlocked() => Visible && (PanelOpen || placing);
        private bool PointerBlocked()
        {
            if (!Visible || Mouse.current == null) return false;
            var p = Mouse.current.position.ReadValue(); var gui = new Vector2(p.x, Screen.height - p.y);
            return placing || LauncherRect.Contains(gui) || PanelOpen && BasePanelRect.Contains(gui) || PlotAtPointer() != null;
        }
        public void OpenTab(int index)
        {
            if (index < 0 || index > 4) return;
            ship?.ExitBuildMode();
            placing = false; ship?.OpenFacilityPanel(S3FacilityPanelKind.None);
            if (manager?.InventoryPanelOpen == true) manager.CloseInventoryPanel();
            tab = index; S1GameManager.RegisterPanelCloser(ClosePanel);
        }
        private void OpenCooking(S3PlacedModuleRecord fire) { fireId = fire.Id; OpenTab(1); }
        private bool ClosePanel()
        {
            if (tab < 0 && !placing) return false;
            tab = -1; placing = false; S1GameManager.UnregisterPanelCloser(ClosePanel); return true;
        }
        private void Update()
        {
            if (!Visible) { if (manager?.IsPaused == true || manager?.InventoryPanelOpen == true) ClosePanel(); return; }
            if (placing)
            {
                if (Mouse.current?.rightButton.wasPressedThisFrame == true) { S1GameManager.ConsumePointerAction(); ClosePanel(); return; }
                if (Mouse.current?.leftButton.wasPressedThisFrame == true && !S1GameManager.PointerActionConsumed && !PointerOverHud() && TryPointerCell(out var cell))
                {
                    S1GameManager.ConsumePointerAction();
                    var ok = bridge.BuildPlot(cell, out var error); manager.SetCombatStatus(ok ? "种植箱施工中 · 8 秒" : error);
                    if (ok) { selectedPlot = bridge.Runtime.State.plots.Last().index; OpenTab(0); }
                }
            }
            else if (!PanelOpen && !ship.IsBuildMode && !ship.IsSteering && !PointerOverHud() && Mouse.current?.leftButton.wasPressedThisFrame == true && !S1GameManager.PointerActionConsumed)
            {
                var p = PlotAtPointer();
                if (p != null) { S1GameManager.ConsumePointerAction(); selectedPlot = p.index; OpenTab(0); }
            }
        }
        private bool PointerOverHud()
        {
            if (Mouse.current == null) return false;
            var pointer = Mouse.current.position.ReadValue();
            var gui = new Vector2(pointer.x, Screen.height - pointer.y);
            return AquaHudLayout.IsHudPoint(gui) || LauncherRect.Contains(gui) ||
                ship.IsBasePanelOpen && AquaHudLayout.FacilityPanel.Contains(gui);
        }
        private bool TryPointerCell(out Vector2Int cell)
        {
            cell = default;
            if (Mouse.current == null || Camera.main == null) return false;
            var ray = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());
            var plane = new Plane(ship.RaftRoot.up, ship.RaftRoot.TransformPoint(Vector3.up * S3GridCoordinates.DeckHeight));
            return plane.Raycast(ray, out var distance) && S3GridCoordinates.TryLocalToCell(ship.RaftRoot.InverseTransformPoint(ray.GetPoint(distance)), out cell);
        }
        private S5PlotState PlotAtPointer()
        {
            if (bridge?.Runtime == null || ship?.RaftRoot == null || !TryPointerCell(out var cell)) return null;
            return bridge.Runtime.State.plots.FirstOrDefault(p => p.cell == cell);
        }
        protected override bool TryDraw()
        {
            if (bridge?.Runtime != null && ship?.IsInitialized == true) SyncPlotViews();
            if (!Visible) return false;
            var s = AquaHudLayout.Scale; var names = new[] { "种植", "烹饪", "市场", "船员", "打捞" };
            Frame(LauncherRect);
            for (var i = 0; i < names.Length; i++)
            {
                var index = i; var r = new Rect(LauncherRect.x + (3 + i * 60) * s, LauncherRect.y + 3 * s, 56 * s, 22 * s);
                ActionButton(r, names[i], () => OpenTab(index));
            }
            if (placing) {
                var info = AquaHudLayout.InformationPanel;
                Label(new Rect(info.x + 10, info.y - 30 * s, info.width, 26 * s), "点击一格空甲板建造种植箱 · 右键 / Esc 取消", HudFontSize(14), AccentColor);
                return true;
            }
            if (!PanelOpen) return true;
            var panel = BasePanelRect;
            Frame(panel);
            Label(R(14, 10, 420, 28), names[tab] + " · 木筏生活", HudFontSize(19), AccentColor);
            ActionButton(R(520, 10, 66, 26), "关闭", () => ClosePanel());
            for (var i = 0; i < names.Length; i++) { var index = i; ActionButton(R(14 + 114 * i, 44, 108, 28), names[i], () => OpenTab(index), i == tab); }
            switch (tab) { case 0: DrawPlots(); break; case 1: DrawCooking(); break; case 2: DrawMarket(); break; case 3: DrawCrew(); break; case 4: DrawLucky(); break; }
            Label(R(14, 452, 572, 34), AquaPlayerText.Localize(manager.Status), HudFontSize(12), NightColor);
            return true;
        }
        private Rect R(float x, float y, float w, float h) { var s = AquaHudLayout.Scale; var p = BasePanelRect; return new Rect(p.x+x*s,p.y+y*s,w*s,h*s); }
        private static bool Clicked(Rect r) => Mouse.current?.leftButton.wasPressedThisFrame == true && !S1GameManager.PointerActionConsumed &&
            r.Contains(new Vector2(Mouse.current.position.ReadValue().x, Screen.height - Mouse.current.position.ReadValue().y));
        private void ActionButton(Rect r, string title, Action action, bool selected = false, string tooltip = null)
        {
            Frame(r, selected ? ButtonSelected : ButtonColor); Label(r, title, HudFontSize(13), TextColor, TextAnchor.MiddleCenter);
            if (tooltip != null) Hover(r, tooltip);
            if (Clicked(r)) { S1GameManager.ConsumePointerAction(); action(); }
        }
        private delegate bool Operation(out string error);
        private void Run(Operation operation, string success)
        { var ok = operation(out var error); manager.SetCombatStatus(ok ? success : error); }
        private void DrawPlots()
        {
            var runtime = bridge.Runtime;
            Label(R(14,82,390,24), "四格上限 · 每格 4 木材 + 2 塑料 + 1 纤维", HudFontSize(12), TextColor);
            ActionButton(R(430,80,156,28), "建造种植箱", () => { tab=-1; placing=true; S1GameManager.RegisterPanelCloser(ClosePanel); });
            for (var i=0;i<4;i++) {
                var index=i; var p=runtime.Plot(i);
                ActionButton(R(14+i*142,118,136,34), p==null?"未建造":"种植箱 "+(i+1)+" · "+p.level+"级",()=>selectedPlot=index,i==selectedPlot);
            }
            var plot=runtime.Plot(selectedPlot);
            if(plot==null) { Label(R(14,172,572,70),"选择建造种植箱，再点击空甲板格。\n普通作物 6～8 游戏日成熟；留种会消耗一份收获物。",HudFontSize(14),TextColor);return; }
            var now=runtime.State.lastGameSeconds;
            if(plot.buildReadyAt>now) {
                ProgressBar(R(14,176,572,30),1f-(float)(plot.buildReadyAt-now)/8f,AccentColor,"施工进度",(plot.buildReadyAt-now).ToString("0.0")+" 秒");return;
            }
            var crop=runtime.Crop(plot.cropId);
            if(crop==null) {
                Label(R(14,170,572,25),"选择作物 · 播种时预留种子与净水",HudFontSize(14),TextColor);
                for(var i=0;i<runtime.Data.crops.Length;i++) {
                    var c=runtime.Data.crops[i];
                    ActionButton(R(14,205+i*40,376,34),c.displayName+" · "+c.growthDays+"日 · 水×"+c.waterRequired,
                        ()=>Run((out string e)=>bridge.Plant(selectedPlot,c.id,out e),"已播种 · 可浇水、除草和防虫"));
                    ActionButton(R(402,205+i*40,184,34),"消耗作物留种",()=>Run((out string e)=>bridge.RetainSeed(c.id,out e),"已留种"),tooltip:"消耗作物×1，获得种子×"+c.seedRetentionYield);
                }
                ActionButton(R(14,382,280,30),"升级 · 降低草虫发生率",()=>Run((out string e)=>bridge.UpgradePlot(selectedPlot,out e),"开始升级 · 8 秒"),tooltip:"4木材 + 2塑料 + 1金属 · 最高二级 · 产量上限不变");
                ActionButton(R(306,382,280,30),"回收空种植箱",()=>Run((out string e)=>bridge.RecyclePlot(selectedPlot,out e),"种植箱已回收 · 材料返还 80%"));
            } else {
                var duration=crop.growthDays*1440d;
                ProgressBar(R(14,176,572,30),Mathf.Clamp01((float)((now-plot.plantedAt)/duration)),new Color(.4f,.62f,.38f),crop.displayName,
                    now>=plot.readyAt?"成熟 · 可收获":"剩余 "+((plot.readyAt-now)/1440).ToString("0.00")+" 游戏日");
                Label(R(14,216,572,48),"剩余 "+Math.Max(0,(plot.readyAt-now)/1440).ToString("0.00")+" 游戏日 · 预计产量 "+runtime.HarvestYield(plot)+"\n"+
                    (plot.weeds&&!plot.weeded?"有杂草  ":"")+(plot.pests&&!plot.treated?"有虫害":""),HudFontSize(14),TextColor);
                ActionButton(R(14,284,184,32),plot.watered?"已浇水":"浇水",()=>Run((out string e)=>bridge.Care(selectedPlot,"water",out e),"已浇水"));
                ActionButton(R(208,284,184,32),plot.weeded?"已除草":"除草",()=>Run((out string e)=>bridge.Care(selectedPlot,"weed",out e),"已除草"));
                ActionButton(R(402,284,184,32),plot.treated?"已防虫":"防虫",()=>Run((out string e)=>bridge.Care(selectedPlot,"pest",out e),"已防虫"));
                ActionButton(R(14,338,572,38),"收获成熟作物",()=>Run((out string e)=>bridge.Harvest(selectedPlot,out e),"已收获 · 可食用、留种或出售"));
                Label(R(14,392,572,42),"无人照料仍会成熟，完成三项照料提高产量。\n成长使用游戏时间；退出游戏停止推进。",HudFontSize(12),DisabledText);
            }
        }
        private void DrawCooking()
        {
            var runtime=bridge.Runtime;
            if (runtime.State.cooking != null) fireId = runtime.State.cooking.moduleId;
            else if (ship.Construction.FindById(fireId)?.Kind != S3ModuleKind.Campfire)
                fireId = ship.Construction.Modules.FirstOrDefault(m=>m.Kind==S3ModuleKind.Campfire&&m.IsOperational)?.Id;
            Label(R(14,82,572,24),"靠近火堆烹饪 · 完成后领取 · 背包满时保留产物",HudFontSize(13),TextColor);
            for(var i=0;i<runtime.Data.recipes.Length;i++) {
                var recipe=runtime.Data.recipes[i];
                var detail=string.Join(" + ",recipe.inputs.Select(a=>AquaPlayerText.ItemName(a.itemId)+"×"+a.quantity));
                ActionButton(R(14,116+i*46,572,38),recipe.displayName+" · 饥饿 +"+recipe.hungerRestore+" · 口渴 +"+recipe.thirstRestore,
                    ()=>Run((out string e)=>bridge.StartCooking(recipe.id,fireId,out e),"开始烹饪 · "+recipe.displayName),tooltip:detail+" · "+recipe.seconds+" 秒");
            }
            var job=runtime.State.cooking;
            if(job==null)return;
            var r=runtime.Recipe(job.recipeId);
            ProgressBar(R(14,324,572,30),1f-job.remainingSeconds/r.seconds,AccentColor,"烹饪进度",job.remainingSeconds.ToString("0.0")+" 秒");
            Label(R(14,364,572,24),r.displayName+" · "+(job.remainingSeconds<=0?"已完成，待领取":"剩余 "+job.remainingSeconds.ToString("0.0")+" 秒"),HudFontSize(14),TextColor);
            ActionButton(R(14,404,280,30),"领取食物",()=>Run(bridge.ClaimCooking,"食物已进入背包"));
            ActionButton(R(306,404,280,30),"取消 · 返还 80% 材料",()=>Run(bridge.CancelCooking,"烹饪已取消"));
        }
        private void DrawMarket()
        {
            var runtime=bridge.Runtime; var state=runtime.State;
            Label(R(14,82,572,24),"金币 "+state.coins+" · 商人预算 "+state.traderRemaining+" · 今日已购买 "+state.purchasedToday+" / 12",HudFontSize(14),AccentColor);
            Label(R(14,110,572,28),"价格按游戏日刷新 · 波动范围 75%～135% · 买卖存在差价",HudFontSize(12),DisabledText);
            var trades=runtime.Data.trades; var pages=(trades.Length+5)/6; marketPage=Mathf.Clamp(marketPage,0,pages-1);
            for(var i=0;i<6 && marketPage*6+i<trades.Length;i++) {
                var t=trades[marketPage*6+i]; var buy=t.canBuy; var price=runtime.Price(t.itemId,buy);
                var old=S5Prices.UnitPrice(runtime.Data,t,Math.Max(0,state.marketDay-1),state.priceSeed,buy);
                var change=price-old; var counts=state.dailyTrades.FirstOrDefault(c=>c.itemId==t.itemId);
                var used=buy?(counts?.bought??0):(counts?.sold??0);
                SpriteIcon(R(14,149+i*39,30,30),AquaSpriteFactory.Get(t.itemId));
                Label(R(50,146+i*39,354,34),AquaPlayerText.ItemName(t.itemId)+" · "+price+" 金币 · "+(change>=0?"+":"")+change+" · 余 "+(t.dailyStock-used),HudFontSize(13),TextColor);
                ActionButton(R(414,146+i*39,172,32),(buy?"买入":"出售")+" ×1",()=>Run((out string e)=>bridge.Trade(t.itemId,1,buy,out e),"交易完成"),tooltip:"持有 "+manager.Inventory.Count(t.itemId)+" · 昨日 "+old+" 金币");
            }
            ActionButton(R(14,390,126,28),"上一页",()=>marketPage=Math.Max(0,marketPage-1));
            Label(R(150,390,100,28),(marketPage+1)+" / "+pages,HudFontSize(13),TextColor,TextAnchor.MiddleCenter);
            ActionButton(R(260,390,126,28),"下一页",()=>marketPage=Math.Min(pages-1,marketPage+1));
            var recent=state.tradeHistory.LastOrDefault();
            if(recent!=null)Label(R(14,424,572,24),"最近交易："+(recent.buy?"买入 ":"出售 ")+AquaPlayerText.ItemName(recent.itemId)+"×"+recent.quantity+" · "+recent.unitPrice+" 金币/件",HudFontSize(12),DisabledText);
        }
        private void DrawCrew()
        {
            var crew=ship.Npcs?.Crew;
            if(crew==null||crew.Count==0){Label(R(14,104,572,64),"尚无已救援船员。\n探索海域、靠近幸存者并按 E 进行救援。",HudFontSize(15),TextColor);return;}
            for(var i=0;i<crew.Count;i++) {
                var npc=crew[i]; var name=CrewName(npc.id);
                Label(R(14,110+i*90,370,64),name+"\n"+ship.NpcStatus(npc.id),HudFontSize(15),TextColor);
                ActionButton(R(400,118+i*90,186,32),npc.stationed?"暂停驻场":"恢复驻场",()=>ship.Npcs.ToggleStation(npc.id));
            }
        }
        private static string CrewName(string id)
        {
            switch (id)
            {
                case "cook": return "厨师";
                case "repair_expert": return "维修专家";
                case "scout": return "侦察员";
                case "guard": return "护卫";
                default: return id;
            }
        }
        private void DrawLucky()
        {
            var runtime=bridge.Runtime; var state=runtime.State; var cfg=runtime.Data.lucky;
            if(cfg==null){Label(R(14,104,572,40),"打捞配置缺失 · 请检查 S5Economy 配置",HudFontSize(14),TextColor);return;}
            Label(R(14,82,572,24),"金币 "+state.coins+" · 单次 "+runtime.LuckyCost+" 金币 · 今日剩余 "+runtime.LuckyDrawsRemaining+" / "+runtime.EffectiveDailyDraws+" 次",HudFontSize(14),AccentColor);
            ProgressBar(R(14,110,572,26),cfg.pityThreshold<=0?0f:Mathf.Clamp01((float)state.luckyPity/cfg.pityThreshold),new Color(.72f,.55f,.26f),"保底进度",state.luckyPity+" / "+cfg.pityThreshold+" 次");
            Label(R(14,142,572,22),"满 "+cfg.pityThreshold+" 次必出头奖 · 累计打捞 "+state.luckyTotalDraws+" 次",HudFontSize(12),DisabledText);
            ActionButton(R(14,170,572,40),"打捞一次 · 消耗 "+runtime.LuckyCost+" 金币",()=>Run((out string e)=>{
                var ok=bridge.DrawLucky(out e,out var reward,out var jackpot);
                if(ok&&reward!=null){luckyReveal=(jackpot?"头奖！":"获得 ")+AquaPlayerText.ItemName(reward.itemId)+" ×"+reward.quantity;luckyRevealJackpot=jackpot;luckyRevealUntil=Time.unscaledTime+4f;}
                return ok;},"打捞完成"));
            if(Time.unscaledTime<luckyRevealUntil&&luckyReveal.Length>0)
                Label(R(14,214,572,30),luckyReveal,HudFontSize(17),luckyRevealJackpot?new Color(.95f,.78f,.28f):AccentColor,TextAnchor.MiddleCenter);
            Label(R(14,250,572,22),"VIP 会员 · 便利特权（非战力、不跳门槛）",HudFontSize(13),AccentColor);
            var active=runtime.VipActive;
            Label(R(14,274,572,22),active?("当前会员："+runtime.VipTier.displayName+" · 剩余 "+runtime.VipDaysRemaining+" 天"):"未开通会员",HudFontSize(13),active?new Color(.86f,.72f,.34f):DisabledText);
            var tiers=runtime.Data.vipTiers??Array.Empty<S5VipTier>();
            for(var i=0;i<tiers.Length;i++){
                var t=tiers[i];
                Label(R(14,302+i*52,386,46),t.displayName+"\n"+t.cost+" 金币 · "+t.durationDays+" 天 · 每日 +"+t.bonusDailyDraws+" 次 · 打捞 -"+t.luckyDiscountPercent+"%",HudFontSize(13),TextColor);
                var isCurrent=active&&runtime.VipTier.id==t.id;
                ActionButton(R(406,310+i*52,180,32),isCurrent?"续费":"购买",()=>Run((out string e)=>bridge.PurchaseVip(t.id,out e),isCurrent?"会员已续费":"会员已开通"));
            }
        }
        private void SyncPlotViews()
        {
            var runtime=bridge.Runtime;
            foreach(var gone in plotViews.Keys.Where(id=>runtime.Plot(id)==null).ToArray()) { Destroy(plotViews[gone]);plotViews.Remove(gone);plotLabels.Remove(gone); }
            foreach(var p in runtime.State.plots) {
                if(!plotViews.TryGetValue(p.index,out var view)||view==null) {
                    view=new GameObject("S5_Planter_"+p.index); view.transform.SetParent(ship.RaftRoot,false);
                    view.AddComponent<AquaEntitySkin>().Configure("facility_storage_basic",.75f,0,false);
                    var collider=view.AddComponent<BoxCollider>(); collider.size=new Vector3(.8f,.35f,.8f); collider.center=Vector3.up*.175f;
                    var cropLayer=new GameObject("S5_CropOverlay"); cropLayer.transform.SetParent(view.transform,false);
                    cropLayer.transform.localPosition=Vector3.up*.34f;
                    var newCropRenderer=cropLayer.AddComponent<SpriteRenderer>();
                    newCropRenderer.sortingOrder=1; newCropRenderer.enabled=false;
                    cropLayer.AddComponent<AquaBillboardSprite>();
                    var planterLayer=new GameObject("S5_PlanterArt"); planterLayer.transform.SetParent(view.transform,false);
                    planterLayer.transform.localPosition=Vector3.up*.015f;
                    var newPlanterRenderer=planterLayer.AddComponent<SpriteRenderer>();
                    newPlanterRenderer.sortingOrder=0;
                    planterLayer.AddComponent<AquaBillboardSprite>();
                    plotViews[p.index]=view;
                }
                view.transform.position=bridge.PlotPosition(p);
                var crop=runtime.Crop(p.cropId);
                var growth=crop==null?0f:Mathf.Clamp01((float)((runtime.State.lastGameSeconds-p.plantedAt)/Math.Max(1d,p.readyAt-p.plantedAt)));
                var stage=crop==null?0:runtime.State.lastGameSeconds>=p.readyAt?3:growth>=.66f?2:growth>=.33f?1:0;
                var level=Mathf.Clamp(p.level,1,2);
                var isUnderConstruction = p.buildReadyAt > runtime.State.lastGameSeconds;
                var skin=view.GetComponent<AquaEntitySkin>();
                var planterRenderer=view.transform.Find("S5_PlanterArt")?.GetComponent<SpriteRenderer>();
                if(planterRenderer!=null)
                {
                    var planterKey="planter_level"+level+"_construction";
                    var importedPlanter=AquaSpriteFactory.GetOptional(planterKey);
                    planterRenderer.enabled=importedPlanter!=null;
                    if(importedPlanter!=null) planterRenderer.sprite=importedPlanter;
                    var bounds=planterRenderer.sprite!=null?planterRenderer.sprite.bounds.size:Vector3.zero;
                    if(bounds.y>.001f) planterRenderer.transform.localScale=Vector3.one*(.75f/bounds.y);
                }
                var cropRenderer=view.transform.Find("S5_CropOverlay")?.GetComponent<SpriteRenderer>();
                if(cropRenderer!=null)
                {
                    cropRenderer.enabled=crop!=null && !isUnderConstruction;
                    if(cropRenderer.enabled)
                    {
                        var growthKey=new[]{"sprout","young","mature","ready"}[stage];
                        cropRenderer.sprite=AquaSpriteFactory.Get("crop_world_"+crop.id+"_"+growthKey);
                        var bounds=cropRenderer.sprite.bounds.size;
                        var targetHeight=.65f;
                        cropRenderer.transform.localScale=Vector3.one*(targetHeight/Mathf.Max(.001f,bounds.y));
                    }
                }
                var label="种植箱 "+(p.index+1)+" · "+p.level+"级\n"+(isUnderConstruction?"施工中":crop==null?"空地块":crop.displayName+" · "+(runtime.State.lastGameSeconds>=p.readyAt?"已成熟":"成长中"))+"\n左键打开";
                if(!plotLabels.TryGetValue(p.index,out var old)||old!=label){AquaWorldLabel.Attach(view,label,AccentColor,.6f).SetHoverOnly(true);plotLabels[p.index]=label;}
            }
        }
    }
}
