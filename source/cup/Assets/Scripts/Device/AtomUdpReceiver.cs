using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

public class AtomUdpReceiver : MonoBehaviour, IImuInputProvider
{
    [Header("UDP通信")]
    public int port = 5005;
    [Tooltip("受信が途切れてから切断と判定するまでの時間（秒）。")]
    public float connectionTimeout = 1.0f;

    [Header("受信したIMUの値")]
    public Vector3 accel;
    public Vector3 gyro;

    [Header("デバッグ表示")]
    public bool showDebugLog = false;
    public string lastMessage;
    public float lastReceiveTime;

    public bool IsConnected => IsReceiving();

    // 重力の向きから角度を求めるため、加速度の単位に依存しない。
    public float RawRollDeg => Mathf.Atan2(accel.y, accel.z) * Mathf.Rad2Deg;
    public float RawPitchDeg => Mathf.Atan2(-accel.x, Mathf.Sqrt(accel.y * accel.y + accel.z * accel.z)) * Mathf.Rad2Deg;
    public float RawYawDeg => 0f; // 加速度だけでは方位を求められない。
    public float GyroMagnitude => gyro.magnitude;

    private UdpClient udpClient;
    private IPEndPoint remoteEndPoint;

    void Start()
    {
        try
        {
            udpClient = new UdpClient(port);
            udpClient.Client.Blocking = false;
            remoteEndPoint = new IPEndPoint(IPAddress.Any, port);
            Debug.Log("ATOM UDP Receiver started on port: " + port);
        }
        catch (Exception e)
        {
            Debug.LogError("UDP start failed: " + e.Message);
        }
    }

    void Update()
    {
        if (udpClient == null) return;
        try
        {
            while (udpClient.Available > 0)
            {
                byte[] data = udpClient.Receive(ref remoteEndPoint);
                string message = Encoding.UTF8.GetString(data);
                lastMessage = message;
                lastReceiveTime = Time.time;
                ParseMessage(message);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("UDP receive error: " + e.Message);
        }
    }

    void ParseMessage(string message)
    {
        string[] values = message.Split(',');
        if (values.Length < 6) return;
        try
        {
            float ax = float.Parse(values[0], CultureInfo.InvariantCulture);
            float ay = float.Parse(values[1], CultureInfo.InvariantCulture);
            float az = float.Parse(values[2], CultureInfo.InvariantCulture);
            float gx = float.Parse(values[3], CultureInfo.InvariantCulture);
            float gy = float.Parse(values[4], CultureInfo.InvariantCulture);
            float gz = float.Parse(values[5], CultureInfo.InvariantCulture);

            accel = new Vector3(ax, ay, az);
            gyro = new Vector3(gx, gy, gz);

            if (showDebugLog)
                Debug.Log($"ACC: {accel} / GYRO: {gyro}");
        }
        catch
        {
            Debug.LogWarning("Failed to parse UDP message: " + message);
        }
    }

    public bool IsReceiving() => Time.time - lastReceiveTime < connectionTimeout;

    void OnApplicationQuit()
    {
        udpClient?.Close();
        udpClient = null;
    }
}
