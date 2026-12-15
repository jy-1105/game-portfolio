using UnityEngine;
namespace CorridorHomeChoices
{
    public class CorridorLightBudget : MonoBehaviour
    {
        public Light[] lights;
        public Transform viewer;
        public float distance = 14;
        public int maxShadowLights = 2;
        float nextUpdate;
        void Update()
        {
            if (Time.time < nextUpdate) return;
            nextUpdate = Time.time + .25f;
            if (!viewer) { var cam = Camera.main; if (cam) viewer = cam.transform; }
            if (!viewer || lights == null) return;
            foreach (var light in lights)
            {
                if (!light) continue;
                light.enabled = (light.transform.position-viewer.position).sqrMagnitude < distance*distance;
                light.shadows = LightShadows.None;
            }
            for (int slot = 0; slot < maxShadowLights; slot++)
            {
                Light closest = null; float best = distance * distance;
                foreach (var light in lights)
                {
                    if (!light || !light.enabled || light.shadows != LightShadows.None) continue;
                    float d = (light.transform.position-viewer.position).sqrMagnitude;
                    if (d < best) { closest = light; best = d; }
                }
                if (closest) closest.shadows = LightShadows.Soft;
            }
        }
    }
}
