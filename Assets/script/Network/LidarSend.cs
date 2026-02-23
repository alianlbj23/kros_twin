using System;
using UnityEngine;

/// <summary>
/// Sends sensor_msgs/LaserScan over rosbridge JSON messages.
/// Depends on WsClientSharp and MS200KLiDARSim.
/// </summary>
[DisallowMultipleComponent]
public class LidarSend : MonoBehaviour
{
    [Header("Dependencies")]
    [Tooltip("WebSocket client used to send rosbridge messages.")]
    public WsClientSharp wsClient;

    [Tooltip("LiDAR simulator providing scan data.")]
    public MS200KLiDARSim lidar;

    [Header("ROSBridge")]
    public string topic = "/scan";
    public string messageType = "sensor_msgs/msg/LaserScan";

    [Header("Send Options")]
    public bool sendOnScanReady = true;

    [Tooltip("If true, replace non-finite ranges with rangeMax for JSON compatibility.")]
    public bool replaceInfinityWithRangeMax = true;

    [Serializable]
    private class RosTimeMsg
    {
        public int sec;
        public uint nanosec;
    }

    [Serializable]
    private class HeaderMsg
    {
        public RosTimeMsg stamp;
        public string frame_id;
    }

    [Serializable]
    private class LaserScanRosMsg
    {
        public HeaderMsg header;
        public float angle_min;
        public float angle_max;
        public float angle_increment;
        public float time_increment;
        public float scan_time;
        public float range_min;
        public float range_max;
        public float[] ranges;
        public float[] intensities;
    }

    private void OnEnable()
    {
        if (wsClient == null) wsClient = GetComponent<WsClientSharp>();
        if (lidar == null) lidar = GetComponent<MS200KLiDARSim>();

        if (wsClient != null)
        {
            wsClient.OnConnected += HandleConnected;
            if (wsClient.IsConnected) HandleConnected();
        }

        if (lidar != null)
        {
            lidar.OnScanReady += HandleScanReady;
        }
    }

    private void OnDisable()
    {
        if (wsClient != null)
        {
            wsClient.OnConnected -= HandleConnected;
            wsClient.Unadvertise(topic);
        }

        if (lidar != null)
        {
            lidar.OnScanReady -= HandleScanReady;
        }
    }

    private void HandleConnected()
    {
        wsClient.Advertise(topic, messageType);
    }

    private void HandleScanReady(MS200KLiDARSim.LaserScanMsg scan)
    {
        if (!sendOnScanReady) return;
        if (wsClient == null || !wsClient.IsConnected) return;
        if (scan.ranges == null || scan.ranges.Length == 0) return;

        float[] ranges = new float[scan.ranges.Length];
        for (int i = 0; i < scan.ranges.Length; i++)
        {
            float v = scan.ranges[i];
            if (!float.IsFinite(v))
            {
                v = replaceInfinityWithRangeMax ? scan.range_max : 0f;
            }
            ranges[i] = v;
        }

        float[] intensities;
        if (scan.intensities == null || scan.intensities.Length == 0)
        {
            intensities = Array.Empty<float>();
        }
        else
        {
            intensities = scan.intensities;
        }

        var msg = new LaserScanRosMsg
        {
            header = new HeaderMsg
            {
                stamp = new RosTimeMsg
                {
                    sec = scan.header.stamp.sec,
                    nanosec = scan.header.stamp.nanosec
                },
                frame_id = scan.header.frame_id
            },
            angle_min = scan.angle_min,
            angle_max = scan.angle_max,
            angle_increment = scan.angle_increment,
            time_increment = scan.time_increment,
            scan_time = scan.scan_time,
            range_min = scan.range_min,
            range_max = scan.range_max,
            ranges = ranges,
            intensities = intensities
        };

        wsClient.PublishRaw(topic, JsonUtility.ToJson(msg));
    }
}
