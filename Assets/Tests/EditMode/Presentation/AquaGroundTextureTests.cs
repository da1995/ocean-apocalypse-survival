using Aqua.Presentation;
using NUnit.Framework;
using UnityEngine;

namespace Aqua.Tests.Presentation
{
    public sealed class AquaGroundTextureTests
    {
        [TestCase("sea", "deep_ocean")]
        [TestCase("wood", "raft_deck_api")]
        public void GroundSkinUsesAuthoredTextureInsteadOfProceduralFallback(string key, string resourceKey)
        {
            var authored = Resources.Load<Texture2D>("AquaSprites/Ground/" + resourceKey);
            Assert.That(authored, Is.Not.Null, "Missing authored ground texture " + resourceKey);
            Assert.That(AquaSpriteFactory.GroundTexture(key), Is.SameAs(authored));
        }

        [TestCase("AquaSprites/Ground/deep_ocean.png")]
        [TestCase("AquaSprites/Ground/raft_deck_api.png")]
        public void AuthoredGroundTextureUsesRepeatableRuntimeImport(string path)
        {
            var importer = UnityEditor.AssetImporter.GetAtPath("Assets/Resources/" + path)
                as UnityEditor.TextureImporter;
            Assert.That(importer, Is.Not.Null, "Missing texture importer for " + path);
            Assert.That(importer.textureType, Is.EqualTo(UnityEditor.TextureImporterType.Default));
            Assert.That(importer.filterMode, Is.EqualTo(FilterMode.Bilinear));
            Assert.That(importer.wrapMode, Is.EqualTo(TextureWrapMode.Repeat));
            Assert.That(importer.mipmapEnabled, Is.True);
        }
    }
}
