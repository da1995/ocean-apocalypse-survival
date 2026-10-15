using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aqua.S1
{
    [Serializable]
    public sealed class S1BaseModuleData
    {
        public string id;
        public int kind;
        public Vector2Int cell;
        public int rotation;
        public int edge;
        public bool core;
        public bool legacy;
        public bool complete;
        public bool powered = true;
        public float health = 100f;
        public List<S1Amount> inputs = new List<S1Amount>();
    }

    [Serializable]
    public sealed class S1BaseJobData
    {
        public string id;
        public string type;
        public string recipeId;
        public string moduleId;
        public float remaining;
        public float duration;
        public bool paid;
        public List<S1Amount> inputs = new List<S1Amount>();
    }

    [Serializable]
    public sealed class S1BaseNpcData
    {
        public string id;
        public bool stationed;
    }

    [Serializable]
    public sealed class S1BasePurifierData
    {
        public bool active;
        public int remainingBatches;
        public float remainingSeconds;
    }

    [Serializable]
    public sealed class S1BaseWorldData
    {
        public int version = 1;
        public bool oceanWorld;
        public Vector3 hullPosition = new Vector3(-4f, 0f, 2f);
        public float hullHealth = 100f;
        public List<S1BaseModuleData> modules = new List<S1BaseModuleData>();
        public List<S1BaseJobData> jobs = new List<S1BaseJobData>();
        public List<S1BaseNpcData> npcs = new List<S1BaseNpcData>();
        public S1BasePurifierData purifier = new S1BasePurifierData();
    }
}
