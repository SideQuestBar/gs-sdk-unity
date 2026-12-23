// Just enough of UnityEngine to run the SDK without Unity: a player loop with
// coroutines, web requests over HttpClient, and textures that are plain bytes.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UnityEngine
{
    public class Object
    {
        internal bool Destroyed;
        public static bool operator ==(Object a, Object b)
        {
            bool noA = a is null || a.Destroyed, noB = b is null || b.Destroyed;
            return noA || noB ? noA == noB : ReferenceEquals(a, b);
        }
        public static bool operator !=(Object a, Object b) { return !(a == b); }
        public override bool Equals(object o) { return this == o as Object; }
        public override int GetHashCode() { return 0; }
        public HideFlags hideFlags { get; set; }
        public static void DontDestroyOnLoad(Object o) { }
        public static void Destroy(Object o)
        {
            if (o is GameObject host) host.SetActive(false);
            o.Destroyed = true;
        }
    }

    [Flags] public enum HideFlags { None = 0, HideInHierarchy = 1 }

    public sealed class GameObject : Object
    {
        internal static readonly List<GameObject> All = new List<GameObject>();
        internal readonly List<MonoBehaviour> Components = new List<MonoBehaviour>();
        internal bool Active = true;
        public GameObject(string name) { All.Add(this); }
        public T AddComponent<T>() where T : MonoBehaviour, new()
        {
            var component = new T { Host = this };
            Components.Add(component);
            return component;
        }
        public void SetActive(bool active)
        {
            if (Active == active) return;
            Active = active;
            if (active) return;
            foreach (var component in Components)
            {
                component.Coroutines.Clear();
                component.Message("OnDisable");
            }
        }
    }

    public class MonoBehaviour : Object
    {
        internal GameObject Host;
        internal readonly List<Stack<IEnumerator>> Coroutines = new List<Stack<IEnumerator>>();
        public bool isActiveAndEnabled { get { return !Destroyed && !Host.Destroyed && Host.Active; } }

        public Coroutine StartCoroutine(IEnumerator routine)
        {
            Player.CheckThread();
            var stack = new Stack<IEnumerator>(new[] { routine });
            Coroutines.Add(stack);
            if (!Step(stack)) Coroutines.Remove(stack);
            return new Coroutine();
        }

        internal void Message(string name)
        {
            var method = GetType().GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (method != null) method.Invoke(this, null);
        }

        internal void Resume(bool endOfFrame)
        {
            foreach (var stack in Coroutines.ToArray())
            {
                var waitsFor = stack.Peek().Current;
                if (endOfFrame != waitsFor is WaitForEndOfFrame) continue;
                if (waitsFor is AsyncOperation operation && !operation.isDone) continue;
                if (waitsFor is WaitForSecondsRealtime wait && !wait.Over) continue;
                if (!Step(stack)) Coroutines.Remove(stack);
            }
        }

        static bool Step(Stack<IEnumerator> stack)
        {
            while (stack.Count > 0)
            {
                if (!stack.Peek().MoveNext()) stack.Pop();
                else if (stack.Peek().Current is IEnumerator nested) stack.Push(nested);
                else return true;
            }
            return false;
        }
    }

    public sealed class Coroutine { }
    public class AsyncOperation { public bool isDone { get; internal set; } }
    public sealed class WaitForEndOfFrame { }
    public sealed class WaitForSecondsRealtime
    {
        readonly Stopwatch m_Since = Stopwatch.StartNew();
        readonly float m_Seconds;
        public WaitForSecondsRealtime(float seconds) { m_Seconds = seconds; }
        internal bool Over { get { return m_Since.Elapsed.TotalSeconds >= m_Seconds; } }
    }

    /// <summary>The player loop: 200 frames a second.</summary>
    internal sealed class Player : SynchronizationContext
    {
        static readonly Player s_Context = new Player();
        static Thread s_Main;
        readonly ConcurrentQueue<(SendOrPostCallback, object)> m_Posted = new ConcurrentQueue<(SendOrPostCallback, object)>();

        public override void Post(SendOrPostCallback callback, object state) { m_Posted.Enqueue((callback, state)); }

        public static void CheckThread()
        {
            if (Thread.CurrentThread != s_Main) throw new InvalidOperationException("can only be called from the main thread.");
        }

        public static void Run(Func<Task> game)
        {
            s_Main = Thread.CurrentThread;
            SetSynchronizationContext(s_Context);
            var task = game();
            while (!task.IsCompleted) Frame();
            task.GetAwaiter().GetResult();
        }

        public static void Quit()
        {
            foreach (var component in Alive()) component.Message("OnApplicationQuit");
            foreach (var host in GameObject.All.ToArray()) Object.Destroy(host);
        }

        static void Frame()
        {
            foreach (var component in Alive()) component.Resume(false);
            while (s_Context.m_Posted.TryDequeue(out var posted)) posted.Item1(posted.Item2);
            foreach (var component in Alive()) component.Resume(true);
            Thread.Sleep(5);
        }

        static MonoBehaviour[] Alive()
        {
            return GameObject.All.Where(o => !o.Destroyed && o.Active).SelectMany(o => o.Components).ToArray();
        }
    }

    public static class Application
    {
        public static bool isPlaying = true;
        public static bool isBatchMode;
    }

    public static class Debug
    {
        public static readonly List<string> Logged = new List<string>();
        public static void Log(object message) { Logged.Add("log: " + message); }
        public static void LogWarning(object message) { Logged.Add("warning: " + message); }
        public static void LogException(Exception e) { Logged.Add("exception: " + e.Message); }
    }

    public static class Mathf
    {
        public static int Clamp(int value, int min, int max) { return Math.Clamp(value, min, max); }
        public static int Max(int a, int b) { return Math.Max(a, b); }
        public static float Pow(float a, float b) { return MathF.Pow(a, b); }
    }

    public readonly struct Rect { public Rect(float x, float y, float width, float height) { } }
    public static class Screen { public static int width = 64, height = 36; }

    public enum TextureFormat { RGB24, RGBA32, ARGB32, DXT1 }

    public sealed class Texture2D : Object
    {
        public readonly int width, height;
        public readonly TextureFormat format;
        public bool isReadable = true;
        internal byte[] Bytes;
        public Texture2D(int width, int height, TextureFormat format, bool mipChain)
        {
            this.width = width;
            this.height = height;
            this.format = format;
            Bytes = new byte[width * height * (format == TextureFormat.RGB24 ? 3 : 4)];
        }
        public Experimental.Rendering.GraphicsFormat graphicsFormat
        {
            get { return format == TextureFormat.RGB24 ? Experimental.Rendering.GraphicsFormat.R8G8B8_SRGB : Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB; }
        }
        public void ReadPixels(Rect source, int x, int y, bool recalculateMipMaps) { Array.Fill(Bytes, (byte)'s'); }
        public byte[] GetRawTextureData() { return GetPixelData<byte>(0).ToArray(); }
        public Unity.Collections.NativeArray<T> GetPixelData<T>(int mipLevel) where T : struct
        {
            if (!isReadable) throw new UnityException("Texture is not readable");
            return new Unity.Collections.NativeArray<T>((T[])(object)Bytes);
        }
    }

    public sealed class UnityException : Exception { public UnityException(string message) : base(message) { } }

    /// <summary>A "JPEG" is its signature, then what was encoded and on which thread.</summary>
    public static class ImageConversion
    {
        internal static string Last;
        public static byte[] EncodeArrayToJPG(Array array, Experimental.Rendering.GraphicsFormat format, uint width, uint height, uint rowBytes = 0, int quality = 75)
        {
            var bytes = (byte[])array;
            Last = format + " " + width + "x" + height + " q" + quality + " " + (char)bytes[0]
                + (SynchronizationContext.Current is Player ? " main" : " worker");
            return new byte[] { 0xFF, 0xD8, 0xFF }.Concat(Encoding.UTF8.GetBytes(Last)).ToArray();
        }

        public static byte[] EncodeToJPG(this Texture2D texture, int quality)
        {
            if (texture.format == TextureFormat.DXT1) return null;
            if (!texture.isReadable) throw new UnityException("Texture is not readable");
            return EncodeArrayToJPG(texture.Bytes, texture.graphicsFormat, (uint)texture.width, (uint)texture.height, 0, quality);
        }
    }

    public enum RuntimeInitializeLoadType { SubsystemRegistration }
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute { public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType type) { } }
    public sealed class AddComponentMenu : Attribute { public AddComponentMenu(string menu) { } }
    public sealed class HeaderAttribute : Attribute { public HeaderAttribute(string header) { } }
}

