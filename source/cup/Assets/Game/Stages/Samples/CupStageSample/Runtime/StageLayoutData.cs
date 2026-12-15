using System;
using UnityEngine;

namespace CupStageSample
{
    // 同じメートル単位の JSON から、Unity の仮配置とデザイン画像の両方を作る。
    [Serializable] public sealed class StageLayoutData
    {
        public string title;
        public string units;
        public StageObjectData[] objects;
        public StageSpawnData spawn;
        public StageGoalData goal;
        public StageChildData child;
        public StageRefillData refill;
        public StageGoalData waiting_bay;
        public StageRouteData[] routes;
        public StageHazardData[] hazards;
        public StageCheckpointData[] checkpoints;
        public StagePlayerData player;
        public StageSignData[] signs;
        public StageBoundsData footprint;
    }

    [Serializable] public sealed class StageObjectData
    {
        public string name;
        public string kind;
        public float[] position;
        public float[] size;
        public float rotation_y;
        public float[] color;
        public bool collider;
    }

    [Serializable] public sealed class StageSpawnData
    {
        public float[] position;
        public float yaw;
    }

    [Serializable] public sealed class StagePlayerData
    {
        public float height = 1.7f;
        public float radius = 0.25f;
        public float eye_height = 1.58f;
        public float walk_speed = 1.1f;
        public float brisk_speed = 2f;
    }

    [Serializable] public sealed class StageSignData
    {
        public string label;
        public float[] position;
        public float[] color;
    }

    [Serializable] public sealed class StageBoundsData
    {
        public float[] min;
        public float[] max;
    }

    [Serializable] public sealed class StageGoalData
    {
        public float[] position;
        public float[] size;
        public float stable_hold_seconds = 2f;
    }

    [Serializable] public sealed class StageRefillData
    {
        public string label;
        public float[] position;
        public int uses = 1;
        public float hold_seconds = 2f;
        public float amount_percent = 30f;
        public float interaction_radius = 0.9f;
    }

    [Serializable] public sealed class StageWaypointData { public float[] position; }

    [Serializable] public sealed class StageRouteData
    {
        public string id;
        public float[] color;
        public StageWaypointData[] points;
    }

    [Serializable] public sealed class StageChildData
    {
        public float[] position;
        public float height = 1.05f;
        public float radius = 0.18f;
        public StageWaypointData[] path;
        public float speed = 0.65f;
        public float wait_seconds = 1.6f;
    }

    [Serializable] public sealed class StageHazardData
    {
        public string name;
        public string kind;
        public float[] position;
        public float[] size;
        public float height = 1.05f;
        public float radius = 0.18f;
        public StageWaypointData[] path;
        public float speed = 0.65f;
        public float wait_seconds = 1.6f;
        public float anticipation_seconds = 0.6f;
        public float start_delay;
    }

    [Serializable] public sealed class StageCheckpointData
    {
        public string id;
        public string label;
        public float[] position;
        public float[] size;
    }

    public static class StageVectors
    {
        public static Vector3 Read(float[] values)
        {
            return values != null && values.Length >= 3
                ? new Vector3(values[0], values[1], values[2]) : Vector3.zero;
        }
    }
}
