using UnityEngine;
using UnityEngine.XR;

namespace Nthplace
{
    // Renders each eye at more than the headset's native resolution and lets
    // the result be scaled down, which keeps thin lines and small text clean.
    // The scene is very light, so a desktop GPU has the headroom.
    public class Sharpness : MonoBehaviour
    {
        [Range(1f, 2f)] public float eyeResolutionScale = 1.5f;        // PC over Link
        [Range(1f, 2f)] public float questResolutionScale = 1.3f;      // running on the headset itself

        void Start()
        {
            XRSettings.eyeTextureResolutionScale = Application.platform == RuntimePlatform.Android ? questResolutionScale : eyeResolutionScale;
        }
    }
}
