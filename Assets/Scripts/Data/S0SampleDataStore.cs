using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Aqua.Data
{
    /// <summary>Explicit-path example persistence, separate from the unchanged S0 schema 1 player save.</summary>
    public sealed class S0SampleDataStore
    {
        [Serializable]
        private sealed class Envelope
        {
            public int envelopeVersion = 1;
            public string payload;
            public string checksum;
        }

        public static bool TryReadJson(string json, out S0SampleData data, out string error)
        {
            data = null;
            error = null;
            try
            {
                if (string.IsNullOrWhiteSpace(json)) { error = "sample.json.empty"; return false; }
                var parsed = JsonUtility.FromJson<S0SampleData>(json);
                var errors = S0SampleDataValidator.Validate(parsed);
                if (errors.Count > 0) { error = string.Join(",", errors); return false; }
                data = parsed;
                return true;
            }
            catch (Exception ex) { error = "sample.json.invalid:" + ex.GetType().Name; return false; }
        }

        public bool Save(S0SampleData data, string path, out string error)
        {
            error = null;
            var errors = S0SampleDataValidator.Validate(data);
            if (errors.Count > 0) { error = string.Join(",", errors); return false; }
            string temp = null;
            try
            {
                if (!ValidPath(path)) { error = "sample.path.invalid"; return false; }
                var payload = JsonUtility.ToJson(data);
                var envelope = new Envelope { payload = payload, checksum = Checksum(payload) };
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                temp = path + ".tmp";
                File.WriteAllText(temp, JsonUtility.ToJson(envelope, true), Encoding.UTF8);
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
                return true;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                error = "sample.write.failed:" + ex.GetType().Name;
                return false;
            }
        }

        public bool Load(string path, out S0SampleData data, out string error)
        {
            data = null;
            error = null;
            try
            {
                if (!ValidPath(path)) { error = "sample.path.invalid"; return false; }
                if (!File.Exists(path)) { error = "sample.file.missing"; return false; }
                var envelope = JsonUtility.FromJson<Envelope>(File.ReadAllText(path, Encoding.UTF8));
                if (envelope == null || envelope.envelopeVersion != 1 || string.IsNullOrWhiteSpace(envelope.payload) ||
                    !string.Equals(envelope.checksum, Checksum(envelope.payload), StringComparison.OrdinalIgnoreCase))
                { error = "sample.envelope.invalid"; return false; }
                return TryReadJson(envelope.payload, out data, out error);
            }
            catch (Exception ex) { error = "sample.read.failed:" + ex.GetType().Name; return false; }
        }

        private static bool ValidPath(string path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
            string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Path.GetFileName(path), "s0_slot0.json", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Path.GetFileName(path), "s1_slot0.json", StringComparison.OrdinalIgnoreCase);

        private static string Checksum(string payload)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", "");
        }
    }
}
