using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Aqua.S4
{
    [Serializable]
    internal sealed class S4HullTideEnvelope
    {
        public int version;
        public string kind;
        public string payload;
        public string checksum;
    }
    public readonly struct S4HullTideSaveResult
    {
        public readonly bool Succeeded;
        public readonly string Code;
        public readonly string Message;
        public readonly S4HullTideSnapshot Snapshot;
        public S4HullTideSaveResult(bool succeeded, string code, string message, S4HullTideSnapshot snapshot = null)
        { Succeeded = succeeded; Code = code; Message = message; Snapshot = snapshot; }
    }

    /// <summary>
    /// Explicit, isolated backend slot only. No default player path, no legacy writes, no S1/S3 save registration.
    /// Version 1 uses a canonical JsonUtility payload with checksum; non-canonical/missing fields are rejected.
    /// This is not the full base-world/player save transaction and is not enabled by a gameplay scene yet.
    /// </summary>
    public sealed class S4HullTideSaveService
    {
        public const string Corrupt = "S4_HULL_TIDE_SAVE_CORRUPT";
        public const string Incompatible = "S4_HULL_TIDE_SAVE_INCOMPATIBLE";
        public const string WriteRejected = "S4_HULL_TIDE_SAVE_WRITE_REJECTED";
        public const string Missing = "S4_HULL_TIDE_SAVE_MISSING";
        public const string VersionUnsupported = "S4_HULL_TIDE_SAVE_VERSION_UNSUPPORTED";
        public const string Suffix = ".s4-expedition.json";
        public string Path { get; }
        public S4HullTideSaveService(string explicitPath)
        {
            if (string.IsNullOrWhiteSpace(explicitPath) || !explicitPath.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A separate explicit .s4-expedition.json path is required.", nameof(explicitPath));
            Path = System.IO.Path.GetFullPath(explicitPath);
        }
        public S4HullTideSaveResult Save(S4HullTideSession session)
        {
            if (session == null) return Failure(WriteRejected, "session.missing");
            string temp = null;
            try
            {
                var snapshot = session.Capture();
                if (!session.TryValidate(snapshot, out var error)) return Failure(WriteRejected, error);
                // Do not turn a foreign, corrupt, incompatible, or future-version slot into a new save.
                if (File.Exists(Path) && !Read(Path, session).Succeeded) return Failure(WriteRejected, "primary.protected");
                if (File.Exists(Path + ".bak") && !Read(Path + ".bak", session).Succeeded)
                    return Failure(WriteRejected, "backup.protected");
                var payload = JsonUtility.ToJson(snapshot);
                var envelope = new S4HullTideEnvelope { version = 1, kind = "s4.hull_tide", payload = payload, checksum = Hash(payload) };
                var directory = System.IO.Path.GetDirectoryName(Path);
                Directory.CreateDirectory(directory);
                temp = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                var bytes = new UTF8Encoding(false).GetBytes(JsonUtility.ToJson(envelope, true));
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                if (File.Exists(Path)) File.Replace(temp, Path, Path + ".bak");
                else File.Move(temp, Path);
                return new S4HullTideSaveResult(true, "OK", "save.ok", snapshot);
            }
            catch (Exception ex) { return Failure(WriteRejected, "save.write:" + ex.GetType().Name); }
            finally
            {
                if (temp != null && File.Exists(temp))
                { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
        }
        public S4HullTideSaveResult Load(S4HullTideSession session)
        {
            if (session == null) return Failure(Incompatible, "session.missing");
            var primary = Read(Path, session);
            if (primary.Succeeded || primary.Code == VersionUnsupported || primary.Code == Incompatible) return primary;
            var backup = Read(Path + ".bak", session);
            return backup.Succeeded ? new S4HullTideSaveResult(true, "OK", "load.recovered.backup", backup.Snapshot) : primary;
        }
        public S4HullTideSaveResult LoadAndRestore(S4HullTideSession session)
        {
            var loaded = Load(session);
            if (!loaded.Succeeded) return loaded;
            return session.TryRestore(loaded.Snapshot, out var error) ? loaded : Failure(Incompatible, error);
        }
        private static S4HullTideSaveResult Read(string file, S4HullTideSession session)
        {
            try
            {
                if (!File.Exists(file)) return Failure(Missing, "save.missing");
                if (new FileInfo(file).Length > 2 * 1024 * 1024) return Failure(Corrupt, "save.too.large");
                var envelope = JsonUtility.FromJson<S4HullTideEnvelope>(File.ReadAllText(file, Encoding.UTF8));
                if (envelope == null || envelope.kind != "s4.hull_tide" || envelope.version < 1)
                    return Failure(Corrupt, "save.envelope");
                if (envelope.version != 1) return Failure(VersionUnsupported, "save.envelope.version");
                if (string.IsNullOrEmpty(envelope.payload) || envelope.checksum != Hash(envelope.payload))
                    return Failure(Corrupt, "save.checksum");
                var snapshot = JsonUtility.FromJson<S4HullTideSnapshot>(envelope.payload);
                if (snapshot == null) return Failure(Corrupt, "save.payload");
                if (snapshot.version > 1) return Failure(VersionUnsupported, "save.snapshot.version");
                // Explicit canonical format: detects omitted, duplicated, additional or reordered payload fields.
                if (JsonUtility.ToJson(snapshot) != envelope.payload) return Failure(Corrupt, "save.payload.noncanonical");
                if (!session.TryValidate(snapshot, out var error)) return Failure(Incompatible, error);
                return new S4HullTideSaveResult(true, "OK", "load.ok", snapshot);
            }
            catch (Exception ex) { return Failure(Corrupt, "save.read:" + ex.GetType().Name); }
        }
        private static S4HullTideSaveResult Failure(string code, string message) => new S4HullTideSaveResult(false, code, message);
        private static string Hash(string payload)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", string.Empty);
        }
    }
}
