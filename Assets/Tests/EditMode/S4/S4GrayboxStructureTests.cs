using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aqua.S4;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aqua.Tests.S4
{
    public sealed class S4GrayboxStructureTests
    {
        private const string ScenePath = "Assets/Scenes/S4/S4RegionGraybox.unity";
        private const string PrefabFolder = "Assets/Prefabs/S4";
        private const string TechnicalStatus = "Technical Graybox - not final art";

        private Scene grayboxScene;

        [SetUp]
        public void SetUp()
        {
            Assert.That(File.Exists(ScenePath), Is.True, "S4-002 graybox scene is missing: " + ScenePath);
            grayboxScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            Assert.That(grayboxScene.IsValid(), Is.True);
        }

        [TearDown]
        public void TearDown()
        {
            if (grayboxScene.IsValid() && grayboxScene.isLoaded)
                EditorSceneManager.CloseScene(grayboxScene, true);
        }

        [Test]
        public void GeneratedSceneContainsFourRegionsWithSixPoisAndTwoRoutesEach()
        {
            var roots = grayboxScene.GetRootGameObjects();
            var sceneMarker = roots.Select(root => root.GetComponent<S4GrayboxSceneMarker>())
                .FirstOrDefault(marker => marker != null);
            Assert.That(sceneMarker, Is.Not.Null);
            Assert.That(sceneMarker.Status, Is.EqualTo(TechnicalStatus));
            Assert.That(sceneMarker.ContractVersion, Is.EqualTo(S4ContractVersion.InterfaceVersion));

            var regions = roots.SelectMany(root => root.GetComponentsInChildren<S4GrayboxRegion>(true)).ToArray();
            Assert.That(regions.Select(region => region.RegionId), Is.EquivalentTo(S4RegionIds.All));
            Assert.That(regions, Has.Length.EqualTo(4));

            foreach (var region in regions)
            {
                var pois = region.GetComponentsInChildren<S4GrayboxPoi>(true);
                var routes = region.GetComponentsInChildren<S4GrayboxRouteMarker>(true);
                Assert.That(pois, Has.Length.EqualTo(6), region.RegionId);
                Assert.That(routes, Has.Length.EqualTo(2), region.RegionId);
                Assert.That(pois.Select(poi => poi.Kind), Is.EquivalentTo(new[]
                {
                    S4GrayboxPoiKind.Entry,
                    S4GrayboxPoiKind.OrdinaryResource,
                    S4GrayboxPoiKind.Danger,
                    S4GrayboxPoiKind.HighValue,
                    S4GrayboxPoiKind.Exit,
                    S4GrayboxPoiKind.Landmark
                }), region.RegionId);
                Assert.That(routes.Select(route => route.RouteType), Is.EquivalentTo(new[] { "safe", "high_value" }),
                    region.RegionId);
            }
        }

        [Test]
        public void StablePoiIdsAndTechnicalStatusArePreservedInScene()
        {
            var expectedStablePoiByRegion = new Dictionary<string, string>
            {
                { S4RegionIds.Shallows, S4PoiIds.ShallowsSalvage },
                { S4RegionIds.Mangrove, S4PoiIds.MangroveCamp },
                { S4RegionIds.GarbageCurrent, S4PoiIds.GarbageCurrentWreck },
                { S4RegionIds.SkylineRuins, S4PoiIds.SkylineRuinsLandmark }
            };

            var regions = grayboxScene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<S4GrayboxRegion>(true));
            foreach (var region in regions)
            {
                Assert.That(region.Status, Is.EqualTo(TechnicalStatus), region.RegionId);
                Assert.That(region.StablePoiId, Is.EqualTo(expectedStablePoiByRegion[region.RegionId]), region.RegionId);
                Assert.That(region.GetComponentsInChildren<S4GrayboxPoi>(true)
                    .Single(poi => poi.Kind == S4GrayboxPoiKind.Landmark).StablePoiId,
                    Is.EqualTo(region.StablePoiId), region.RegionId);
                Assert.That(region.GetComponentsInChildren<S4GrayboxPoi>(true)
                    .All(poi => poi.Status == TechnicalStatus), Is.True, region.RegionId);
                Assert.That(region.GetComponentsInChildren<S4GrayboxRouteMarker>(true)
                    .All(route => route.Status == TechnicalStatus), Is.True, region.RegionId);
            }
        }

        [Test]
        public void GeneratedPointPrefabsContainResolvablePoiMarkers()
        {
            foreach (S4GrayboxPoiKind kind in Enum.GetValues(typeof(S4GrayboxPoiKind)))
            {
                var path = PrefabFolder + "/S4_GRAYBOX_POI_" + kind + ".prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(prefab, Is.Not.Null, path);
                var marker = prefab.GetComponent<S4GrayboxPoi>();
                Assert.That(marker, Is.Not.Null, path);
                Assert.That(marker.Kind, Is.EqualTo(kind), path);
                Assert.That(marker.Status, Is.EqualTo(TechnicalStatus), path);
            }
        }

        [Test]
        public void GeneratedSceneHasNoMissingScriptsAndDoesNotReferenceS1OrS3Objects()
        {
            var roots = grayboxScene.GetRootGameObjects();
            var allObjects = roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Select(transform => transform.gameObject);
            Assert.That(allObjects.Any(objectToCheck => objectToCheck.name.IndexOf("S1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                objectToCheck.name.IndexOf("S3", StringComparison.OrdinalIgnoreCase) >= 0), Is.False);

            var allComponents = roots.SelectMany(root => root.GetComponentsInChildren<Component>(true));
            Assert.That(allComponents.Any(component => component == null), Is.False);
            var dependencies = AssetDatabase.GetDependencies(ScenePath, true);
            var forbiddenPrefixes = new[] { "Assets/Scenes/S1/", "Assets/Scenes/S3/", "Assets/Prefabs/S1/",
                "Assets/Prefabs/S3/", "Assets/Art/S1/", "Assets/Art/S3/" };
            Assert.That(dependencies.Any(dependency => forbiddenPrefixes.Any(prefix =>
                dependency.StartsWith(prefix, StringComparison.Ordinal))), Is.False,
                "S4-002 must not depend on production S1/S3 scene, prefab or art assets.");
        }
    }
}