using UnityEngine;

namespace SA.Tl.Tests
{
    public sealed class MarkerListener : MonoBehaviour
    {
        public uint EventId;
        public uint TagMask;
        public float ScalarValue;

        public void Receive(uint eventId, uint tagMask, float scalarValue)
        {
            EventId = eventId;
            TagMask = tagMask;
            ScalarValue = scalarValue;
        }
    }
}
