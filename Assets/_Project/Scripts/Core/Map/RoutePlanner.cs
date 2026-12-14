using System;
using System.Collections.Generic;

namespace TaxiEmpire.Core
{
    /// <summary>
    /// Şerit grafiği üzerinde A* (süre maliyeti + dönüş cezaları). Bellek tekrar kullanılır; çağrı başına ayırma yok.
    /// Rota: [başlangıç şeridi, bağlantı, şerit, bağlantı, ..., hedef şerit].
    /// </summary>
    public sealed class RoutePlanner
    {
        private readonly RoadNetwork _net;
        private readonly float[] _g;
        private readonly int[] _came;     // bu şeride gelinen bağlantı
        private readonly int[] _stamp;
        private readonly bool[] _closed;
        private int _gen;
        private readonly List<HeapItem> _heap = new List<HeapItem>(256);
        private readonly List<int> _tmp = new List<int>(64);

        public float LeftTurnPenalty = 1.6f;
        public float RightTurnPenalty = 0.5f;
        public float UTurnPenalty = 8f;
        public int LastExpanded { get; private set; }

        private struct HeapItem
        {
            public float F;
            public int Lane;
        }

        public RoutePlanner(RoadNetwork net)
        {
            _net = net;
            _g = new float[net.LaneCount];
            _came = new int[net.LaneCount];
            _stamp = new int[net.LaneCount];
            _closed = new bool[net.LaneCount];
        }

        private float Penalty(TurnKind t)
        {
            switch (t)
            {
                case TurnKind.Left: return LeftTurnPenalty;
                case TurnKind.Right: return RightTurnPenalty;
                case TurnKind.UTurn: return UTurnPenalty;
                default: return 0f;
            }
        }

        /// <summary>
        /// startLane üzerindeki startS'ten goalLane üzerindeki goalS'e en hızlı rota. laneFilter false dönen şeritler kullanılmaz
        /// (başlangıç ve hedef hariç). Rota bulunamazsa false.
        /// </summary>
        public bool Find(int startLane, float startS, int goalLane, float goalS, List<int> route, Func<int, bool> laneFilter = null)
        {
            route.Clear();
            LastExpanded = 0;
            var segs = _net.Segments;
            if (startLane < 0 || goalLane < 0 || startLane >= _net.LaneCount || goalLane >= _net.LaneCount) return false;
            if (startLane == goalLane && goalS >= startS - 0.25f)
            {
                route.Add(startLane);
                return true;
            }
            _gen++;
            if (_gen == int.MaxValue) { Array.Clear(_stamp, 0, _stamp.Length); _gen = 1; }
            _heap.Clear();
            Vec2 goalPos = _net.Eval(goalLane, goalS);
            float vmax = Math.Max(1f, _net.MaxSpeed);

            // başlangıç şeridinin sonundan çıkış
            float t0 = (segs[startLane].Length - startS) / Math.Max(1f, segs[startLane].Speed);
            float best = float.MaxValue;
            int bestLaneCame = -2;
            foreach (int con in _net.SegOut[startLane])
            {
                int to = segs[con].ToLane;
                if (to != goalLane && laneFilter != null && !laneFilter(to)) continue;
                float g = t0 + segs[con].Length / Math.Max(1f, segs[con].Speed) + Penalty(segs[con].Turn);
                Relax(to, g, con, goalPos, vmax);
            }

            while (_heap.Count > 0)
            {
                var it = Pop();
                int lane = it.Lane;
                if (_stamp[lane] != _gen || _closed[lane]) continue;
                if (it.F >= best) break;
                _closed[lane] = true;
                LastExpanded++;
                float gl = _g[lane];
                if (lane == goalLane)
                {
                    float total = gl + goalS / Math.Max(1f, segs[lane].Speed);
                    if (total < best) { best = total; bestLaneCame = _came[lane]; }
                    // hedef şeridin içinden geçmek daha iyi olmaz; devam etmeye gerek yok
                    continue;
                }
                float tl = gl + segs[lane].Length / Math.Max(1f, segs[lane].Speed);
                foreach (int con in _net.SegOut[lane])
                {
                    int to = segs[con].ToLane;
                    if (to != goalLane && laneFilter != null && !laneFilter(to)) continue;
                    float g = tl + segs[con].Length / Math.Max(1f, segs[con].Speed) + Penalty(segs[con].Turn);
                    Relax(to, g, con, goalPos, vmax);
                }
            }
            if (best == float.MaxValue) return false;

            // geri izle
            _tmp.Clear();
            int curLane = goalLane;
            int guard = 0;
            while (guard++ < 100000)
            {
                _tmp.Add(curLane);
                int con = _came[curLane];
                if (con < 0) break;
                _tmp.Add(con);
                int from = segs[con].FromLane;
                if (from == startLane) { _tmp.Add(startLane); break; }
                curLane = from;
            }
            for (int i = _tmp.Count - 1; i >= 0; i--) route.Add(_tmp[i]);
            return route.Count > 0 && route[0] == startLane;
        }

        private void Relax(int lane, float g, int con, Vec2 goalPos, float vmax)
        {
            if (_stamp[lane] != _gen)
            {
                _stamp[lane] = _gen;
                _closed[lane] = false;
                _g[lane] = float.MaxValue;
                _came[lane] = -1;
            }
            if (_closed[lane] || g >= _g[lane]) return;
            _g[lane] = g;
            _came[lane] = con;
            Vec2 p = _net.Eval(lane, 0f);
            float h = Vec2.Distance(p, goalPos) / vmax;
            Push(new HeapItem { F = g + h, Lane = lane });
        }

        private void Push(HeapItem it)
        {
            _heap.Add(it);
            int i = _heap.Count - 1;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (_heap[p].F <= it.F) break;
                _heap[i] = _heap[p];
                i = p;
            }
            _heap[i] = it;
        }

        private HeapItem Pop()
        {
            var top = _heap[0];
            var last = _heap[_heap.Count - 1];
            _heap.RemoveAt(_heap.Count - 1);
            int n = _heap.Count;
            if (n > 0)
            {
                int i = 0;
                while (true)
                {
                    int l = i * 2 + 1;
                    if (l >= n) break;
                    int r = l + 1;
                    int c = r < n && _heap[r].F < _heap[l].F ? r : l;
                    if (_heap[c].F >= last.F) break;
                    _heap[i] = _heap[c];
                    i = c;
                }
                _heap[i] = last;
            }
            return top;
        }

        /// <summary>Rotanın toplam uzunluğu (m), startS'ten goalS'e.</summary>
        public float RouteLength(List<int> route, float startS, float goalS)
        {
            if (route.Count == 0) return 0f;
            if (route.Count == 1) return Math.Max(0f, goalS - startS);
            float len = _net.Segments[route[0]].Length - startS;
            for (int i = 1; i < route.Count - 1; i++) len += _net.Segments[route[i]].Length;
            return len + goalS;
        }
    }
}
