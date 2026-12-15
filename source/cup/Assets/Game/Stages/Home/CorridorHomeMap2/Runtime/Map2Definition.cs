using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CorridorHomeMap2
{
    [Serializable] public sealed class Map2Point { public float[] position; public Vector3 Value { get { return Map2Definition.Vector(position); } } }
    [Serializable] public sealed class Map2Route
    {
        public string id, label, labelKo, kind, choiceId, side;
        public Map2Point[] points;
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
    [Serializable] public sealed class Map2SequenceStep { public string kind, id; }
    [Serializable] public sealed class Map2Choice
    {
        public string id, leftRoute, rightRoute, safeSide = "right";
        public string leftLabel, rightLabel, leftLabelKo, rightLabelKo;
        public float previewDistance = 4f;
    }
    [Serializable] public sealed class Map2Encounter
    {
        public string id, routeId, kind, actorId;
        public float warningDistanceAlongRoute, impactDistanceAlongRoute, endDistanceAlongRoute;
        [Range(0f, 1f)] public float strength = .4f;
        public float direction = 1f;
        public float[] pointA, pointB;
    }
    [Serializable] public sealed class Map2Refill
    {
        public string routeId;
        public float distanceAlongRoute, amount = 30f, holdSeconds = 2f;
    }
    [Serializable] public sealed class Map2Definition
    {
        public int version = 1;
        public string mapId, title;
        public float nominalSpeed = 1.1f;
        public float[] spawn, goal;
        public Map2Route[] routes;
        public Map2SequenceStep[] sequence;
        public Map2Choice[] choices;
        public Map2Encounter[] encounters;
        public Map2Refill refill;

        public Map2Route Route(string id) { if (routes != null) foreach (var value in routes) if (value.id == id) return value; return null; }
        public Map2Choice Choice(string id) { if (choices != null) foreach (var value in choices) if (value.id == id) return value; return null; }
        public static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        public static Vector3 Vector(float[] value)
        {
            if (value == null || value.Length != 3 || !Finite(value[0]) || !Finite(value[1]) || !Finite(value[2]))
                throw new InvalidDataException("Map 2 requires a finite three-value position.");
            return new Vector3(value[0], value[1], value[2]);
        }
        public static Map2Definition Parse(string json)
        {
            var value = JsonUtility.FromJson<Map2Definition>(json);
            if (value == null) throw new InvalidDataException("Map 2 gameplay data is empty.");
            value.Validate(); return value;
        }
        public void Validate()
        {
            Vector(spawn); Vector(goal);
            if (routes == null || routes.Length == 0 || sequence == null || sequence.Length == 0 || choices == null)
                throw new InvalidDataException("Map 2 routes, sequence or choices are missing.");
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
                Map2Route route = encounter == null ? null : Route(encounter.routeId);
                if (route == null || string.IsNullOrEmpty(encounter.id) || !ids.Add(encounter.id)) throw new InvalidDataException("Invalid encounter route/id.");
                float warning = encounter.warningDistanceAlongRoute, impact = encounter.impactDistanceAlongRoute, end = encounter.endDistanceAlongRoute;
                if (!Finite(warning) || !Finite(impact) || !Finite(end) || warning < 0f || warning >= impact || end <= impact || end > route.Length + .01f)
                    throw new InvalidDataException("Invalid encounter distances: " + encounter.id);
                if (!Finite(encounter.strength) || encounter.strength < 0f || encounter.strength > 1f || !Finite(encounter.direction))
                    throw new InvalidDataException("Invalid encounter strength/direction.");
                if (encounter.kind == "child" || encounter.kind == "vacuum")
                {
                    Vector3 a = Vector(encounter.pointA), b = Vector(encounter.pointB), forward;
                    Vector3 impactPoint = route.Sample(impact, out forward), ab = b - a;
                    if (ab.sqrMagnitude < .001f) throw new InvalidDataException("Actor crossing has no length.");
                    float t = Vector3.Dot(impactPoint - a, ab) / ab.sqrMagnitude;
                    if (t <= .01f || t >= .99f || Vector3.Distance(a + ab * t, impactPoint) > .08f)
                        throw new InvalidDataException("Actor must cross the route at the impact distance: " + encounter.id);
                }
            }
            if (refill != null && !string.IsNullOrEmpty(refill.routeId))
            {
                var route = Route(refill.routeId);
                if (route == null || !Finite(refill.distanceAlongRoute) || refill.distanceAlongRoute < 0f || refill.distanceAlongRoute > route.Length || !Finite(refill.amount) || refill.amount <= 0f || !Finite(refill.holdSeconds) || refill.holdSeconds < 0f)
                    throw new InvalidDataException("Invalid refill service point.");
            }
        }
    }
}
