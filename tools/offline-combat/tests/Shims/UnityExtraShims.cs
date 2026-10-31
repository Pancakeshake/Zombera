// Managed UnityEngine shim — the leftovers BowWeaponData needs. No native members.

namespace UnityEngine
{
    public struct Color
    {
        public float r;
        public float g;
        public float b;
        public float a;

        public Color(float r, float g, float b, float a = 1f)
        {
            this.r = r;
            this.g = g;
            this.b = b;
            this.a = a;
        }
    }

    public class AudioClip : Object
    {
    }
}
