// Copyright (c) 2026 SideQuest Bar / Sealman Studio. MIT License.
using UnityEngine;

namespace SideQuestSDK.Internal
{
    /// <summary>The hidden object whose coroutines carry the requests.</summary>
    [AddComponentMenu("")]
    internal sealed class Runner : MonoBehaviour
    {
        static Runner s_Instance;

        public static Runner Get()
        {
            if (s_Instance != null) return s_Instance;
            if (!Application.isPlaying) return null;
            var host = new GameObject("SideQuest") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(host);
            s_Instance = host.AddComponent<Runner>();
            return s_Instance;
        }
    }
}
