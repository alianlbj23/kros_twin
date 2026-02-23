using System;
using System.Collections.Concurrent;
using UnityEngine;

/// <summary>
/// Bidirectional WebSocket channel for /car_C_front_wheel.
/// - Receives std_msgs/Float32MultiArray from rosbridge and exposes latest values.
/// - Sends std_msgs/Float32MultiArray via rosbridge publish.
///
/// Requires WsClientSharp on the same GameObject (websocket-sharp).
/// </summary>
[DisallowMultipleComponent]
public class CarFrontWheelWsChannel : MonoBehaviour
{
    [Header("Ws Client")]
    public WsClientSharp wsClient;

    [Header("Receive State")]
    [Tooltip("Latest received data from /car_C_front_wheel (float32[]).")]
    public float[] latestData = Array.Empty<float>();

    [Tooltip("Set true when a new frame arrives. Auto-cleared in LateUpdate.")]
    public bool hasNewFrame;

    [Header("Send Options")]
    [Tooltip("If true, sends data once on Start for quick testing.")]
    public bool sendTestOnStart;
    public float[] testPayload = new float[] { 1f, 2f, 3f };

    [Header("ROSBridge")]
    public string receiveTopic = "/car_C_front_wheel";
    public string sendTopic = "/car_C_front_wheel";
    [Tooltip("ROS2 type format: package/msg/Type. Leave empty for subscribe auto type.")]
    public string messageType = "std_msgs/msg/Float32MultiArray";

    private readonly ConcurrentQueue<float[]> _queue = new();

    [Serializable]
    private class Float32MultiArrayMsg
    {
        public float[] data;
    }

    private void Awake()
    {
        if (wsClient == null) wsClient = GetComponent<WsClientSharp>();
        if (wsClient == null)
        {
            Debug.LogError("[CarFrontWheelWsChannel] Missing WsClientSharp component.");
            enabled = false;
            return;
        }
    }

    private void Start()
    {
        wsClient.OnConnected += HandleConnected;
        wsClient.OnRosbridgePublish += HandlePublish;

        if (wsClient.IsConnected) HandleConnected();

        if (sendTestOnStart)
        {
            SendFloatArray(testPayload);
        }
    }

    private void Update()
    {
        float[] latest = null;
        while (_queue.TryDequeue(out var data)) latest = data;

        if (latest != null)
        {
            latestData = latest;
            hasNewFrame = true;
        }
    }

    private void LateUpdate()
    {
        // Reset the flag so consumers can poll it per-frame.
        hasNewFrame = false;
    }

    private void OnDestroy()
    {
        if (wsClient != null)
        {
            wsClient.OnConnected -= HandleConnected;
            wsClient.OnRosbridgePublish -= HandlePublish;
            wsClient.Unsubscribe(receiveTopic);
            wsClient.Unadvertise(sendTopic);
        }
    }

    private void HandleConnected()
    {
        string subTopic = NormalizeTopic(receiveTopic);
        string pubTopic = NormalizeTopic(sendTopic);
        string typeOrNull = NormalizeRos2TypeOrNull(messageType);

        wsClient.Subscribe(subTopic, typeOrNull);
        if (!string.IsNullOrWhiteSpace(typeOrNull))
        {
            wsClient.Advertise(pubTopic, typeOrNull);
        }
        else
        {
            Debug.LogWarning("[CarFrontWheelWsChannel] messageType is empty/invalid. Subscribe uses auto type, Advertise is skipped.");
        }
    }

    private void HandlePublish(string topic, string msgJson)
    {
        if (!string.Equals(topic, receiveTopic, StringComparison.Ordinal)) return;
        if (string.IsNullOrWhiteSpace(msgJson)) return;

        try
        {
            var msg = JsonUtility.FromJson<Float32MultiArrayMsg>(msgJson);
            if (msg?.data == null || msg.data.Length == 0) return;
            _queue.Enqueue(msg.data);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[CarFrontWheelWsChannel] Failed to parse Float32MultiArray: {ex.Message}");
        }
    }

    public void SendFloatArray(float[] values)
    {
        if (wsClient == null || values == null || values.Length == 0) return;
        wsClient.PublishRaw(NormalizeTopic(sendTopic), JsonUtility.ToJson(new Float32MultiArrayMsg { data = values }));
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
        string[] parts = s.Split('/');
        if (parts.Length == 3 && parts[1] == "msg" &&
            !string.IsNullOrWhiteSpace(parts[0]) &&
            !string.IsNullOrWhiteSpace(parts[2]))
        {
            return s;
        }

        Debug.LogWarning($"[CarFrontWheelWsChannel] Ignore invalid ROS2 type '{s}'. Use 'package/msg/Type' or leave empty.");
        return null;
    }
}
