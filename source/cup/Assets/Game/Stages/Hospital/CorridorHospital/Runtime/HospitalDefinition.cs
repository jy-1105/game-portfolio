using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CorridorHospital
{
    [Serializable] public sealed class HospitalPoint { public float[] position; public Vector3 Value { get { return HospitalDefinition.Vector(position); } } }
    [Serializable] public sealed class HospitalRoute
    {
        public string id, label, labelKo, kind, choiceId, side;
        public HospitalPoint[] points;
        public float Length { get { float value = 0f; for (int i = 1; points != null && i < points.Length; i++) value += Vector3.Distance(points[i - 1].Value, points[i].Value); return value; } }
        public Vector3 Sample(float distance, out Vector3 forward)
        {
            forward = Vector3.forward;
            if (points == null || points.Length == 0) return Vector3.zero;
            distance = Mathf.Max(0f, distance);
            for (int i = 1; i < points.Length; i++)
            {
                Vector3 a = points[i - 1].Value, delta = points[i].Value - a;
                float length = delta.magnitude;
                if (length < .0001f) continue;
                forward = delta / length;
                if (distance <= length) return a + forward * distance;
                distance -= length;
            }
            return points[points.Length - 1].Value;
        }
    }
    [Serializable] public sealed class HospitalSequenceStep { public string kind, id; }
    [Serializable] public sealed class HospitalChoice
    {
        public string id, leftRoute, rightRoute, safeSide = "right";
        public string leftLabel, rightLabel, leftLabelKo, rightLabelKo;
        public float previewDistance = 4f;
    }
    [Serializable] public sealed class HospitalEncounter
    {
        public string id, routeId, kind, actorId;
        public float warningDistanceAlongRoute, impactDistanceAlongRoute, endDistanceAlongRoute, crossingDistanceAlongRoute;
        [Range(0f, 1f)] public float strength = .4f;
        public float direction = 1f;
        public float[] pointA, pointB;
    }
    [Serializable] public sealed class HospitalRefill
    {
        public string routeId;
        public float distanceAlongRoute, amount = 30f, holdSeconds = 2f;
        public float[] dispenserPosition;
    }
    [Serializable] public sealed class HospitalDoor
    {
        public string id, routeId;
        public float approachDistanceAlongRoute, stopDistanceAlongRoute, planeDistanceAlongRoute, clearDistanceAlongRoute;
        public float[] position;
        public float yaw, clearWidth = 1.8f;
        public float openingSeconds = 1.2f, holdSeconds = 6.5f, closingSeconds = 1.2f, restartSeconds = 1.8f;
        public float closedSeconds = 2f, phaseOffsetSeconds = 0f;
        // 到着に合わせる扉（任意）。空なら phaseOffsetSeconds から普通に開閉を繰り返す。
        // 指定があれば1回のプレイごとに1つを選び、プレイヤーが arrivalTriggerDistance を過ぎるまで止まっている。
        // その後、到着の時刻に合わせて動く：
        //   "wait"    閉じて待ち、プレイヤーが扉の面に着いたとき、開くまでまだ waitLeadSeconds ある（止まって待つか、ぶつかる）
        //   "squeeze" 開いて待ち、着いたときに閉まる動きの squeezeClosingProgress まで進んでいる
        public string[] arrivalPatterns;
        public float arrivalTriggerDistance = 0f, waitLeadSeconds = .5f, squeezeClosingProgress = .55f;
    }
    [Serializable] public sealed class HospitalDefinition
    {
        public int version = 1;
        public string mapId, title;
        public float nominalSpeed = 1.1f;
        public float[] spawn, goal;
        public HospitalRoute[] routes;
        public HospitalSequenceStep[] sequence;
        public HospitalChoice[] choices;
        public HospitalEncounter[] encounters;
        public HospitalRefill refill;
        public HospitalDoor[] doors;

        public HospitalRoute Route(string id) { if (routes != null) foreach (var value in routes) if (value.id == id) return value; return null; }
        public HospitalChoice Choice(string id) { if (choices != null) foreach (var value in choices) if (value.id == id) return value; return null; }
        public static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        public static Vector3 Vector(float[] value)
        {
            if (value == null || value.Length != 3 || !Finite(value[0]) || !Finite(value[1]) || !Finite(value[2]))
                throw new InvalidDataException("Hospital map requires a finite three-value position.");
            return new Vector3(value[0], value[1], value[2]);
        }
        public static HospitalDefinition Parse(string json)
        {
            var value = JsonUtility.FromJson<HospitalDefinition>(json);
            if (value == null) throw new InvalidDataException("Hospital map gameplay data is empty.");
            value.Validate(); return value;
        }
        public void Validate()
        {
            Vector(spawn); Vector(goal);
            if (routes == null || routes.Length == 0 || sequence == null || sequence.Length == 0 || choices == null)
                throw new InvalidDataException("Hospital map routes, sequence or choices are missing.");
            if (!Finite(nominalSpeed) || nominalSpeed <= 0f) throw new InvalidDataException("Invalid nominal walking speed.");
            var ids = new HashSet<string>();
            foreach (var route in routes)
            {
                if (route == null || string.IsNullOrEmpty(route.id) || !ids.Add(route.id) || route.points == null || route.points.Length < 2)
                    throw new InvalidDataException("Invalid or duplicate route.");
                foreach (var point in route.points) { if (point == null) throw new InvalidDataException("Missing route point."); Vector(point.position); }
                if (route.Length < .01f) throw new InvalidDataException("Empty route: " + route.id);
            }
            ids.Clear();
            foreach (var choice in choices)
            {
                if (choice == null || string.IsNullOrEmpty(choice.id) || !ids.Add(choice.id) || Route(choice.leftRoute) == null || Route(choice.rightRoute) == null || choice.leftRoute == choice.rightRoute)
                    throw new InvalidDataException("Invalid or duplicate choice.");
                if (choice.safeSide != "left" && choice.safeSide != "right") throw new InvalidDataException("Choice requires an explicit default side.");
                if (!Finite(choice.previewDistance) || choice.previewDistance < 0f) throw new InvalidDataException("Invalid preview distance.");
            }
            foreach (var step in sequence)
                if (step == null || (step.kind == "route" ? Route(step.id) == null : step.kind != "choice" || Choice(step.id) == null))
                    throw new InvalidDataException("Unknown route/choice in sequence.");
            var previousEnds = new List<Vector3> { Vector(spawn) };
            foreach (var step in sequence)
            {
                var candidates = step.kind == "route" ? new[] { Route(step.id) } : new[] { Route(Choice(step.id).leftRoute), Route(Choice(step.id).rightRoute) };
                foreach (var route in candidates)
                    foreach (var endpoint in previousEnds)
                        if (Vector3.Distance(endpoint, route.points[0].Value) > .02f)
                            throw new InvalidDataException("Disconnected route transition: " + route.id);
                previousEnds.Clear();
                foreach (var route in candidates) previousEnds.Add(route.points[route.points.Length - 1].Value);
            }
            foreach (var endpoint in previousEnds)
                if (Vector3.Distance(endpoint, Vector(goal)) > .02f) throw new InvalidDataException("Final route does not reach the goal.");
            ids.Clear();
            if (encounters != null) foreach (var encounter in encounters)
            {
                HospitalRoute route = encounter == null ? null : Route(encounter.routeId);
                if (route == null || string.IsNullOrEmpty(encounter.id) || !ids.Add(encounter.id)) throw new InvalidDataException("Invalid encounter route/id.");
                float warning = encounter.warningDistanceAlongRoute, impact = encounter.impactDistanceAlongRoute, end = encounter.endDistanceAlongRoute;
                if (!Finite(warning) || !Finite(impact) || !Finite(end) || warning < 0f || warning >= impact || end <= impact || end > route.Length + .01f)
                    throw new InvalidDataException("Invalid encounter distances: " + encounter.id);
                if (!Finite(encounter.strength) || encounter.strength < 0f || encounter.strength > 1f || !Finite(encounter.direction))
                    throw new InvalidDataException("Invalid encounter strength/direction.");
                if (encounter.kind == "cart")
                {
                    Vector3 a = Vector(encounter.pointA), b = Vector(encounter.pointB), forward;
                    float crossingDistance = encounter.crossingDistanceAlongRoute > 0f ? encounter.crossingDistanceAlongRoute : impact;
                    if (!Finite(crossingDistance) || crossingDistance > route.Length) throw new InvalidDataException("Invalid cart crossing distance.");
                    Vector3 impactPoint = route.Sample(crossingDistance, out forward), ab = b - a;
                    if (ab.sqrMagnitude < .001f) throw new InvalidDataException("Actor crossing has no length.");
                    float t = Vector3.Dot(impactPoint - a, ab) / ab.sqrMagnitude;
                    if (t <= .01f || t >= .99f || Vector3.Distance(a + ab * t, impactPoint) > .08f)
                        throw new InvalidDataException("Actor path must cross the authored crossing distance: " + encounter.id);
                }
            }
            if (refill != null && !string.IsNullOrEmpty(refill.routeId))
            {
                var route = Route(refill.routeId);
                if (route == null || !Finite(refill.distanceAlongRoute) || refill.distanceAlongRoute < 0f || refill.distanceAlongRoute > route.Length || !Finite(refill.amount) || refill.amount <= 0f || !Finite(refill.holdSeconds) || refill.holdSeconds < 0f)
                    throw new InvalidDataException("Invalid refill service point.");
            }
            ids.Clear();
            if (doors != null) foreach (var door in doors)
            {
                var route = door == null ? null : Route(door.routeId);
                if (route == null || string.IsNullOrEmpty(door.id) || !ids.Add(door.id))
                    throw new InvalidDataException("Invalid automatic-door route or duplicate id.");
                Vector3 position = Vector(door.position), forward;
                float a = door.approachDistanceAlongRoute, s = door.stopDistanceAlongRoute;
                float p = door.planeDistanceAlongRoute, c = door.clearDistanceAlongRoute;
                if (!Finite(a) || !Finite(s) || !Finite(p) || !Finite(c) || a < 0f || s - a < 1.5f || p - s < .8f || c - p < .8f || c > route.Length - nominalSpeed * door.closingSeconds - .2f)
                    throw new InvalidDataException("Door needs a braking approach, safe stop and full-body clearance: " + door.id);
                if (door.arrivalPatterns != null && door.arrivalPatterns.Length > 0)
                {
                    foreach (string pattern in door.arrivalPatterns)
                        if (pattern != "wait" && pattern != "squeeze") throw new InvalidDataException("Unknown door arrival pattern '" + pattern + "': " + door.id);
                    if (!Finite(door.arrivalTriggerDistance) || door.arrivalTriggerDistance < 0f || door.arrivalTriggerDistance >= p ||
                        !Finite(door.waitLeadSeconds) || door.waitLeadSeconds < 0f || door.waitLeadSeconds >= door.closedSeconds ||
                        !Finite(door.squeezeClosingProgress) || door.squeezeClosingProgress <= 0f || door.squeezeClosingProgress >= 1f)
                        throw new InvalidDataException("Invalid door arrival timing: " + door.id);
                }
                if (!Finite(door.clearWidth) || door.clearWidth < 1.2f || !Finite(door.yaw) ||
                    !Finite(door.openingSeconds) || door.openingSeconds <= 0f || !Finite(door.holdSeconds) || door.holdSeconds < 0f ||
                    !Finite(door.closingSeconds) || door.closingSeconds <= 0f || !Finite(door.restartSeconds) || door.restartSeconds <= 0f ||
                    !Finite(door.closedSeconds) || door.closedSeconds <= 0f || !Finite(door.phaseOffsetSeconds) || door.phaseOffsetSeconds < 0f)
                    throw new InvalidDataException("Invalid automatic-door size or duration: " + door.id);
                Vector3 plane = route.Sample(p, out forward);
                if (Vector3.Distance(plane, position) > .03f || Mathf.Abs(Vector3.Dot(forward, Quaternion.Euler(0f, door.yaw, 0f) * Vector3.forward)) < .995f)
                    throw new InvalidDataException("Door plane must match its straight route crossing: " + door.id);
                Vector3 ignored;
                if (Vector3.Distance(route.Sample(s, out ignored), plane - forward * (p - s)) > .03f ||
                    Vector3.Distance(route.Sample(c, out ignored), plane + forward * (c - p)) > .03f)
                    throw new InvalidDataException("Door stop and clearance must be on the same straight segment: " + door.id);
                if (refill != null && refill.routeId == door.routeId && refill.distanceAlongRoute >= a && refill.distanceAlongRoute <= c + nominalSpeed * door.closingSeconds)
                    throw new InvalidDataException("Refill must be outside the door traversal: " + door.id);
                foreach (var other in doors)
                    if (other != door && other.routeId == door.routeId && other.approachDistanceAlongRoute > a && other.approachDistanceAlongRoute < c + nominalSpeed * door.closingSeconds + .1f)
                        throw new InvalidDataException("Automatic-door traversals overlap: " + door.id);
            }
        }
    }
}
