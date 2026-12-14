using System;

namespace TaxiEmpire.Core
{
    /// <summary>Deterministik, hızlı rastgele sayı üreteci (xorshift128+). Kayıt edilebilir durum, test edilebilir sonuçlar.</summary>
    [Serializable]
    public struct Rng
    {
        public ulong S0, S1;

        public Rng(ulong seed)
        {
            ulong z = seed + 0x9E3779B97F4A7C15UL;
            S0 = Mix(ref z);
            S1 = Mix(ref z);
            if (S0 == 0 && S1 == 0) S1 = 1;
        }

        private static ulong Mix(ref ulong z)
        {
            z += 0x9E3779B97F4A7C15UL;
            ulong x = z;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }

        public ulong NextULong()
        {
            ulong s1 = S0, s0 = S1;
            S0 = s0;
            s1 ^= s1 << 23;
            S1 = s1 ^ s0 ^ (s1 >> 17) ^ (s0 >> 26);
            return S1 + s0;
        }

        /// <summary>[0,1) aralığında.</summary>
        public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

        public float NextFloat() => (float)NextDouble();

        public float Range(float min, float max) => min + (max - min) * NextFloat();

        /// <summary>[min, max) tam sayı.</summary>
        public int Range(int min, int max)
        {
            if (max <= min) return min;
            return min + (int)(NextULong() % (ulong)(max - min));
        }

        public bool Chance(double p) => NextDouble() < p;

        /// <summary>Poisson dağılımlı olay sayısı (küçük ortalamalar için Knuth yöntemi).</summary>
        public int Poisson(double mean)
        {
            if (mean <= 0) return 0;
            if (mean > 30) return Math.Max(0, (int)Math.Round(mean + Math.Sqrt(mean) * Gaussian()));
            double l = Math.Exp(-mean), p = 1.0;
            int k = 0;
            do { k++; p *= NextDouble(); } while (p > l);
            return k - 1;
        }

        public double Gaussian()
        {
            double u1 = 1.0 - NextDouble(), u2 = NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }

        public static ulong Hash(ulong a, ulong b = 0)
        {
            ulong z = a * 0x9E3779B97F4A7C15UL ^ (b + 0x632BE59BD9B4E019UL);
            return Mix(ref z);
        }
    }
}
