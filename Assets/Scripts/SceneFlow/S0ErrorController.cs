using Aqua.Core;
using UnityEngine;

namespace Aqua.SceneFlow
{
    public sealed class S0ErrorController : MonoBehaviour
    {
        private void Start() => S0WorldState.Current = GameStateId.Error;

        private void OnGUI()
        {
            var style = new GUIStyle(GUI.skin.label) { fontSize = 20, alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(0, Screen.height * 0.40f, Screen.width, 40), "S0 ERROR · SCENE_LOAD_FAILED", style);
            GUI.Label(new Rect(0, Screen.height * 0.47f, Screen.width, 30), "请查看 Player.log 并返回 Title", style);
        }
    }
}
