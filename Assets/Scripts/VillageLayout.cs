using System;
using System.Collections.Generic;

namespace ValeWardens
{
    public sealed class VillageLayout
    {
        public static readonly VillageLayout Mistbell = new VillageLayout("mistbell", "Mistbell Vale", 2, 7,
            new Cell(1, 3), new Cell(10, 2), new[]
            {
                "#############",
                "#....T..S...#",
                "#..#........#",
                "#.V....l....#",
                "~~~~~~~B~~~~~",
                "#..M.lll....#",
                "#..l...D....#",
                "#...........#",
                "#############"
            });

        public static readonly VillageLayout Forkwater = new VillageLayout("forkwater", "Forkwater", 2, 6,
            new Cell(2, 3), new Cell(10, 2), new[]
            {
                "#############",
                "#....T..S...#",
                "#..#........#",
                "#V.....l....#",
                "~~~H~~~B~~~~~",
                "#.Mr.lll....#",
                "#......D....#",
                "#...........#",
                "#############"
            });

        public static readonly VillageLayout Stonecut = new VillageLayout("stonecut", "Stonecut", 1, 4,
            new Cell(8, 3), new Cell(10, 2), new[]
            {
                "#############",
                "#....T..S...#",
                "#..#........#",
                "#......V....#",
                "~~~~~~~~F~~~~",
                "#...M..l....#",
                "#...#...D...#",
                "#...........#",
                "#############"
            }, surgeLengthVariation: 7);

        public static readonly IReadOnlyList<VillageLayout> All = Array.AsReadOnly(new[] { Mistbell, Forkwater, Stonecut });

        private readonly string[] ground;
        public string Id { get; }
        public string Name { get; }
        public int DiversionCapacity { get; }
        public int BraceDuration { get; }
        internal int SurgeLengthVariation { get; }
        public Cell Tower { get; }
        public Cell Shelter { get; }
        public Cell Mill { get; }
        public Cell Landing { get; }
        public Cell Sluice { get; }
        public Cell PlankRack { get; }
        public Cell BellkeeperStart { get; }
        public Cell Bridge { get; }
        public Cell NorthBank => new Cell(Bridge.X, Bridge.Y - 1);
        public IReadOnlyList<Cell> Crossings { get; }
        public IReadOnlyList<Cell> ReliefApproaches { get; }

        private VillageLayout(string id, string name, int diversionCapacity, int braceDuration,
            Cell plankRack, Cell bellkeeperStart, string[] ground, int surgeLengthVariation = 1)
        {
            Id = id;
            Name = name;
            DiversionCapacity = diversionCapacity;
            BraceDuration = braceDuration;
            SurgeLengthVariation = surgeLengthVariation;
            PlankRack = plankRack;
            BellkeeperStart = bellkeeperStart;
            this.ground = ground;
            Tower = Markers("T")[0];
            Shelter = Markers("S")[0];
            Mill = Markers("M")[0];
            Landing = Markers("D")[0];
            Sluice = Markers("V")[0];
            Bridge = Markers("BF")[0];
            var crossings = new List<Cell> { Bridge };
            crossings.AddRange(Markers("H"));
            Crossings = crossings.AsReadOnly();
            ReliefApproaches = Markers("r").AsReadOnly();
        }

        public static VillageLayout Find(string id)
        {
            foreach (var layout in All)
                if (layout.Id == id) return layout;
            return null;
        }

        public char Terrain(Cell cell) => cell.X >= 0 && cell.X < VillageWorld.Width &&
            cell.Y >= 0 && cell.Y < VillageWorld.Height ? ground[cell.Y][cell.X] : '#';

        public static string CrossingName(char tile)
        {
            switch (tile)
            {
                case 'F': return "ford";
                case 'H': return "causeway";
                default: return "low bridge";
            }
        }

        private List<Cell> Markers(string symbols)
        {
            var cells = new List<Cell>();
            for (int y = 0; y < ground.Length; y++)
                for (int x = 0; x < ground[y].Length; x++)
                    if (symbols.IndexOf(ground[y][x]) >= 0) cells.Add(new Cell(x, y));
            return cells;
        }
    }
}
