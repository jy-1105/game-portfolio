using UnityEngine;

namespace CupStageSample
{
    public sealed class SampleBillboard : MonoBehaviour
    {
        public Camera viewCamera;
        private void LateUpdate()
        {
            if (viewCamera != null) transform.rotation = viewCamera.transform.rotation;
        }
    }
}
