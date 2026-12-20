using System.Runtime.CompilerServices;

namespace Unity.Mathematics
{
    public static class LatiosMathExtra
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool select(bool a, bool b, bool c) => a ^ ((a ^ b) & c);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool2 select(bool2 a, bool2 b, bool c) => a ^ ((a ^ b) & c);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool3 select(bool3 a, bool3 b, bool c) => a ^ ((a ^ b) & c);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool4 select(bool4 a, bool4 b, bool c) => a ^ ((a ^ b) & c);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool2 select(bool2 a, bool2 b, bool2 c) => a ^ ((a ^ b) & c);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool3 select(bool3 a, bool3 b, bool3 c) => a ^ ((a ^ b) & c);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool4 select(bool4 a, bool4 b, bool4 c) => a ^ ((a ^ b) & c);

        public static float3 InverseRotateFast(quaternion normalizedRotation, float3 vector)
        {
            return math.rotate(math.conjugate(normalizedRotation), vector);
        }

        public static quaternion InverseRotateFast(quaternion normalizedRotation, quaternion rotationToBeRotated)
        {
            return math.mul(math.conjugate(normalizedRotation), rotationToBeRotated);
        }

        public static float3 InverseTransformFast(in RigidTransform rigidTransform, float3 point)
        {
            return InverseRotateFast(rigidTransform.rot, point - rigidTransform.pos);
        }

        public static RigidTransform InverseTransformFast(in RigidTransform a, in RigidTransform b)
        {
            var inverseRot = math.conjugate(a.rot);
            return new RigidTransform(math.mul(inverseRot, b.rot), math.rotate(inverseRot, b.pos - a.pos));
        }

        public static float3 chgsign0Positive(float3 a, float3 b)
        {
            return math.asfloat(math.asuint(a) ^ ((math.asuint(b) - 1u) & math.asuint(b) & 0x80000000u));
        }

        public static float4 chgsign0Positive(float4 a, float4 b)
        {
            return math.asfloat(math.asuint(a) ^ ((math.asuint(b) - 1u) & math.asuint(b) & 0x80000000u));
        }

        public static float3x4 TRS(float3 translation, quaternion rotation, float3 scale)
        {
            float3x3 r = new float3x3(rotation);
            return new float3x4(r.c0 * scale.x, r.c1 * scale.y, r.c2 * scale.z, translation);
        }

        public static float3x4 Scale(float3 scale)
        {
            return new float3x4(
                new float3(scale.x, 0f, 0f),
                new float3(0f, scale.y, 0f),
                new float3(0f, 0f, scale.z),
                float3.zero);
        }

        public static readonly float3x4 identity = new float3x4(
            new float3(1f, 0f, 0f),
            new float3(0f, 1f, 0f),
            new float3(0f, 0f, 1f),
            float3.zero);
    }
}
