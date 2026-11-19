using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Redesign v2: spins a busy indicator (for example on the button while capture starts).</summary>
    [DisallowMultipleComponent]
    public sealed class MultiRoomSpinner : MonoBehaviour
    {
        [SerializeField] private float degreesPerSecond = 360f;

        public void Configure(float speed) { degreesPerSecond = speed; }

        private void OnDisable()
        {
            transform.localRotation = Quaternion.identity;
        }

        private void Update()
        {
            transform.localRotation = Quaternion.Euler(0f, 0f, -Mathf.Repeat(Time.unscaledTime * degreesPerSecond, 360f));
        }
    }
}
