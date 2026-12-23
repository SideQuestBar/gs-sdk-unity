// Copyright (c) 2026 SideQuest Bar / Sealman Studio. MIT License.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SideQuestSDK.Internal
{
    /// <summary>The hidden object whose coroutines carry the requests.</summary>
    [AddComponentMenu("")]
    internal sealed class Runner : MonoBehaviour
    {
        static Runner s_Instance;

        // The calls without an answer yet, and what gives them one if it can't come any more.
        public readonly Dictionary<object, Action> Pending = new Dictionary<object, Action>();
        bool m_Quitting;

        public static Runner Get()
        {
            if (s_Instance != null && s_Instance.isActiveAndEnabled) return s_Instance;
            if (!Application.isPlaying) return null;
            var host = new GameObject("SideQuest") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(host);
            s_Instance = host.AddComponent<Runner>();
            return s_Instance;
        }

        void OnApplicationQuit()
        {
            m_Quitting = true;
        }

        // Some games destroy every object to start over, which ends the coroutines.
        // Whoever waits for them must not wait forever.
        void OnDisable()
        {
            if (m_Quitting) return;
            var pending = new List<Action>(Pending.Values);
            Pending.Clear();
            foreach (var cutOff in pending) cutOff();
        }
    }
}
