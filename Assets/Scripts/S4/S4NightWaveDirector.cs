using System.Collections.Generic;
using Aqua.Core;
using Aqua.S1;
using Aqua.S2;
using UnityEngine;

namespace Aqua.S4
{
    /// <summary>
    /// 夜间怪物潮调度：仅在夜晚于基地外海域刷出数波变异体，波数与每波数量随游戏天数
    /// （玩家成长的近似指标，暂无独立等级系统）递增；白昼与区域远征期间不刷怪。复用 S2 伏击型
    /// 行为体（自主潜伏/扑击/追击/结算掉落），本调度只负责生成、清场与玩家反击命中。
    /// 当前刷出的是技术验证灰盒体，非最终美术。
    /// </summary>
    internal sealed class S4NightWaveDirector
    {
        private readonly S1GameManager manager;
        private readonly S4RegionExpeditionController controller;
        private readonly Transform parent;
        private readonly List<S2Ambusher> active = new List<S2Ambusher>();

        private GameObject container;
        private Material monsterMaterial;
        private bool wasNight;
        private int wavesSpawnedTonight;
        private int maxWavesTonight;
        private float nextWaveCountdown;

        private const int MaxMonstersPerWave = 6;
        private const float SpawnRingRadius = 12f;
        private const float FirstWaveDelay = 4f;
        private const float BetweenWaveDelay = 9f;

        public S4NightWaveDirector(S1GameManager owner, S4RegionExpeditionController host, Transform parentTransform)
        {
            manager = owner;
            controller = host;
            parent = parentTransform;
        }

        public void Tick(float dt)
        {
            if (manager == null) return;
            var combatActive = IsNightCombatActive();
            if (!combatActive)
            {
                if (wasNight || active.Count > 0) EndNight();
                wasNight = false;
                return;
            }
            if (!wasNight) BeginNight();
            wasNight = true;

            PruneDead();

            if (active.Count > 0) return;                   // 当前波未清空，等待玩家消灭
            if (wavesSpawnedTonight >= maxWavesTonight) return; // 今晚波数已满

            nextWaveCountdown -= dt;
            if (nextWaveCountdown > 0f) return;
            SpawnWave();
        }

        private bool IsNightCombatActive()
        {
            if (manager == null || controller == null) return false;
            if (!manager.IsNight) return false;
            if (!manager.CanAct || manager.IsPaused) return false;
            if (controller.InExpedition) return false; // 远征区域内有独立敌人，开阔海域才刷夜潮
            return true;
        }

        private void BeginNight()
        {
            var day = DayIndex();
            wavesSpawnedTonight = 0;
            maxWavesTonight = Mathf.Clamp(2 + day / 3, 2, 4);
            nextWaveCountdown = FirstWaveDelay;
        }

        private void EndNight()
        {
            ClearActive();
            wavesSpawnedTonight = 0;
            nextWaveCountdown = FirstWaveDelay;
        }

        private int DayIndex()
        {
            var dayLength = S1ConfigRuntime.Current != null ? S1ConfigRuntime.Current.gameDaySeconds : 1440f;
            if (dayLength <= 0f) dayLength = 1440f;
            return Mathf.Max(1, (int)(manager.GameSeconds / dayLength) + 1);
        }

        // 每波数量随天数（等级近似）增长：第 1 天夜 2 只，之后每天 +1，封顶 6 只。
        private int MonstersThisWave() => Mathf.Clamp(1 + DayIndex(), 2, MaxMonstersPerWave);

        private void SpawnWave()
        {
            if (manager.Player == null) return;
            EnsureContainer();
            var count = MonstersThisWave();
            var center = manager.Player.Position;
            var startAngle = Random.value * Mathf.PI * 2f;
            for (var i = 0; i < count; i++)
            {
                var angle = startAngle + i * (Mathf.PI * 2f / count);
                var offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * SpawnRingRadius;
                var anchor = ClampToOcean(center + offset);
                anchor.y = center.y;
                var monster = SpawnMonster(anchor);
                if (monster != null) active.Add(monster);
            }
            wavesSpawnedTonight++;
            nextWaveCountdown = BetweenWaveDelay;
            manager.SetCombatStatus("夜间怪物潮 · 第 " + wavesSpawnedTonight + "/" + maxWavesTonight +
                " 波来袭（" + count + " 只）· 按 2 手枪射击，或持基础工具近战反击");
        }

        private S2Ambusher SpawnMonster(Vector3 anchor)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = "S4_TECH_GRAYBOX_NIGHT_WAVE_not_final_art";
            go.transform.SetParent(container.transform, false);
            go.transform.position = anchor;
            go.transform.localScale = new Vector3(1.1f, 0.5f, 1.1f);
            var renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                EnsureMaterial();
                if (monsterMaterial != null) renderer.sharedMaterial = monsterMaterial;
            }
            var ambusher = go.AddComponent<S2Ambusher>();
            ambusher.Configure(NightWaveConfig(), manager, anchor);
            return ambusher;
        }

        // 复用 S2 伏击型调参，使其更适合成群短兵相接：血量更低、警戒更远、掉落废料与弹药。
        private static S2AmbusherConfig NightWaveConfig() => new S2AmbusherConfig
        {
            hp = 22f,
            damage = 10f,
            alertRadius = 8f,
            windupSeconds = 0.9f,
            pounceSpeed = 5.2f,
            pounceSeconds = 0.55f,
            chaseSeconds = 7f,
            chaseSpeed = 3.3f,
            rainAttractFactor = 1f,
            respawnSeconds = 999f, // 由本调度统一管理刷新，S2 自带的重生计时在此不生效
            contactRange = 1.4f,
            dropAmmo = 2,
            dropScrap = 1
        };

        public void Dispose() => ClearActive();

        private void PruneDead()
        {
            for (var i = active.Count - 1; i >= 0; i--)
                if (active[i] == null || active[i].IsDead) active.RemoveAt(i);
        }

        private void ClearActive()
        {
            foreach (var monster in active)
                if (monster != null) Object.Destroy(monster.gameObject);
            active.Clear();
        }

        private void EnsureContainer()
        {
            if (container != null) return;
            container = new GameObject("S4_NightWaveMonsters");
            if (parent != null) container.transform.SetParent(parent, false);
        }

        private void EnsureMaterial()
        {
            if (monsterMaterial != null) return;
            var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            Shader shader = null;
            if (pipeline != null && pipeline.defaultShader != null) shader = pipeline.defaultShader;
            shader ??= Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            if (shader == null) return;
            monsterMaterial = new Material(shader) { name = "S4_NightWaveMonster_Compatible" };
            var color = new Color(0.46f, 0.26f, 0.52f);
            if (monsterMaterial.HasProperty("_BaseColor")) monsterMaterial.SetColor("_BaseColor", color);
            if (monsterMaterial.HasProperty("_Color")) monsterMaterial.SetColor("_Color", color);
        }

        private static Vector3 ClampToOcean(Vector3 position)
        {
            if (!AquaOceanWorld.Enabled) return position;
            position.x = Mathf.Clamp(position.x, AquaOceanWorld.MinX + 1f, AquaOceanWorld.MaxX - 1f);
            position.z = Mathf.Clamp(position.z, AquaOceanWorld.MinZ + 1f, AquaOceanWorld.MaxZ - 1f);
            return position;
        }
    }
}
