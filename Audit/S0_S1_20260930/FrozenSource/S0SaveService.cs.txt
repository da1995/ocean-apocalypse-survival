using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Aqua.Core;
using Aqua.Data;
using UnityEngine;

namespace Aqua.Save
{
    [Serializable]
    public sealed class S0Vector3Data
    {
        public float x;
        public float y;
        public float z;

        public S0Vector3Data() { }
        public S0Vector3Data(Vector3 value) { x = value.x; y = value.y; z = value.z; }
        public Vector3 ToVector3() => new Vector3(x, y, z);
    }

    [Serializable]
    public sealed class S0Vector2Data
    {
        public float x;
        public float z;

        public S0Vector2Data() { }
        public S0Vector2Data(Vector3 value) { x = value.x; z = value.z; }
        public Vector3 ToVector3() => new Vector3(x, 0f, z);
    }

    [Serializable]
    public sealed class S0SaveData
    {
        public int schemaVersion = 1;
        public string buildId;
        public string sceneId;
        public S0Vector3Data position;
        public S0Vector2Data facing;
        public double runtimeSeconds;
    }

    [Serializable]
    internal sealed class S0SaveEnvelope
    {
        public int envelopeVersion = 1;
        public string payload;
        public string checksum;
    }

    public readonly struct S0SaveResult
    {
        public readonly ErrorCode Code;
        public readonly string Message;
        public readonly S0SaveData Data;

        public S0SaveResult(ErrorCode code, string message, S0SaveData data = null)
        {
            Code = code;
            Message = message;
            Data = data;
        }

        public bool Succeeded => Code == ErrorCode.OK;
    }

    public sealed class S0SaveService
    {
        public const int CurrentSchemaVersion = 1;
        private const float PositionTolerance = S0NumericConstants.PositionTolerance;
        private readonly string pathOverride;

        public S0SaveService(string pathOverride = null)
        {
            this.pathOverride = pathOverride;
        }

        public string DefaultPath => Path.Combine(Application.persistentDataPath, "s0_slot0.json");

        public S0SaveResult Save(S0SaveData data, string path = null)
        {
            var validation = Validate(data);
            if (validation.Code != ErrorCode.OK)
                return validation;

            var payload = JsonUtility.ToJson(data, false);
            var envelope = new S0SaveEnvelope { payload = payload, checksum = ComputeChecksum(payload) };
            var json = JsonUtility.ToJson(envelope, true);
            var target = ResolvePath(path);
            var temp = target + ".tmp";
            try
            {
                var directory = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(temp, json, Encoding.UTF8);
                if (File.Exists(target))
                    File.Replace(temp, target, null);
                else
                    File.Move(temp, target);
                return new S0SaveResult(ErrorCode.OK, "save.ok", data);
            }
            catch (Exception ex)
            {
                TryDelete(temp);
                return new S0SaveResult(ErrorCode.SAVE_REJECTED, "save.write.failed:" + ex.GetType().Name);
            }
        }

        public S0SaveResult Load(string path = null)
        {
            var target = ResolvePath(path);
            if (!File.Exists(target))
                return new S0SaveResult(ErrorCode.SAVE_CORRUPT, "save.missing");
            try
            {
                var envelope = JsonUtility.FromJson<S0SaveEnvelope>(File.ReadAllText(target, Encoding.UTF8));
                if (envelope == null || string.IsNullOrWhiteSpace(envelope.payload) || string.IsNullOrWhiteSpace(envelope.checksum))
                    return new S0SaveResult(ErrorCode.SAVE_CORRUPT, "save.envelope.invalid");
                if (!string.Equals(envelope.checksum, ComputeChecksum(envelope.payload), StringComparison.OrdinalIgnoreCase))
                    return new S0SaveResult(ErrorCode.SAVE_CORRUPT, "save.checksum.invalid");
                var data = JsonUtility.FromJson<S0SaveData>(envelope.payload);
                if (data == null)
                    return new S0SaveResult(ErrorCode.SAVE_CORRUPT, "save.payload.invalid");
                if (data.schemaVersion != CurrentSchemaVersion)
                    return new S0SaveResult(ErrorCode.SAVE_VERSION_UNSUPPORTED, "save.version.unsupported");
                var validation = Validate(data);
                return validation.Code == ErrorCode.OK ? new S0SaveResult(ErrorCode.OK, "load.ok", data) : validation;
            }
            catch (Exception ex)
            {
                return new S0SaveResult(ErrorCode.SAVE_CORRUPT, "save.read.failed:" + ex.GetType().Name);
            }
        }

        public S0SaveResult Validate(S0SaveData data)
        {
            var config = S0RuntimeConfig.Current;
            if (!S0RuntimeConfig.IsReady || config == null)
                return new S0SaveResult(ErrorCode.SAVE_REJECTED, "save.config.unavailable");
            if (data == null || data.schemaVersion != CurrentSchemaVersion)
                return new S0SaveResult(ErrorCode.SAVE_VERSION_UNSUPPORTED, "save.version.unsupported");
            if (string.IsNullOrWhiteSpace(data.buildId) || string.IsNullOrWhiteSpace(data.sceneId))
                return new S0SaveResult(ErrorCode.SAVE_REJECTED, "save.requiredField.missing");
            if (data.position == null || data.facing == null)
                return new S0SaveResult(ErrorCode.SAVE_REJECTED, "save.vector.missing");
            if (float.IsNaN(data.position.x) || float.IsNaN(data.position.y) || float.IsNaN(data.position.z) ||
                float.IsInfinity(data.position.x) || float.IsInfinity(data.position.y) || float.IsInfinity(data.position.z))
                return new S0SaveResult(ErrorCode.SAVE_REJECTED, "save.position.invalid");
            if (data.position.x < config.minX + config.boundaryMargin - PositionTolerance ||
                data.position.x > config.maxX - config.boundaryMargin + PositionTolerance ||
                data.position.z < config.minZ + config.boundaryMargin - PositionTolerance ||
                data.position.z > config.maxZ - config.boundaryMargin + PositionTolerance)
                return new S0SaveResult(ErrorCode.SAVE_REJECTED, "save.position.outOfBounds");
            var facingLength = Mathf.Sqrt(data.facing.x * data.facing.x + data.facing.z * data.facing.z);
            if (facingLength < 0.99f || facingLength > 1.01f)
                return new S0SaveResult(ErrorCode.SAVE_REJECTED, "save.facing.invalid");
            if (data.runtimeSeconds < 0d || double.IsNaN(data.runtimeSeconds) || double.IsInfinity(data.runtimeSeconds))
                return new S0SaveResult(ErrorCode.SAVE_REJECTED, "save.runtime.invalid");
            return new S0SaveResult(ErrorCode.OK, "save.valid", data);
        }

        private static string ComputeChecksum(string payload)
        {
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(payload));
            return BitConverter.ToString(bytes).Replace("-", string.Empty);
        }

        private string ResolvePath(string path)
        {
            if (!string.IsNullOrWhiteSpace(path))
                return path;
            return string.IsNullOrWhiteSpace(pathOverride) ? DefaultPath : pathOverride;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
