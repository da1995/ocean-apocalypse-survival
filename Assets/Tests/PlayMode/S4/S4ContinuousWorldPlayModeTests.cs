#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using Aqua.Core;
using Aqua.S1;
using Aqua.S4;
using Aqua.Player;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S4
{
    public sealed partial class S4FormalRegionPlayModeTests
    {
        [UnityTest] public IEnumerator FourRegionsCoexistAndCrossingBoundaryDoesNotTeleportTheHull()
        {
            PreparePersistentEquipment("hook");
            foreach(var id in S4RegionIds.All)
            {
                var scenery=GameObject.Find("S4_FORMAL_REGION_"+id);
                Assert.That(scenery,Is.Not.Null,id+" must exist before its session is active.");
                Assert.That(scenery.GetComponentsInChildren<SpriteRenderer>().Length,Is.GreaterThan(15));
                Assert.That(scenery.GetComponentsInChildren<MeshRenderer>().Where(mesh=>mesh.GetComponent<TextMesh>()==null).All(mesh=>mesh.forceRenderingOff),Is.True);
            }
            Assert.That(Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.name.StartsWith("S1_Boundary_")).All(c=>!c.enabled),Is.True);
            var entry=s4.BaseEntryWorldPosition(S4RegionIds.Shallows);
            PlaceAtPortal(entry-Vector3.right*2f);
            Assert.That(s3.SetSteering(true),Is.True,manager.Status);
            var scene=SceneManager.GetActiveScene().handle;
            var previous=s3.RaftRoot.position;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null; yield return null;
            Assert.That(Aqua.Input.S0InputService.Instance.Move, Is.EqualTo(Vector2.zero));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D));
            yield return null; yield return null;
            Assert.That(Aqua.Input.S0InputService.Instance.Move.x, Is.GreaterThan(.5f),
                "Real steering input must remain enabled. added=" + keyboard.added + " pressed=" + keyboard.dKey.isPressed +
                " ready=" + Aqua.Input.S0InputService.Instance.IsReady + " state=" + S0WorldState.Current + " paused=" + manager.IsPaused);
            var deadline=Time.realtimeSinceStartup+3f;
            while(!s4.InExpedition && Time.realtimeSinceStartup<deadline)
            {
                yield return null;
                Assert.That(Vector3.Distance(previous,s3.RaftRoot.position),Is.LessThan(.3f),"Region entry may not teleport the ship.");
                previous=s3.RaftRoot.position;
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null; yield return null;
            Assert.That(s4.ActiveRegionId,Is.EqualTo(S4RegionIds.Shallows),manager.Status+" / "+s4.Status);
            Assert.That(SceneManager.GetActiveScene().handle,Is.EqualTo(scene));
            var entered=s3.RaftRoot.position;
            Assert.That(Vector3.Distance(entered,entry),Is.LessThan(3f));
            var saved=manager.Save(); Assert.That(saved.Succeeded,Is.True,saved.Message);
            Assert.That(saved.Data.baseWorld.oceanWorld,Is.True);
            RestorePlayer(saved.Data); yield return null;
            Assert.That(Vector3.Distance(s3.RaftRoot.position,entered),Is.LessThan(.05f));
            Assert.That(Aqua.Input.S0InputService.Instance.Move, Is.EqualTo(Vector2.zero));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.A));
            var exitDeadline = Time.realtimeSinceStartup + 3f;
            while (s4.InExpedition && Time.realtimeSinceStartup < exitDeadline) yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null; yield return null;
            Assert.That(s4.InExpedition,Is.False, "Restored hull must exit through actual input. Position=" + s3.RaftRoot.position +
                " input=" + Aqua.Input.S0InputService.Instance.Move + " steering=" + s3.IsSteering + " status=" + manager.Status);
            Assert.That(s3.IsSteering,Is.True);
            Assert.That(s3.RaftRoot.position.x,Is.GreaterThan(15f),"Leaving an area does not teleport back to the base.");
        }

        [UnityTest] public IEnumerator HullCanBackOutOfAnExistingCollisionAfterDamageAndRepair()
        {
            PlaceAtPortal(new Vector3(7f,0f,-3f)); yield return null;
            var bounds=GetHullBounds(s3.RaftRoot);
            var obstacle=GameObject.CreatePrimitive(PrimitiveType.Cube); obstacle.name="CollisionEscapeProbe";
            obstacle.transform.localScale=new Vector3(.4f,.6f,.5f);
            obstacle.transform.position=bounds.center+Vector3.right*(bounds.extents.x-.08f);
            Physics.SyncTransforms(); s3.Hull.Collide(s3.Construction.Modules.First()); s3.Hull.Repair(s3.Construction.Modules.First());
            Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position,Vector3.right*.1f,s3.RaftRoot,manager.Player,out _),Is.False);
            Assert.That(s3.HullSpatialAdapter.TryValidateMove(s3.RaftRoot.position,Vector3.left*.15f,s3.RaftRoot,manager.Player,out var reason),Is.True,reason);
            Object.Destroy(obstacle);
        }

        [UnityTest] public IEnumerator CaptureFourRegionEngineViewsAndBackpackPauseUi()
        {
            S1GameManager.EncounterReadyOverride = () => false;
            foreach (var enemy in Object.FindObjectsByType<Aqua.S2.S2Ambusher>(FindObjectsSortMode.None)) enemy.enabled = false;
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../Evidence/PlayerFeedback_20261009/Views")); Directory.CreateDirectory(folder);
            var camera=Camera.main; var follow=camera.GetComponent<S0IsoCamera>(); if(follow!=null) follow.enabled=false;
            camera.orthographicSize=13f;
            foreach(var id in S4RegionIds.All)
            {
                var origin=s4.RegionWorldOrigin(id);
                camera.transform.position=origin+camera.transform.rotation*Vector3.back*24f;
                yield return null; yield return null;
                yield return CaptureEngineView(camera,Path.Combine(folder,id.Replace('.','_')+"_day.png"));
            }
            camera.transform.position=s4.RegionWorldOrigin(S4RegionIds.Shallows)+camera.transform.rotation*Vector3.back*24f;
            PlaceAtPortal(s4.RegionWorldOrigin(S4RegionIds.Shallows) + Vector3.left * 8f);
            manager.SetGameSecondsForTest(S1ConfigRuntime.Current.daySeconds+60f);
            yield return new WaitForSeconds(3.5f);
            yield return CaptureEngineView(camera,Path.Combine(folder,"shallows_night.png"));
            manager.SetGameSecondsForTest(300f);
            var weather=Object.FindFirstObjectByType<Aqua.S2.S2GameplayController>().Weather;
            weather.ForcePhaseForTest(Aqua.S2.S2WeatherPhase.Rain,60f);
            yield return new WaitForSeconds(3.5f);
            yield return CaptureEngineView(camera,Path.Combine(folder,"shallows_rain.png"));
            manager.Inventory.Clear(); manager.Inventory.TryAdd("wood",100,out _);
            Assert.That(manager.OpenInventoryPanel(), Is.True);
            yield return null;
            Assert.That(manager.InventoryPanelOpen,Is.True,"Screenshot must capture the open backpack.");
            yield return CaptureEngineView(camera,Path.Combine(folder,"backpack_100_cells.png"));
            manager.CloseInventoryPanel(); manager.SetPausedForTest(true); yield return null;
            yield return CaptureEngineView(camera,Path.Combine(folder,"pause_options.png"));
            manager.SetPausedForTest(false);
        }

        private static IEnumerator CaptureEngineView(Camera camera,string path)
        {
            var texture=new RenderTexture(Screen.width,Screen.height,24); texture.Create();
            var originalTarget = camera.targetTexture;
            camera.targetTexture = texture;
            var canvases=Resources.FindObjectsOfTypeAll<Canvas>().Where(canvas=>canvas.gameObject.scene.IsValid() &&
                canvas.gameObject.scene.isLoaded && canvas.isActiveAndEnabled && canvas.isRootCanvas && canvas.renderMode==RenderMode.ScreenSpaceOverlay).ToArray();
            Assert.That(canvases.Length,Is.GreaterThan(0),"Actual runtime HUD canvases must be included in the capture.");
            foreach(var canvas in canvases) {canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=1f;}
            Canvas.ForceUpdateCanvases();
            var prior=RenderTexture.active;
            try
            {
                yield return null;
                Canvas.ForceUpdateCanvases();
                var request=new RenderPipeline.StandardRequest {destination=texture};
                Assert.That(RenderPipeline.SupportsRenderRequest(camera,request),Is.True);
                RenderPipeline.SubmitRenderRequest(camera,request);
                RenderTexture.active=texture;
                var pixels=new Texture2D(texture.width,texture.height,TextureFormat.RGB24,false); pixels.ReadPixels(new Rect(0,0,texture.width,texture.height),0,0);pixels.Apply();
                File.WriteAllBytes(path,pixels.EncodeToPNG());Object.Destroy(pixels);
            }
            finally
            {
                foreach(var canvas in canvases) if(canvas!=null) {canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.worldCamera=null;}
                camera.targetTexture = originalTarget;
                RenderTexture.active=prior; texture.Release(); Object.Destroy(texture);
            }
        }
    }
}
#endif
