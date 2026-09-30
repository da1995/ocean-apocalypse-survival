using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Aqua.S1
{
    [Serializable]
    internal sealed class S1SaveEnvelope
    {
        public int envelopeVersion = 1;
        public string payload;
        public string checksum;
    }

    public readonly struct S1SaveResult
    {
        public readonly bool Succeeded;
        public readonly string Code;
        public readonly string Message;
        public readonly S1SaveData Data;
        public S1SaveResult(bool succeeded, string code, string message, S1SaveData data = null)
        {
            Succeeded = succeeded; Code = code; Message = message; Data = data;
        }
    }

    public sealed class S1SaveService
    {
        public const int CurrentSchemaVersion = 200;
        public const int LegacySchemaVersion = 100;
        private readonly string pathOverride;
        public S1SaveService(string path = null) { pathOverride = path; }
        public string DefaultPath => Path.Combine(Application.persistentDataPath, "s1_slot0.json");

        public S1SaveResult Save(S1SaveData data, string path = null)
        {
            var valid = Validate(data);
            if (!valid.Succeeded) return valid;
            var payload = JsonUtility.ToJson(data, false);
            var envelope = new S1SaveEnvelope { payload = payload, checksum = Checksum(payload) };
            var target = Resolve(path);
            var temp = target + ".tmp";
            try
            {
                var dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(temp, JsonUtility.ToJson(envelope, true), Encoding.UTF8);
                if (File.Exists(target)) File.Replace(temp, target, null); else File.Move(temp, target);
                return new S1SaveResult(true, "OK", "save.ok", data);
            }
            catch (Exception ex)
            {
                TryDelete(temp);
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.write:" + ex.GetType().Name);
            }
        }

        public S1SaveResult Load(string path = null)
        {
            var target = Resolve(path);
            if (!File.Exists(target)) return new S1SaveResult(false, "S1_SAVE_MISSING", "save.missing");
            try
            {
                var envelope = JsonUtility.FromJson<S1SaveEnvelope>(File.ReadAllText(target, Encoding.UTF8));
                if (envelope == null || string.IsNullOrWhiteSpace(envelope.payload) || string.IsNullOrWhiteSpace(envelope.checksum))
                    return new S1SaveResult(false, "S1_SAVE_CORRUPT", "save.envelope.invalid");
                if (!string.Equals(envelope.checksum, Checksum(envelope.payload), StringComparison.OrdinalIgnoreCase))
                    return new S1SaveResult(false, "S1_SAVE_CORRUPT", "save.checksum.invalid");
                var data = JsonUtility.FromJson<S1SaveData>(envelope.payload);
                var valid = Validate(data);
                return valid.Succeeded ? new S1SaveResult(true, "OK", "load.ok", data) : valid;
            }
            catch (Exception ex) { return new S1SaveResult(false, "S1_SAVE_CORRUPT", "save.read:" + ex.GetType().Name); }
        }

        public S1SaveResult Validate(S1SaveData data)
        {
            if (data == null || (data.schemaVersion != CurrentSchemaVersion && data.schemaVersion != LegacySchemaVersion))
                return new S1SaveResult(false, "S1_SAVE_VERSION_UNSUPPORTED", "save.version");
            if (!string.Equals(data.sceneId, "S1Gameplay", StringComparison.Ordinal)) return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.scene");
            if (data.vitals == null || data.inventory == null || data.facilities == null || data.recoveryItems == null ||
                data.production == null || data.recoveryCrate == null || data.progressFlags == null)
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.fields");
            if (data.production.remainingSeconds < 0f || !Finite(data.production.remainingSeconds) ||
                data.recoveryCrate.items == null)
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.production");
            if (!Finite(data.vitals.hp) || !Finite(data.vitals.hunger) || !Finite(data.vitals.thirst) || !Finite(data.vitals.stamina))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.vitals.numeric");
            if (data.inventory.Exists(x => x == null || string.IsNullOrWhiteSpace(x.itemId) || x.quantity <= 0) ||
                data.recoveryItems.Exists(x => x == null || string.IsNullOrWhiteSpace(x.itemId) || x.quantity <= 0) ||
                data.recoveryCrate.items.Exists(x => x == null || string.IsNullOrWhiteSpace(x.itemId) || x.quantity <= 0) ||
                data.facilities.Exists(x => x == null || string.IsNullOrWhiteSpace(x.facilityId)))
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.entries");
            if (float.IsNaN(data.position.x) || float.IsNaN(data.position.y) || float.IsNaN(data.position.z) ||
                float.IsInfinity(data.position.x) || float.IsInfinity(data.position.y) || float.IsInfinity(data.position.z) ||
                double.IsNaN(data.gameSeconds) || double.IsInfinity(data.gameSeconds) || data.gameSeconds < 0d)
                return new S1SaveResult(false, "S1_SAVE_REJECTED", "save.numeric");
            return new S1SaveResult(true, "OK", "save.valid", data);
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private string Resolve(string path) => string.IsNullOrWhiteSpace(path) ? (string.IsNullOrWhiteSpace(pathOverride) ? DefaultPath : pathOverride) : path;
        private static string Checksum(string payload)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", string.Empty);
        }
        private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    }
}
