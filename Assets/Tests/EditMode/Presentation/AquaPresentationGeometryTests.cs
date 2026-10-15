using Aqua.Presentation;
using NUnit.Framework;
using UnityEngine;

namespace Aqua.Tests.Presentation
{
    public sealed class AquaPresentationGeometryTests
    {
        [TestCase(1.2f, .8f, 1.2f, "facility_storage_basic", 1.3f)]
        [TestCase(8f, 1.2f, 4f, "danger_boat", 2.4f)]
        [TestCase(1.8f, .35f, .7f, "enemy_shark", 1.1f)]
        public void BillboardKeepsAspectAndOrthogonalAxesUnderScaledGraybox(float x, float y, float z, string key, float height)
        {
            var owner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                owner.transform.position = new Vector3(-3f, .3f, 2f);
                owner.transform.localScale = new Vector3(x, y, z);
                owner.transform.rotation = Quaternion.Euler(0f, 27f, 0f);
                var collision = owner.GetComponent<Collider>().bounds;
                owner.AddComponent<AquaEntitySkin>().Configure(key, height, .12f, false);
                var visual = owner.GetComponentInChildren<SpriteRenderer>().transform;
                visual.rotation = Quaternion.Euler(45f, 45f, 0f);
                var sprite = visual.GetComponent<SpriteRenderer>().sprite;
                var horizontal = visual.TransformVector(Vector3.right);
                var vertical = visual.TransformVector(Vector3.up);
                Assert.That(horizontal.magnitude, Is.EqualTo(vertical.magnitude).Within(.0001f), "nonuniform scale must cancel before billboard rotation");
                Assert.That(Vector3.Dot(horizontal.normalized, vertical.normalized), Is.EqualTo(0f).Within(.0001f), "billboard cannot shear");
                Assert.That(vertical.magnitude * sprite.bounds.size.y, Is.EqualTo(height).Within(.0001f));
                Assert.That(visual.position, Is.EqualTo(owner.transform.position + Vector3.up * .12f));
                Assert.That(owner.GetComponent<Collider>().bounds, Is.EqualTo(collision), "visual changes cannot alter collision");
            }
            finally { Object.DestroyImmediate(owner); }
        }

        [Test]
        public void NewBillboardIsAlignedBeforeItsFirstLateUpdate()
        {
            var cameraOwner = new GameObject("FirstFrameCamera");
            var owner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                cameraOwner.tag = "MainCamera";
                cameraOwner.AddComponent<Camera>();
                cameraOwner.transform.rotation = Quaternion.Euler(45f, 45f, 0f);
                owner.AddComponent<AquaEntitySkin>().Configure("player", 1.7f, 0f, false);
                var sprite = owner.GetComponentInChildren<SpriteRenderer>();
                Assert.That(Quaternion.Angle(sprite.transform.rotation, Camera.main.transform.rotation), Is.LessThan(0.01f));
                Assert.That(owner.GetComponent<MeshRenderer>().forceRenderingOff, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(owner);
                Object.DestroyImmediate(cameraOwner);
            }
        }

        [Test]
        public void EntitySkinKeepsWorldTextAndEffectRenderersVisible()
        {
            var owner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var label = new GameObject("NpcLabel");
                label.transform.SetParent(owner.transform, false);
                label.AddComponent<TextMesh>().text = "救援厨师";
                var effect = new GameObject("HookLine");
                effect.transform.SetParent(owner.transform, false);
                var line = effect.AddComponent<LineRenderer>();
                owner.AddComponent<AquaEntitySkin>().Configure("player", 1.7f, 0f, false);
                Assert.That(owner.GetComponent<MeshRenderer>().forceRenderingOff, Is.True);
                Assert.That(label.GetComponent<MeshRenderer>().forceRenderingOff, Is.False);
                Assert.That(line.forceRenderingOff, Is.False);
            }
            finally { Object.DestroyImmediate(owner); }
        }

        [Test]
        public void CollectedTargetSpriteFollowsGameplayRendererVisibility()
        {
            var owner = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            try
            {
                var mesh = owner.GetComponent<MeshRenderer>();
                var skin = owner.AddComponent<AquaEntitySkin>();
                skin.Configure("salvage", .8f, 0f, false);
                var sprite = owner.GetComponentInChildren<SpriteRenderer>();
                mesh.enabled = false;
                typeof(AquaEntitySkin).GetMethod("LateUpdate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(skin, null);
                Assert.That(sprite.enabled, Is.False);
                mesh.enabled = true;
                typeof(AquaEntitySkin).GetMethod("LateUpdate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(skin, null);
                Assert.That(sprite.enabled, Is.True);
            }
            finally { Object.DestroyImmediate(owner); }
        }

        [Test]
        public void SeaExtendsVisualCoverageWithoutChangingSourceOrColliderAndReleasesInstances()
        {
            var owner = GameObject.CreatePrimitive(PrimitiveType.Plane);
            var material = new Material(Shader.Find("Sprites/Default"));
            try
            {
                var renderer = owner.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                var filter = owner.GetComponent<MeshFilter>();
                var original = filter.sharedMesh;
                var originalBounds = original.bounds;
                var collision = owner.GetComponent<MeshCollider>().sharedMesh;
                var skin = owner.AddComponent<AquaGroundSkin>();
                skin.Configure("sea", 6f, Color.white);
                Assert.That(filter.sharedMesh.bounds.size.x, Is.EqualTo(originalBounds.size.x * 4f).Within(.001f));
                Assert.That(original.bounds, Is.EqualTo(originalBounds));
                Assert.That(owner.GetComponent<MeshCollider>().sharedMesh, Is.SameAs(collision));
                Assert.That(owner.transform.localScale, Is.EqualTo(Vector3.one));
                // EditMode does not run MonoBehaviour lifecycle methods automatically.
                typeof(AquaGroundSkin).GetMethod("OnDestroy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(skin, null);
                Object.DestroyImmediate(skin);
                Assert.That(filter.sharedMesh, Is.SameAs(original));
                Assert.That(renderer.sharedMaterial, Is.SameAs(material));
            }
            finally { Object.DestroyImmediate(owner); Object.DestroyImmediate(material); }
        }
    }
}