namespace UnityEngine.Experimental.Rendering
{
    public enum GraphicsFormat { None, R8G8B8_SRGB, R8G8B8A8_SRGB }
}

namespace UnityEngine.Scripting
{
    [AttributeUsage(AttributeTargets.Assembly)] public sealed class AlwaysLinkAssemblyAttribute : Attribute { }
}

namespace Unity.Collections
{
    public readonly struct NativeArray<T> where T : struct
    {
        readonly T[] m_Items;
        internal NativeArray(T[] items) { m_Items = items; }
        public T[] ToArray() { return (T[])m_Items.Clone(); }
    }
}

namespace UnityEngine.Networking
{
    public sealed class UploadHandlerRaw
    {
        internal readonly byte[] Data;
        public string contentType { get; set; }
        public UploadHandlerRaw(byte[] data) { Data = data; }
    }
    public sealed class DownloadHandlerBuffer { public string text { get; internal set; } }
    public sealed class UnityWebRequestAsyncOperation : AsyncOperation { }

    public sealed class UnityWebRequest : IDisposable
    {
        public enum Result { InProgress, Success, ConnectionError, ProtocolError }
        /// <summary>Player Settings → Allow downloads over HTTP.</summary>
        internal static bool AllowHttp = true;
        internal static int Open;
        static readonly HttpClient s_Client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        readonly HttpRequestMessage m_Request;
        public UploadHandlerRaw uploadHandler { get; set; }
        public DownloadHandlerBuffer downloadHandler { get; set; }
        public int timeout { get; set; }
        public long responseCode { get; private set; }
        public Result result { get; private set; }
        public string error { get; private set; }

