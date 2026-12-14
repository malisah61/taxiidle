using System;
using System.Globalization;

namespace TaxiEmpire.Core
{
    /// <summary>Idle oyun sayı biçimi: 1.234 → 1,23K (TR) / 1.23K (EN); süreler "3 sa 12 dk".</summary>
    public static class NumberFormat
    {
        private static readonly string[] Suffix = { "", "K", "M", "B", "T", "Qa", "Qi", "Sx", "Sp", "Oc", "No", "Dc" };

        public static bool Turkish = true;

        private static readonly NumberFormatInfo TrFormat = new NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };
        private static NumberFormatInfo Culture => Turkish ? TrFormat : NumberFormatInfo.InvariantInfo;

        public static string Short(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "0";
            double a = Math.Abs(v);
            string sign = v < 0 ? "-" : "";
            if (a < 1000) return sign + (a < 10 && a != Math.Floor(a) ? a.ToString("0.#", Culture) : Math.Floor(a).ToString("0", Culture));
            int tier = (int)Math.Floor(Math.Log10(a) / 3.0);
            string suf;
            if (tier < Suffix.Length) suf = Suffix[tier];
            else
            {
                int k = tier - Suffix.Length;
                suf = ((char)('a' + (k / 26) % 26)).ToString() + (char)('a' + k % 26);
            }
            double scaled = a / Math.Pow(1000, tier);
            string num = scaled >= 100 ? scaled.ToString("0", Culture) : (scaled >= 10 ? scaled.ToString("0.#", Culture) : scaled.ToString("0.##", Culture));
            return sign + num + suf;
        }

        public static string Money(double v, string symbol = "₺") => Turkish ? symbol + Short(v) : symbol + Short(v);

        public static string Percent(double fraction)
        {
            return (Turkish ? "%" : "") + (fraction * 100).ToString(Math.Abs(fraction) < 0.1 ? "0.#" : "0", Culture) + (Turkish ? "" : "%");
        }

        public static string Duration(double seconds)
        {
            if (seconds < 0) seconds = 0;
            long s = (long)Math.Round(seconds);
            long d = s / 86400, h = (s % 86400) / 3600, m = (s % 3600) / 60, sec = s % 60;
            string ud = Turkish ? "g" : "d", uh = Turkish ? "sa" : "h", um = Turkish ? "dk" : "m", us = Turkish ? "sn" : "s";
            if (d > 0) return d + ud + " " + h + uh;
            if (h > 0) return h + uh + " " + m + um;
            if (m > 0) return m + um + (sec > 0 && m < 10 ? " " + sec + us : "");
            return sec + us;
        }

        /// <summary>Oyun saati (0..24) → "08:30".</summary>
        public static string Clock(double hours)
        {
            hours = ((hours % 24) + 24) % 24;
            int h = (int)hours;
            int m = (int)((hours - h) * 60);
            return h.ToString("00") + ":" + m.ToString("00");
        }
    }
}
