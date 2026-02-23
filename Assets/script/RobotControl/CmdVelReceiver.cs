using System;
using System.Collections.Concurrent;
using UnityEngine;

public class CmdVelReceiver : MonoBehaviour
{
    public WsClientSharp ws;
    public string topic = "/cmd_vel";
    [Tooltip("ROS2 type format: package/msg/Type. Leave empty for subscribe auto type.")]
    public string messageType = "geometry_msgs/msg/Twist";

    [Serializable]
    public struct Twist
    {
        public Vector3 linear;   // x,y,z
        public Vector3 angular;  // x,y,z
    }

    public event Action<Twist> OnCmdVel;

    private readonly ConcurrentQueue<Twist> _queue = new();

    [Serializable]
    private class Vector3Msg
    {
        public float x;
        public float y;
        public float z;
    }

    [Serializable]
    private class TwistMsg
    {
        public Vector3Msg linear;
        public Vector3Msg angular;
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
        ws.Subscribe(NormalizeTopic(topic), NormalizeRos2TypeOrNull(messageType));
    }

    private void OnPublish(string incomingTopic, string msgJson)
    {
        if (!string.Equals(NormalizeTopic(incomingTopic), NormalizeTopic(topic), StringComparison.Ordinal)) return;
        if (string.IsNullOrWhiteSpace(msgJson)) return;

        try
        {
            var msg = JsonUtility.FromJson<TwistMsg>(msgJson);
            if (msg?.linear == null || msg.angular == null) return;

            _queue.Enqueue(new Twist
            {
                linear = new Vector3(msg.linear.x, msg.linear.y, msg.linear.z),
                angular = new Vector3(msg.angular.x, msg.angular.y, msg.angular.z),
            });
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[CmdVelReceiver] Failed to parse Twist message: {ex.Message}");
        }
    }

    void Update()
    {
        bool has = false;
        Twist latest = default;

        while (_queue.TryDequeue(out var v))
        {
            latest = v;
            has = true;
        }

        if (has)
            OnCmdVel?.Invoke(latest);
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

        Debug.LogWarning($"[CmdVelReceiver] Ignore invalid ROS2 type '{s}'. Use 'package/msg/Type' or leave empty.");
        return null;
    }
}