        public UnityWebRequest(string url, string method)
        {
            m_Request = new HttpRequestMessage(new HttpMethod(method), new Uri(url));
            Open++;
        }

        public void SetRequestHeader(string name, string value)
        {
            if (value.Any(c => c < ' ')) throw new ArgumentException("Header value contains invalid characters");
            m_Request.Headers.TryAddWithoutValidation(name, value);
        }

        public UnityWebRequestAsyncOperation SendWebRequest()
        {
            if (!AllowHttp && m_Request.RequestUri.Scheme == "http") throw new InvalidOperationException("Insecure connection not allowed");
            if (uploadHandler != null)
            {
                m_Request.Content = new ByteArrayContent(uploadHandler.Data);
                m_Request.Content.Headers.TryAddWithoutValidation("Content-Type", uploadHandler.contentType);
            }
            var operation = new UnityWebRequestAsyncOperation();
            Send(operation);
            return operation;
        }

        async void Send(UnityWebRequestAsyncOperation operation)
        {
            try
            {
                using (var timer = new CancellationTokenSource(TimeSpan.FromSeconds(timeout)))
                using (var response = await s_Client.SendAsync(m_Request, timer.Token))
                {
                    downloadHandler.text = await response.Content.ReadAsStringAsync();
                    responseCode = (long)response.StatusCode;
                    result = responseCode < 400 ? Result.Success : Result.ProtocolError;
                }
            }
            catch (OperationCanceledException) { result = Result.ConnectionError; error = "Request timeout"; }
            catch (HttpRequestException) { result = Result.ConnectionError; error = "Cannot connect to destination host"; }
            operation.isDone = true;
        }

        public void Dispose() { Open--; m_Request.Dispose(); }
    }
}
