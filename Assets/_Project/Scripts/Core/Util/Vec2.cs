using System;

namespace TaxiEmpire.Core
{
    /// <summary>Zemin düzleminde 2B vektör: X = doğu, Y = kuzey (Unity'de z).</summary>
    [Serializable]
    public struct Vec2 : IEquatable<Vec2>
    {
        public float X, Y;

        public Vec2(float x, float y) { X = x; Y = y; }

        public static readonly Vec2 Zero = new Vec2(0, 0);

        public float Length => (float)Math.Sqrt(X * X + Y * Y);
        public float SqrLength => X * X + Y * Y;

        public Vec2 Normalized
        {
            get
            {
                float l = Length;
                return l > 1e-6f ? new Vec2(X / l, Y / l) : new Vec2(0, 0);
            }
        }

        /// <summary>Yöne göre sağa dik vektör (saat yönünde 90°): (x,y) -> (y,-x).</summary>
        public Vec2 RightPerp => new Vec2(Y, -X);

        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Y + b.Y);
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Y - b.Y);
        public static Vec2 operator -(Vec2 a) => new Vec2(-a.X, -a.Y);
        public static Vec2 operator *(Vec2 a, float s) => new Vec2(a.X * s, a.Y * s);
        public static Vec2 operator *(float s, Vec2 a) => new Vec2(a.X * s, a.Y * s);
        public static Vec2 operator /(Vec2 a, float s) => new Vec2(a.X / s, a.Y / s);

        public static float Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
        public static float Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;
        public static float Distance(Vec2 a, Vec2 b) => (a - b).Length;
        public static float SqrDistance(Vec2 a, Vec2 b) => (a - b).SqrLength;
        public static Vec2 Lerp(Vec2 a, Vec2 b, float t) => new Vec2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

        /// <summary>Kuzeyden saat yönünde derece (Unity Y ekseni dönüşü).</summary>
        public float HeadingDeg => (float)(Math.Atan2(X, Y) * 180.0 / Math.PI);

        public bool Equals(Vec2 o) => X == o.X && Y == o.Y;
        public override bool Equals(object obj) => obj is Vec2 v && Equals(v);
        public override int GetHashCode() => X.GetHashCode() * 397 ^ Y.GetHashCode();
        public override string ToString() => "(" + X.ToString("0.##") + ", " + Y.ToString("0.##") + ")";

        /// <summary>a-b doğru parçasında p'ye en yakın noktanın parametresi [0,1].</summary>
        public static float ClosestT(Vec2 a, Vec2 b, Vec2 p)
        {
            Vec2 ab = b - a;
            float d = ab.SqrLength;
            if (d < 1e-9f) return 0f;
            float t = Dot(p - a, ab) / d;
            return t < 0 ? 0 : (t > 1 ? 1 : t);
        }

        /// <summary>İki doğru parçası kesişiyor mu (uç noktalar hariç küçük tolerans).</summary>
        public static bool SegmentsIntersect(Vec2 p1, Vec2 p2, Vec2 q1, Vec2 q2)
        {
            Vec2 r = p2 - p1, s = q2 - q1;
            float den = Cross(r, s);
            if (Math.Abs(den) < 1e-9f) return false;
            Vec2 qp = q1 - p1;
            float t = Cross(qp, s) / den;
            float u = Cross(qp, r) / den;
            return t > 0.02f && t < 0.98f && u > 0.02f && u < 0.98f;
        }
    }

    public static class Mathx
    {
        public static float Clamp(float v, float a, float b) => v < a ? a : (v > b ? b : v);
        public static double Clamp(double v, double a, double b) => v < a ? a : (v > b ? b : v);
        public static int Clamp(int v, int a, int b) => v < a ? a : (v > b ? b : v);
        public static float Clamp01(float v) => v < 0 ? 0 : (v > 1 ? 1 : v);
        public static float Lerp(float a, float b, float t) => a + (b - a) * t;
        public static double Lerp(double a, double b, double t) => a + (b - a) * t;
        public static float InverseLerp(float a, float b, float v) => Math.Abs(b - a) < 1e-9f ? 0f : Clamp01((v - a) / (b - a));
        public static float SmoothStep(float a, float b, float v)
        {
            float t = InverseLerp(a, b, v);
            return t * t * (3f - 2f * t);
        }
        public static float MoveTowards(float cur, float target, float maxDelta)
        {
            if (Math.Abs(target - cur) <= maxDelta) return target;
            return cur + Math.Sign(target - cur) * maxDelta;
        }
        /// <summary>Açıyı (-180,180] aralığına getirir.</summary>
        public static float WrapDeg(float a)
        {
            a %= 360f;
            if (a > 180f) a -= 360f;
            if (a <= -180f) a += 360f;
            return a;
        }
        public static float LerpAngleDeg(float a, float b, float t) => a + WrapDeg(b - a) * t;
    }
}
