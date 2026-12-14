using System;
using System.IO;
using TaxiEmpire.Core;

namespace TaxiEmpire.Tests
{
    public sealed class FakeTime : ITimeSource
    {
        public DateTime Now = new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
        public DateTime UtcNow => Now;
        public DateTime LocalNow => Now.AddHours(3);
        public void Advance(double seconds) { Now = Now.AddSeconds(seconds); }
    }

    public static class TestUtil
    {
        public static readonly string[] Istanbul = { "kadikoy", "uskudar", "besiktas", "sisli", "fatih" };

        /// <summary>Veri dosyasını bulur: dotnet çıktısında Data/, Unity'de proje kökünden Assets/... yolu.</summary>
        public static string DataPath(string name, string ext = ".json", string folder = "Data")
        {
            var candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, folder, name + ext),
                Path.Combine(Directory.GetCurrentDirectory(), "Assets", "_Project", "Resources", "TaxiEmpire", folder, name + ext),
                Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Assets", "_Project", "Resources", "TaxiEmpire", folder, name + ext),
            };
            foreach (var c in candidates) if (File.Exists(c)) return c;
            return null;
        }

        private static GameDatabase _db;

        public static GameDatabase Db()
        {
            if (_db == null) _db = GameDatabase.Load(n => File.ReadAllText(DataPath(n)));
            return _db;
        }

        public static CityMap GridMap() => CityMapBuilder.CreateGrid(10, 6, 46f, 5, Istanbul);

        public static GameSession NewSession(FakeTime time = null, GameState state = null)
        {
            return new GameSession(Db(), GridMap(), state, time ?? new FakeTime());
        }

        public static void Run(GameSession g, float seconds)
        {
            int steps = (int)(seconds / GameSession.Step);
            for (int i = 0; i < steps; i++) g.Tick(GameSession.Step);
        }
    }
}
