using Aqua.Data;
using UnityEngine;

namespace Aqua.SceneFlow
{
    public sealed class S0TestInteractable : MonoBehaviour
    {
        [SerializeField] private string targetId = "s0.test.interaction";
        private S0ConfigData config;
        public string TargetId => targetId;
        public float InteractionRadius => config == null ? 0f : config.interactionRadius;
        public Transform Anchor => transform;

        private void OnEnable()
        {
            config = S0RuntimeConfig.Current;
            if (config == null)
            {
                Debug.LogError("S0 interactable disabled: runtime configuration is not initialized.", this);
                enabled = false;
            }
        }
    }
}
