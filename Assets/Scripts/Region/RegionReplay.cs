using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ValeWardens.Region
{
    public sealed class RegionReplay
    {
        private const string Format = "Vale Wardens Region 1";
        public int Seed { get; }
        public IReadOnlyList<RegionOrder> Orders { get; }

        public RegionReplay(int seed, IEnumerable<RegionOrder> orders)
        {
            Seed = seed;
            var ordered = new List<RegionOrder>(orders);
            ordered.Sort((x, y) => x.Beat.CompareTo(y.Beat));
            for (int i = 0; i < ordered.Count; i++)
            {
                int beat = ordered[i].Beat;
                if (beat < 0 || beat >= RegionVillage.Deadline || (i > 0 && ordered[i - 1].Beat == beat))
                    throw new InvalidDataException("Orders must occupy distinct decision beats from 0 to 59.");
            }
            Orders = ordered.AsReadOnly();
        }

        public RegionVillage Play() => Play(RelationshipUse.Both);

        internal RegionVillage Play(RelationshipUse use, Action<RegionVillage> afterBeat = null)
        {
            var world = new RegionVillage(Seed, null, use);
            int next = 0;
            while (!world.Complete)
            {
                if (next < Orders.Count && world.Beat == Orders[next].Beat)
                {
                    if (!world.Queue(Orders[next]))
                        throw new InvalidDataException($"Order denied at beat {world.Beat}.");
                    next++;
                }
                world.Advance();
                afterBeat?.Invoke(world);
            }
            return world;
        }

        public void Write(TextWriter writer)
        {
            writer.WriteLine(Format);
            writer.WriteLine(Seed.ToString(CultureInfo.InvariantCulture));
            foreach (var order in Orders)
                writer.WriteLine(FormattableString.Invariant($"{order.Beat} {(int)order.Kind} {order.Value}"));
        }

        public static RegionReplay Read(TextReader reader)
        {
            if (reader.ReadLine() != Format) throw new InvalidDataException("Unsupported region replay.");
            int seed = ReadInt(reader.ReadLine());
            var orders = new List<RegionOrder>();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var fields = line.Split(' ');
                if (fields.Length != 3 || orders.Count >= RegionVillage.Deadline)
                    throw new InvalidDataException("Malformed region order.");
                orders.Add(new RegionOrder(ReadInt(fields[0]), (OrderKind)ReadInt(fields[1]), ReadInt(fields[2])));
            }
            return new RegionReplay(seed, orders);
        }

        private static int ReadInt(string value)
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                throw new InvalidDataException("Expected an integer replay field.");
            return number;
        }
    }
}
