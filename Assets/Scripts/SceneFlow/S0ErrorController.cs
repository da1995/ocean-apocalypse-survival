using Aqua.Core;
using UnityEngine;

namespace Aqua.SceneFlow
{
    public sealed class S0ErrorController : MonoBehaviour
    {
        private Font chineseFont;

        private void Awake()
        {
            chineseFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "Noto Sans CJK SC", "Arial Unicode MS" }, 20);
            if (chineseFont != null) chineseFont.RequestCharactersInTexture("场景加载失败请查看游戏日志并重新启动", 20);
        }

        private void OnDestroy()
        {
            if (chineseFont != null) Destroy(chineseFont);
        }

        private void Start() => S0WorldState.Current = GameStateId.Error;

        private void OnGUI()
        {
            var style = new GUIStyle(GUI.skin.label) { font = chineseFont, fontSize = 20, alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(0, Screen.height * 0.40f, Screen.width, 40), "场景加载失败", style);
            GUI.Label(new Rect(0, Screen.height * 0.47f, Screen.width, 30), "请查看游戏日志并重新启动游戏", style);
        }
    }
}
