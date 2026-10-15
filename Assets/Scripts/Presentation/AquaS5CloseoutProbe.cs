using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Aqua.Core;
using Aqua.Input;
using Aqua.S1;
using Aqua.S2;
using Aqua.S3;
using Aqua.S5;
using Aqua.SceneFlow;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace Aqua.Presentation
{
    /// <summary>Opt-in Windows integration evidence. Explicit fixture grants/time jumps, never human acceptance.</summary>
    public sealed class AquaS5CloseoutProbe : MonoBehaviour
    {
        [Serializable] private sealed class Report
        {
            public string phase, savePath, gpu, cpu, unity, captureMode="engine_backbuffer";
            public int processId, width, height, failures, captures;
            public bool passed, humanAcceptance=false, formalArtAcceptance=false;
            public double saveMilliseconds;
            public List<string> checks=new();
        }
        private static AquaS5CloseoutProbe instance;
        private readonly Report report=new();
        private readonly Dictionary<string,byte[]> normalSlots=new();
        private S1GameManager manager;
        private S3BuildController ship;
        private S5BaseRuntimeBridge bridge;
        private AquaS5HudCanvas hud;
        private Keyboard keyboard;
        private Mouse mouse;
        private string directory;
        private bool finished;
        private float deadline;
        private Func<bool> previousEncounter;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if(instance==null&&Environment.GetCommandLineArgs().Contains("-aquaS5Closeout"))new GameObject("S5_Closeout_AUTOMATED").AddComponent<AquaS5CloseoutProbe>();
        }
        private void Awake()
        {
            instance=this; DontDestroyOnLoad(gameObject); Application.runInBackground=true;
            deadline=Time.realtimeSinceStartup+120; Application.logMessageReceived+=Log;
            previousEncounter=S1GameManager.EncounterReadyOverride; S1GameManager.EncounterReadyOverride=()=>false;
            S0InputService.SetForceFocusedForTest(true);
        }
        private IEnumerator Start(){yield return Guard(Run());Finish();}
        private void Update(){if(!finished&&Time.realtimeSinceStartup>deadline){Check(false,"timeout");Finish();StopAllCoroutines();}}
        private static string Arg(string key){var a=Environment.GetCommandLineArgs();var i=Array.IndexOf(a,key);return i>=0&&i+1<a.Length?a[i+1]:null;}
        private IEnumerator Run()
        {
            directory=Path.GetFullPath(Arg("-aquaEvidenceDir")??throw new ArgumentException("evidence path")); Directory.CreateDirectory(directory);
            report.phase=Arg("-aquaS5Phase")??"new";
            report.savePath=Path.GetFullPath(Arg("-aquaSavePath")??throw new ArgumentException("isolated save"));
            report.processId=Process.GetCurrentProcess().Id; report.width=Screen.width; report.height=Screen.height;
            report.gpu=SystemInfo.graphicsDeviceName; report.cpu=SystemInfo.processorType; report.unity=Application.unityVersion;
            var normal=Path.GetFullPath(Path.Combine(Application.persistentDataPath,"s1_slot0.json"));
            Require(!string.Equals(normal,report.savePath,StringComparison.OrdinalIgnoreCase),"isolated_slot");
            foreach(var p in new[]{normal,normal+".tmp",normal+".bak"})normalSlots[p]=File.Exists(p)?File.ReadAllBytes(p):null;
            yield return Until(()=>SceneManager.GetActiveScene().name=="Title"&&S0WorldState.Current==GameStateId.Title&&S0Bootstrap.Instance?.IsLoading==false);
            var source=FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).OfType<ITitleGameSource>().First();
            S5BaseState expected=null;
            if(report.phase=="reload") {
                var saved=new S1SaveService(report.savePath).Load();Require(saved.Succeeded,"separate_process_save_parses");
                expected=JsonUtility.FromJson<S5BaseState>(saved.Data.s5BasePayload);
                Require(source.TryPrepareContinue(),"title_continue");
            }else{Require(!File.Exists(report.savePath),"fresh_fixture");source.PrepareNewGame();}
            S0Bootstrap.Instance.LoadScene(source.GameplaySceneId);
            yield return Until(()=>{
                manager=FindFirstObjectByType<S1GameManager>();ship=FindFirstObjectByType<S3BuildController>();bridge=FindFirstObjectByType<S5BaseRuntimeBridge>();hud=FindFirstObjectByType<AquaS5HudCanvas>();
                return manager?.CanAct==true&&ship?.IsInitialized==true&&bridge?.Runtime!=null&&hud!=null;
            });
            ((S1ClockRuntime)manager.Clock).SetInspectionRate(0);
            keyboard=InputSystem.AddDevice<Keyboard>();mouse=InputSystem.AddDevice<Mouse>();
            foreach(var ambusher in FindObjectsByType<S2Ambusher>(FindObjectsSortMode.None))ambusher.enabled=false;
            if(report.phase=="reload") {
                var state=bridge.Runtime.State;
                Require(state.coins==expected.coins&&state.purchasedToday==expected.purchasedToday&&state.traderRemaining==expected.traderRemaining,"coins_daily_budget_no_reload_reset");
                Require(bridge.Runtime.Price("seed_carrot",true)==S5Prices.UnitPrice(bridge.Runtime.Data,bridge.Runtime.Data.trades.Single(t=>t.itemId=="seed_carrot"),expected.marketDay,expected.priceSeed,true),"price_not_rerolled");
                Require(state.plots.Count==1&&state.plots[0].cropId=="potato"&&state.plots[0].watered&&state.plots[0].weeded&&state.plots[0].treated,"crop_and_care_restored");
                Require(state.plots[0].readyAt==expected.plots[0].readyAt&&state.lastGameSeconds-expected.lastGameSeconds<1,"no_offline_growth");
                Require(state.cooking?.recipeId==expected.cooking.recipeId&&Math.Abs(state.cooking.remainingSeconds-expected.cooking.remainingSeconds)<1,"unfinished_cooking_restored");
                Require(ship.Npcs.Crew.Count==3&&ship.Npcs.IsStationed("scout")&&ship.Npcs.IsStationed("guard")&&
                    ship.IsNpcSkillActive("cook"),"crew_and_station_restored");
                hud.OpenTab(0);yield return Frame();yield return Capture("05_读档成长状态");
                manager.SetGameSecondsForTest(state.plots[0].readyAt);yield return Frame();
                hud.OpenTab(0);yield return Frame();yield return Capture("06_成熟作物");
                var before=manager.Inventory.Count("crop_potato");Require(bridge.Harvest(0,out var error),"harvest_once:"+error);
                Require(manager.Inventory.Count("crop_potato")==before+2,"tended_yield");
                Require(!bridge.Harvest(0,out error),"no_duplicate_harvest");
                var fire=ship.Construction.FindById(state.cooking.moduleId);
                manager.Player.SetSpawnState(fire.View.transform.position+Vector3.back,Vector3.forward);yield return Frame();
                Require(bridge.ClaimCooking(out error),"claim_completed_meal:"+error);
                Require(!bridge.ClaimCooking(out error),"no_duplicate_cooking_claim");
                hud.OpenTab(1);yield return Frame();yield return Capture("07_完成后领取");
                manager.Player.SetSpawnState(manager.PlayerBirthPosition,Vector3.forward);
            } else {
                Require(manager.FillResourcesForTest(),"explicit_fixture_materials");Require(ship.TryBuildLegacyCampfire(out var error),"build_fire:"+error);
                manager.AdvanceGameTimeForTest(9);Require(ship.CampfireCompleted,"fire_completed");
                manager.Inventory.Clear();foreach(var pair in new[]{("wood",16),("plastic",8),("fiber",4),("clean_water",8),("seed_potato",2),("crop_potato",4)})
                    Require(manager.Inventory.TryAdd(pair.Item1,pair.Item2,out error),"fixture_item:"+pair.Item1);
                var cell=ship.Construction.DeckCells.First(c=>c!=Vector2Int.zero&&ship.Construction.FindFacilityAtCell(c)==null);
                Require(bridge.BuildPlot(cell,out error),"build_plot:"+error);
                hud.OpenTab(0);yield return Frame();yield return Capture("00_种植箱施工");
                manager.SetGameSecondsForTest(manager.GameSeconds+9);yield return Frame();
                Require(bridge.Plant(0,"potato",out error),"plant:"+error);
                foreach(var task in new[]{"water","weed","pest"})Require(bridge.Care(0,task,out error),"care:"+task);
                Require(!bridge.Care(0,"water",out error),"repeated_care_rejected");
                Require(bridge.Trade("seed_carrot",1,true,out error),"buy_seed:"+error);
                Require(bridge.Trade("wood",1,false,out error),"sell_material:"+error);
                Require(ship.Npcs.Recruit("cook",S3NpcRuntime.RescuePosition("cook")),"explicit_crew_fixture");
                Require(ship.Npcs.Recruit("scout",S3NpcRuntime.RescuePosition("scout")),"explicit_scout_fixture");
                Require(ship.Npcs.Recruit("guard",S3NpcRuntime.RescuePosition("guard")),"explicit_guard_fixture");
                var fire=ship.Construction.Modules.Single(m=>m.Kind==S3ModuleKind.Campfire);
                manager.Player.SetSpawnState(fire.View.transform.position+Vector3.back,Vector3.forward);yield return Frame();
                Require(bridge.StartCooking("s5_roast_potato",fire.Id,out error),"cook:"+error);
                manager.SetGameSecondsForTest(manager.GameSeconds+2);yield return Frame();
                for(var tab=0;tab<5;tab++){
                    hud.OpenTab(tab);yield return Frame();CheckHud();yield return Capture("0"+(tab+1)+"_"+new[]{"种植","烹饪","市场","船员","幸运打捞与VIP"}[tab]);
                }
                yield return Tap(Key.Escape);Require(!hud.PanelOpen&&!manager.IsPaused,"escape_closes_before_pause");
                var launcher=AquaS5HudCanvas.LauncherRect;yield return Click(new Vector2(launcher.x+38*AquaHudLayout.Scale,Screen.height-launcher.center.y));
                Require(hud.PanelOpen,"real_mouse_launcher_click");yield return Tap(Key.B);Require(!ship.IsBuildMode,"panel_blocks_build_key");yield return Tap(Key.Escape);
                manager.Player.SetSpawnState(manager.PlayerBirthPosition,Vector3.forward);yield return Frame();
                manager.SetPausedForTest(true);var timer=Stopwatch.StartNew();var saved=manager.Save();timer.Stop();report.saveMilliseconds=timer.Elapsed.TotalMilliseconds;
                Require(saved.Succeeded,"atomic_save:"+saved.Message);File.WriteAllText(Path.Combine(directory,"saved_s5_state.json"),saved.Data.s5BasePayload);
            }
            if(!manager.IsPaused)manager.SetPausedForTest(true);
            manager.ReturnToTitleWithoutSaving();yield return Until(()=>SceneManager.GetActiveScene().name=="Title"&&S0WorldState.Current==GameStateId.Title);
            Require(S5BaseRuntimeBridge.Current==null&&FindFirstObjectByType<AquaS5HudCanvas>()==null&&Time.timeScale==1,"title_removes_all_game_panels");
            if(report.phase=="reload") {
                File.Copy(report.savePath,Path.Combine(directory,"slot_before_delete.json"),true);
                var management=FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).OfType<ITitleSaveManagement>().First();
                Require(management.TryDeleteSave(out var error),"title_delete_slot:"+error);
                Require(!new S1SaveService(report.savePath).HasFiles&&!File.Exists(report.savePath+".tmp"),"delete_clears_primary_backup_temp");
            }
        }
        private static IEnumerator Frame(){yield return null;yield return null;yield return null;}
        private void CheckHud()
        {
            foreach(var label in hud.GetComponentsInChildren<Text>().Where(t=>t.isActiveAndEnabled)){
                var points=new Vector3[4];label.rectTransform.GetWorldCorners(points);
                Require(points.All(p=>p.x>=0&&p.x<=Screen.width&&p.y>=0&&p.y<=Screen.height),"ui_bounds:"+label.text.Replace("\n"," "));
                if(string.IsNullOrWhiteSpace(label.text))continue;
                var settings=label.GetGenerationSettings(label.rectTransform.rect.size);
                var requiredHeight=label.cachedTextGeneratorForLayout.GetPreferredHeight(label.text,settings)/label.pixelsPerUnit;
                Require(requiredHeight<=label.rectTransform.rect.height+2,"text_height:"+label.text.Replace("\n"," "));
            }
        }
        private IEnumerator Tap(Key key){InputSystem.QueueStateEvent(keyboard,new KeyboardState(key));yield return null;yield return null;InputSystem.QueueStateEvent(keyboard,new KeyboardState());yield return Frame();}
        private IEnumerator Click(Vector2 point){InputSystem.QueueStateEvent(mouse,new MouseState{position=point});yield return null;InputSystem.QueueStateEvent(mouse,new MouseState{position=point}.WithButton(MouseButton.Left));yield return null;yield return null;InputSystem.QueueStateEvent(mouse,new MouseState{position=point});yield return Frame();}
        private IEnumerator Capture(string name)
        {
            yield return new WaitForEndOfFrame();var path=Path.Combine(directory,name+".png");
            // Capture the rendered player backbuffer so ScreenSpaceOverlay HUD canvases
            // are included. Camera render requests omit overlay canvases on this URP path.
            Texture2D frame=null;
            try{
                frame=ScreenCapture.CaptureScreenshotAsTexture();
                Require(frame!=null,"capture_backbuffer");
                var visibleSamples=0;
                for(var y=1;y<=8;y++)for(var x=1;x<=8;x++)
                    if(frame.GetPixel(x*frame.width/9,y*frame.height/9).maxColorComponent>0.05f)visibleSamples++;
                Require(visibleSamples>=10,"backbuffer_contains_rendered_game_and_hud");
                File.WriteAllBytes(path,frame.EncodeToPNG());report.captures++;
            }finally{if(frame!=null)Destroy(frame);}
            Require(File.Exists(path)&&new FileInfo(path).Length>1000,"actual_engine_capture:"+name);yield return Frame();
        }
        private static IEnumerator Until(Func<bool> condition){var end=Time.realtimeSinceStartup+25;while(!condition()){if(Time.realtimeSinceStartup>end)throw new TimeoutException("S5 scene");yield return null;}}
        private IEnumerator Guard(IEnumerator route){var stack=new Stack<IEnumerator>();stack.Push(route);while(stack.Count>0&&!finished){object current=null;bool moved;try{moved=stack.Peek().MoveNext();if(moved)current=stack.Peek().Current;}catch(Exception e){Check(false,e.ToString());yield break;}if(!moved)stack.Pop();else if(current is IEnumerator nested)stack.Push(nested);else yield return current;}}
        private void Check(bool ok,string check){if(!ok)report.failures++;report.checks.Add((ok?"PASS ":"FAIL ")+check);Debug.Log("S5_CLOSEOUT "+(ok?"PASS ":"FAIL ")+check);}
        private void Require(bool ok,string check){Check(ok,check);if(!ok)throw new InvalidOperationException(check);}
        private void Log(string message,string trace,LogType type){if(!finished&&(type==LogType.Error||type==LogType.Exception||type==LogType.Assert))Check(false,message);}
        private void Finish(){if(finished)return;foreach(var p in normalSlots){var current=File.Exists(p.Key)?File.ReadAllBytes(p.Key):null;Check(p.Value==null?current==null:current!=null&&p.Value.SequenceEqual(current),"normal_slot_protected:"+Path.GetFileName(p.Key));}finished=true;report.passed=report.failures==0;if(directory!=null)File.WriteAllText(Path.Combine(directory,report.phase+"_summary.json"),JsonUtility.ToJson(report,true));S1GameManager.EncounterReadyOverride=previousEncounter;S0InputService.SetForceFocusedForTest(false);if(manager!=null)manager.QuitWithoutSaving();else Application.Quit(report.passed?0:1);}
        private void OnDestroy(){Application.logMessageReceived-=Log;if(instance==this)instance=null;}
    }
}
