using System;
using System.Collections.Concurrent;
using UnityEngine;

public class CarCFrontWheelReceiver : MonoBehaviour
{
    public WsClientSharp ws;
    public string topic = "/car_C_front_wheel";
    [Tooltip("Leave empty to let rosbridge infer type from topic.")]
    public string messageType = "";
    public bool verboseLog;

    public event Action<float[]> OnCarCArray;

    private readonly ConcurrentQueue<float[]> _queue = new();

    [Serializable]
    private class Float32MultiArrayMsg
    {
        public float[] data;
    }

    void OnEnable()
    {
        if (ws != null)
        {
            ws.OnConnected += OnConnected;
            ws.OnRosbridgePublish += OnPublish;
            if (ws.IsConnected) OnConnected();
        }
    }

    void OnDisable()
    {
        if (ws != null)
        {
            ws.OnConnected -= OnConnected;
            ws.OnRosbridgePublish -= OnPublish;
            ws.Unsubscribe(NormalizeTopic(topic));
        }
    }

    private void OnConnected()
    {
        string subTopic = NormalizeTopic(topic);
        string typeOrNull = NormalizeRos2TypeOrNull(messageType);
        ws.Subscribe(subTopic, typeOrNull);
        if (verboseLog)
        {
            Debug.Log($"[CarCFrontWheelReceiver] Subscribed: topic={subTopic}, type={(string.IsNullOrWhiteSpace(typeOrNull) ? "<auto>" : typeOrNull)}");
        }
    }

    private void OnPublish(string incomingTopic, string msgJson)
    {
        string expectedTopic = NormalizeTopic(topic);
        string actualTopic = NormalizeTopic(incomingTopic);
        if (!string.Equals(actualTopic, expectedTopic, StringComparison.Ordinal)) return;
        if (string.IsNullOrWhiteSpace(msgJson)) return;

        try
        {
            var msg = JsonUtility.FromJson<Float32MultiArrayMsg>(msgJson);
            if (msg?.data == null || msg.data.Length == 0) return;
            _queue.Enqueue(msg.data);

            if (verboseLog)
            {
                Debug.Log($"[CarCFrontWheelReceiver] Received {msg.data.Length} values from {actualTopic}");
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[CarCFrontWheelReceiver] Failed to parse message: {ex.Message}");
        }
    }

    void Update()
    {
        float[] latest = null;
        while (_queue.TryDequeue(out var v))
            latest = v;

        if (latest != null)
        {
            OnCarCArray?.Invoke(latest);
        }
    }

    private static string NormalizeTopic(string t)
    {
        if (string.IsNullOrWhiteSpace(t)) return "/";
        string s = t.Trim();
        if (!s.StartsWith("/")) s = "/" + s;
        if (s.Length > 1) s = s.TrimEnd('/');
        return s;
    }

    private static string NormalizeRos2TypeOrNull(string t)
    {
        if (string.IsNullOrWhiteSpace(t)) return null;

        string s = t.Trim();
        // rosbridge in ROS2 expects: package/msg/Type
        string[] parts = s.Split('/');
        if (parts.Length == 3 && parts[1] == "msg" &&
            !string.IsNullOrWhiteSpace(parts[0]) &&
            !string.IsNullOrWhiteSpace(parts[2]))
        {
            return s;
        }

        Debug.LogWarning($"[CarCFrontWheelReceiver] Ignore invalid ROS2 type '{s}'. Use 'package/msg/Type' or leave empty.");
        return null;
    }
}
