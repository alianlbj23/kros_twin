using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using WebSocketSharp;

/// <summary>
/// WebSocket client (websocket-sharp).
/// - Connect / disconnect
/// - Auto reconnect
/// - Thread-safe send (optional queue)
/// - Events for received messages
/// </summary>
[DisallowMultipleComponent]
public class WsClientSharp : MonoBehaviour
{
    [Header("Connection")]
    public string serverUrl = "ws://127.0.0.1:8767";
    public bool connectOnStart = true;

    [Header("Send Options")]
    [Tooltip("If true, outgoing sends are queued and flushed on Unity main thread in Update(). Recommended.")]
    public bool useSendQueue = true;

    public bool IsConnected => _ws != null && _ws.IsAlive;

    public event Action OnConnected;
    public event Action<string> OnTextMessage;
    public event Action<string> OnError;
    public event Action OnClosed;
    public event Action<string, string, string> OnRosbridgeOp;
    public event Action<string, string> OnRosbridgePublish;

    private WebSocket _ws;
    private bool _isConnecting;

    private readonly object _sendLock = new object();
    private readonly Queue<string> _textSendQueue = new Queue<string>();

    private void Start()
    {
        if (connectOnStart) Connect();
    }

    private void Update()
    {
        if (useSendQueue) FlushSendQueue();
    }

    public void Connect()
    {
        if (_ws != null)
        {
            if (_ws.ReadyState == WebSocketState.Connecting || _ws.ReadyState == WebSocketState.Open)
            {
                return;
            }

            Disconnect();
        }

        if (string.IsNullOrWhiteSpace(serverUrl))
        {
            OnError?.Invoke("serverUrl is empty");
            return;
        }

        _ws = new WebSocket(serverUrl);
        _isConnecting = true;

        _ws.OnOpen += (_, __) =>
        {
            _isConnecting = false;
            Debug.Log("[WsClientSharp] Connected");
            OnConnected?.Invoke();
        };

        _ws.OnMessage += (_, e) =>
        {
            if (e.IsText)
            {
                OnTextMessage?.Invoke(e.Data);
                DispatchRosbridgeText(e.Data);
            }
            else if (e.IsBinary)
            {
                Debug.LogWarning("[WsClientSharp] Binary frame ignored. rosbridge mode expects text JSON messages.");
            }
        };

        _ws.OnError += (_, e) =>
        {
            _isConnecting = false;
            var detail = e.Exception != null ? (" | " + e.Exception.GetType().Name + ": " + e.Exception.Message) : string.Empty;
            Debug.LogError("[WsClientSharp] Error: " + e.Message + detail);
            OnError?.Invoke(e.Message + detail);
        };

        _ws.OnClose += (_, e) =>
        {
            _isConnecting = false;
            Debug.Log($"[WsClientSharp] Closed (code={e.Code}, reason={e.Reason})");
            OnClosed?.Invoke();
        };

        _ws.ConnectAsync();
    }

    public void Disconnect()
    {
        if (_ws == null) return;

        try
        {
            _ws.CloseAsync();
        }
        catch { /* ignore */ }

        _isConnecting = false;
        _ws = null;
    }

    public void SendText(string message)
    {
        if (string.IsNullOrEmpty(message)) return;

        if (useSendQueue)
        {
            lock (_sendLock) _textSendQueue.Enqueue(message);
            return;
        }

        if (IsConnected) _ws.Send(message);
    }

    public void Advertise(string topic, string type)
    {
        if (string.IsNullOrWhiteSpace(topic) || string.IsNullOrWhiteSpace(type)) return;
        SendText(BuildJsonObject(
            JsonField.String("op", "advertise"),
            JsonField.String("topic", topic),
            JsonField.String("type", type)));
    }

    public void Unadvertise(string topic)
    {
        if (string.IsNullOrWhiteSpace(topic)) return;
        SendText(BuildJsonObject(
            JsonField.String("op", "unadvertise"),
            JsonField.String("topic", topic)));
    }

    public void Subscribe(string topic, string type = null, int? throttleRateMs = null, int? queueLength = null, string compression = null)
    {
        if (string.IsNullOrWhiteSpace(topic)) return;

        SendText(BuildJsonObject(
            JsonField.String("op", "subscribe"),
            JsonField.String("topic", topic),
            JsonField.OptionalString("type", type),
            JsonField.OptionalNumber("throttle_rate", throttleRateMs),
            JsonField.OptionalNumber("queue_length", queueLength),
            JsonField.OptionalString("compression", compression)));
    }

    public void Unsubscribe(string topic)
    {
        if (string.IsNullOrWhiteSpace(topic)) return;
        SendText(BuildJsonObject(
            JsonField.String("op", "unsubscribe"),
            JsonField.String("topic", topic)));
    }

    public void PublishRaw(string topic, string msgJson)
    {
        if (string.IsNullOrWhiteSpace(topic) || string.IsNullOrWhiteSpace(msgJson)) return;
        SendText(BuildJsonObject(
            JsonField.String("op", "publish"),
            JsonField.String("topic", topic),
            JsonField.RawJson("msg", msgJson)));
    }

