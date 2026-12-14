using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TaxiEmpire.Core
{
    /// <summary>
    /// Bağımlılıksız JSON okuyucu/yazıcı. Nesneler Dictionary&lt;string, object&gt;, diziler List&lt;object&gt;,
    /// sayılar double, ayrıca string / bool / null. Unity'siz testlerde ve oyunda aynı kod çalışır.
    /// </summary>
    public static class MiniJson
    {
        public static object Parse(string json)
        {
            if (json == null) throw new FormatException("JSON boş");
            var p = new Parser(json);
            p.SkipWs();
            object v = p.ReadValue();
            p.SkipWs();
            if (!p.End) throw new FormatException("JSON sonunda fazladan karakter (konum " + p.Pos + ")");
            return v;
        }

        public static bool TryParse(string json, out object value)
        {
            try { value = Parse(json); return true; }
            catch (Exception) { value = null; return false; }
        }

        private sealed class Parser
        {
            private readonly string _s;
            public int Pos;
            public Parser(string s) { _s = s; }
            public bool End => Pos >= _s.Length;

            public void SkipWs()
            {
                while (Pos < _s.Length)
                {
                    char c = _s[Pos];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '﻿') Pos++;
                    else if (c == '/' && Pos + 1 < _s.Length && _s[Pos + 1] == '/')
                    {
                        while (Pos < _s.Length && _s[Pos] != '\n') Pos++;
                    }
                    else break;
                }
            }

            private char Peek() => Pos < _s.Length ? _s[Pos] : '\0';

            public object ReadValue()
            {
                SkipWs();
                char c = Peek();
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                        throw new FormatException("Beklenmeyen karakter '" + c + "' (konum " + Pos + ")");
                }
            }

            private void Expect(string word)
            {
                if (string.CompareOrdinal(_s, Pos, word, 0, word.Length) != 0) throw new FormatException("'" + word + "' bekleniyordu (konum " + Pos + ")");
                Pos += word.Length;
            }

            private Dictionary<string, object> ReadObject()
            {
                var d = new Dictionary<string, object>();
                Pos++;
                SkipWs();
                if (Peek() == '}') { Pos++; return d; }
                while (true)
                {
                    SkipWs();
                    if (Peek() != '"') throw new FormatException("Anahtar bekleniyordu (konum " + Pos + ")");
                    string key = ReadString();
                    SkipWs();
                    if (Peek() != ':') throw new FormatException("':' bekleniyordu (konum " + Pos + ")");
                    Pos++;
                    d[key] = ReadValue();
                    SkipWs();
                    char c = Peek();
                    if (c == ',') { Pos++; continue; }
                    if (c == '}') { Pos++; return d; }
                    throw new FormatException("',' veya '}' bekleniyordu (konum " + Pos + ")");
                }
            }

            private List<object> ReadArray()
            {
                var l = new List<object>();
                Pos++;
                SkipWs();
                if (Peek() == ']') { Pos++; return l; }
                while (true)
                {
                    l.Add(ReadValue());
                    SkipWs();
                    char c = Peek();
                    if (c == ',') { Pos++; continue; }
                    if (c == ']') { Pos++; return l; }
                    throw new FormatException("',' veya ']' bekleniyordu (konum " + Pos + ")");
                }
            }

            private string ReadString()
            {
                Pos++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (Pos >= _s.Length) throw new FormatException("Kapanmayan metin");
                    char c = _s[Pos++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (Pos >= _s.Length) throw new FormatException("Kapanmayan kaçış");
                    char e = _s[Pos++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (Pos + 4 > _s.Length) throw new FormatException("Eksik \\u kaçışı");
                            sb.Append((char)Convert.ToInt32(_s.Substring(Pos, 4), 16));
                            Pos += 4;
                            break;
                        default: throw new FormatException("Geçersiz kaçış \\" + e);
                    }
                }
            }

            private double ReadNumber()
            {
                int start = Pos;
                if (Peek() == '-') Pos++;
                while (Pos < _s.Length)
                {
                    char c = _s[Pos];
                    if ((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') Pos++;
                    else break;
                }
                return double.Parse(_s.Substring(start, Pos - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }

        // ------------------------------------------------------------------ yazıcı
        public static string Serialize(object value, bool pretty = false)
        {
            var sb = new StringBuilder(256);
            Write(sb, value, pretty, 0);
            return sb.ToString();
        }

        private static void Indent(StringBuilder sb, bool pretty, int depth)
        {
            if (!pretty) return;
            sb.Append('\n');
            sb.Append(' ', depth * 2);
        }

        private static void Write(StringBuilder sb, object v, bool pretty, int depth)
        {
            switch (v)
            {
                case null: sb.Append("null"); return;
                case string s: WriteString(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case double d: WriteNumber(sb, d); return;
                case float f: WriteNumber(sb, f); return;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); return;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); return;
                case ulong ul: WriteString(sb, ul.ToString(CultureInfo.InvariantCulture)); return;
                case IDictionary<string, object> dict:
                {
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in dict)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Indent(sb, pretty, depth + 1);
                        WriteString(sb, kv.Key);
                        sb.Append(pretty ? ": " : ":");
                        Write(sb, kv.Value, pretty, depth + 1);
                    }
                    if (!first) Indent(sb, pretty, depth);
                    sb.Append('}');
                    return;
                }
                case System.Collections.IList list:
                {
                    sb.Append('[');
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        Indent(sb, pretty, depth + 1);
                        Write(sb, list[i], pretty, depth + 1);
                    }
                    if (list.Count > 0) Indent(sb, pretty, depth);
                    sb.Append(']');
                    return;
                }
                default:
                    WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
                    return;
            }
        }

        private static void WriteNumber(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append('0'); return; }
            if (Math.Abs(d - Math.Round(d)) < 1e-9 && Math.Abs(d) < 1e15) sb.Append(((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture));
            else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    /// <summary>Ayrıştırılmış JSON üzerinde güvenli, tip dönüştüren okuma yardımcıları.</summary>
    public static class J
    {
        public static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object>;
        public static List<object> Arr(object o) => o as List<object> ?? new List<object>();

        public static object Get(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            return d.TryGetValue(key, out var v) ? v : null;
        }

        public static Dictionary<string, object> Obj(Dictionary<string, object> d, string key) => Get(d, key) as Dictionary<string, object>;
        public static List<object> Arr(Dictionary<string, object> d, string key) => Get(d, key) as List<object> ?? new List<object>();

        public static string Str(Dictionary<string, object> d, string key, string def = "")
        {
            var v = Get(d, key);
            return v == null ? def : (v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture));
        }

        public static double Num(Dictionary<string, object> d, string key, double def = 0)
        {
            var v = Get(d, key);
            switch (v)
            {
                case double x: return x;
                case bool b: return b ? 1 : 0;
                case string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p): return p;
                default: return def;
            }
        }

        public static float F(Dictionary<string, object> d, string key, float def = 0) => (float)Num(d, key, def);
        public static int I(Dictionary<string, object> d, string key, int def = 0) => (int)Math.Round(Num(d, key, def));
        public static long L(Dictionary<string, object> d, string key, long def = 0)
        {
            var v = Get(d, key);
            if (v is string s && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)) return p;
            return (long)Math.Round(Num(d, key, def));
        }
        public static ulong U(Dictionary<string, object> d, string key, ulong def = 0)
        {
            var v = Get(d, key);
            if (v is string s && ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)) return p;
            if (v is double x && x >= 0) return (ulong)x;
            return def;
        }

        public static bool B(Dictionary<string, object> d, string key, bool def = false)
        {
            var v = Get(d, key);
            if (v is bool b) return b;
            if (v is double x) return x != 0;
            return def;
        }

        public static List<string> Strs(Dictionary<string, object> d, string key)
        {
            var res = new List<string>();
            foreach (var o in Arr(d, key)) if (o != null) res.Add(o as string ?? Convert.ToString(o, CultureInfo.InvariantCulture));
            return res;
        }
    }
}
