using System;
using System.Globalization;
using System.IO;

namespace ValeWardens
{
    public static class VillageCheckpoint
    {
        private const string LegacyFormat = "Vale Wardens Flood Watch 1";
        private const string LayoutFormat = "Vale Wardens Flood Watch 2";
        private const string Format = "Vale Wardens Flood Watch 3";
        private const int MaxBytes = 8192;
        internal const string CurrentFileName = "flood-watch.v3";

        internal static VillageWorld LoadLatest(string directory)
        {
            foreach (string file in new[] { CurrentFileName, "flood-watch.v2", "flood-watch.v1" })
            {
                string path = Path.Combine(directory, file);
                if (File.Exists(path)) return Load(path);
            }
            throw new FileNotFoundException("No local Flood Watch checkpoint.");
        }

        public static void Save(string path, VillageWorld world)
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = Path.Combine(Path.GetDirectoryName(path), Path.GetRandomFileName());
            bool created = false;
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                {
                    created = true;
                    using (var writer = new StreamWriter(stream))
                    {
                        Write(writer, world);
                        writer.Flush();
                        stream.Flush(true);
                    }
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (created && File.Exists(temporary)) File.Delete(temporary);
            }
        }

        public static VillageWorld Load(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length > MaxBytes) throw new InvalidDataException("Checkpoint is too large.");
                using (var reader = new StreamReader(stream))
                    return Read(reader);
            }
        }

        internal static void Write(TextWriter writer, VillageWorld world)
        {
            if (!world.CanCheckpoint)
                throw new InvalidOperationException("Only the replayable guardian rules can be saved.");
            writer.WriteLine(Format);
            writer.WriteLine(world.Layout.Id);
            writer.WriteLine(world.HasRelationships ? "relationships" : "classic");
            writer.WriteLine(FormattableString.Invariant($"{world.Seed} {world.Tick}"));
            foreach (var order in world.AcceptedOrders())
                writer.WriteLine(FormattableString.Invariant(
                    $"{order.Id} {order.Revision} {(int)order.Kind} {order.Target.X} {order.Target.Y}"));
        }

        internal static VillageWorld Read(TextReader reader)
        {
            string version = reader.ReadLine();
            VillageLayout layout;
            if (version == LegacyFormat)
                layout = VillageLayout.Mistbell;
            else if (version == LayoutFormat || version == Format)
                layout = VillageLayout.Find(reader.ReadLine()) ?? throw new InvalidDataException("Unknown checkpoint layout.");
            else
                throw new InvalidDataException("Unsupported Flood Watch checkpoint.");
            bool hasRelationships = false;
            if (version == Format)
            {
                string rules = reader.ReadLine();
                if (rules == "relationships") hasRelationships = true;
                else if (rules != "classic") throw new InvalidDataException("Unknown checkpoint rules.");
            }
            int[] header = Parse(reader.ReadLine(), 2);
            int end = header[1];
            if (end < 0 || end > VillageWorld.Deadline) throw new InvalidDataException("Invalid checkpoint beat.");

            var world = new VillageWorld(header[0], layout, null, hasRelationships);
            string line = reader.ReadLine();
            for (int revision = 0; revision <= end; revision++)
            {
                if (line != null)
                {
                    int[] order = Parse(line, 5);
                    if (order[1] < revision || order[1] > end)
                        throw new InvalidDataException("Checkpoint orders are out of sequence.");
                    if (order[1] == revision)
                    {
                        var result = world.Request(order[0], revision, (Intervention)order[2], new Cell(order[3], order[4]));
                        if (result != OrderResult.Queued)
                            throw new InvalidDataException($"Checkpoint contains a rejected order: {result}.");
                        line = reader.ReadLine();
                    }
                }
                if (revision < end && !world.Advance())
                    throw new InvalidDataException("Checkpoint advances beyond the ending.");
            }
            if (line != null) throw new InvalidDataException("Unexpected checkpoint orders.");
            return world;
        }

        private static int[] Parse(string line, int columns)
        {
            var fields = line?.Split(' ');
            if (fields == null || fields.Length != columns)
                throw new InvalidDataException("Malformed checkpoint row.");
            var numbers = new int[columns];
            for (int index = 0; index < columns; index++)
                if (!int.TryParse(fields[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out numbers[index]))
                    throw new InvalidDataException("Invalid checkpoint number.");
            return numbers;
        }
    }
}