    public void CallServiceRaw(string service, string argsJson = null, string id = null)
    {
        if (string.IsNullOrWhiteSpace(service)) return;

        SendText(BuildJsonObject(
            JsonField.String("op", "call_service"),
            JsonField.String("service", service),
            JsonField.OptionalRawJson("args", argsJson),
            JsonField.OptionalString("id", id)));
    }

    private void FlushSendQueue()
    {
        if (!IsConnected) return;

        lock (_sendLock)
        {
            while (_textSendQueue.Count > 0)
            {
                _ws.Send(_textSendQueue.Dequeue());
            }
        }
    }

    private void OnDestroy()
    {
        Disconnect();
    }

    private void DispatchRosbridgeText(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;

        string op = TryExtractTopLevelJsonString(json, "op");
        if (string.IsNullOrEmpty(op)) return;

        string topic = TryExtractTopLevelJsonString(json, "topic");
        OnRosbridgeOp?.Invoke(op, topic, json);

        if (!string.Equals(op, "publish", StringComparison.Ordinal)) return;

        string msgJson = TryExtractTopLevelJsonBlock(json, "msg");
        if (!string.IsNullOrWhiteSpace(topic) && !string.IsNullOrWhiteSpace(msgJson))
        {
            OnRosbridgePublish?.Invoke(topic, msgJson);
        }
    }

    private static string BuildJsonObject(params JsonField[] fields)
    {
        var sb = new StringBuilder(256);
        sb.Append('{');
        bool first = true;

        foreach (var field in fields)
        {
            if (!field.Include) continue;

            if (!first) sb.Append(',');
            first = false;

            sb.Append('"').Append(EscapeJson(field.Key)).Append('"').Append(':');
            if (field.IsRawJson)
            {
                sb.Append(field.Value);
            }
            else
            {
                sb.Append('"').Append(EscapeJson(field.Value)).Append('"');
            }
        }

        sb.Append('}');
        return sb.ToString();
    }

    private static string EscapeJson(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var sb = new StringBuilder(value.Length + 8);

        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4"));
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }

        return sb.ToString();
    }

    private static string TryExtractTopLevelJsonString(string json, string key)
    {
        if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(key)) return null;

        string needle = "\"" + key + "\"";
        int i = json.IndexOf(needle, StringComparison.Ordinal);
        if (i < 0) return null;

        int colon = json.IndexOf(':', i + needle.Length);
        if (colon < 0) return null;

        int start = colon + 1;
        while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
        if (start >= json.Length || json[start] != '"') return null;

        start++;
        int end = start;
        bool escaped = false;
        var sb = new StringBuilder();
        while (end < json.Length)
        {
            char c = json[end++];
            if (escaped)
            {
                sb.Append(c);
                escaped = false;
                continue;
            }

            if (c == '\\')
            {
                escaped = true;
                continue;
            }

            if (c == '"') return sb.ToString();
            sb.Append(c);
        }

        return null;
    }

    private static string TryExtractTopLevelJsonBlock(string json, string key)
    {
        if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(key)) return null;

        string needle = "\"" + key + "\"";
        int i = json.IndexOf(needle, StringComparison.Ordinal);
        if (i < 0) return null;

        int colon = json.IndexOf(':', i + needle.Length);
        if (colon < 0) return null;

        int start = colon + 1;
        while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
        if (start >= json.Length) return null;

        char first = json[start];
        if (first != '{' && first != '[') return null;

        int depth = 0;
        bool inString = false;
        bool escaped = false;
        for (int p = start; p < json.Length; p++)
        {
            char c = json[p];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') inString = false;
                continue;
            }

            if (c == '"')
            {
                inString = true;
                continue;
            }

            if (c == '{' || c == '[') depth++;
            else if (c == '}' || c == ']')
            {
                depth--;
                if (depth == 0)
                {
                    return json.Substring(start, p - start + 1);
                }
            }
        }

        return null;
    }

    private struct JsonField
    {
        public string Key { get; }
        public string Value { get; }
        public bool IsRawJson { get; }
        public bool Include { get; }

        private JsonField(string key, string value, bool isRawJson, bool include)
        {
            Key = key;
            Value = value;
            IsRawJson = isRawJson;
            Include = include;
        }

        public static JsonField String(string key, string value) => new JsonField(key, value, false, true);
        public static JsonField RawJson(string key, string rawJson) => new JsonField(key, rawJson, true, true);
        public static JsonField OptionalString(string key, string value) => new JsonField(key, value, false, !string.IsNullOrWhiteSpace(value));
        public static JsonField OptionalRawJson(string key, string rawJson) => new JsonField(key, rawJson, true, !string.IsNullOrWhiteSpace(rawJson));
        public static JsonField OptionalNumber(string key, int? value) => new JsonField(key, value?.ToString(), true, value.HasValue);
    }
}
