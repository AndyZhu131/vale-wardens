using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ValeWardens.Region
{
    public sealed class RegionReplay
    {
        private const string Format = "Vale Wardens Region 1";
        private const string CoachingFormat = "Vale Wardens Region 2";
        public int Seed { get; }
        public IReadOnlyList<RegionOrder> Orders { get; }
        public RegionCoaching Coaching { get; }

        public RegionReplay(int seed, IEnumerable<RegionOrder> orders, RegionCoaching coaching = null)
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
            Coaching = coaching;
        }

        public RegionVillage Play() => Play(RelationshipUse.Both);

        internal RegionVillage Play(RelationshipUse use, Action<RegionVillage> afterBeat = null)
        {
            var world = new RegionVillage(Seed, null, use,
                Coaching == null ? null : new GuardianPreference(Coaching.Mode, Coaching.Initial));
            int next = 0, nextFeedback = 0;
            while (!world.Complete)
            {
                if (next < Orders.Count && world.Beat == Orders[next].Beat)
                {
                    if (!world.Queue(Orders[next]))
                        throw new InvalidDataException($"Order denied at beat {world.Beat}.");
                    next++;
                }
                world.Advance();
                if (Coaching != null)
                    while (nextFeedback < Coaching.Feedback.Count && Coaching.Feedback[nextFeedback].AfterBeat == world.Beat)
                        world.ApplyEscortFeedback(Coaching.Feedback[nextFeedback++]);
                afterBeat?.Invoke(world);
            }
            return world;
        }

        public void Write(TextWriter writer)
        {
            writer.WriteLine(Coaching == null ? Format : CoachingFormat);
            writer.WriteLine(Seed.ToString(CultureInfo.InvariantCulture));
            if (Coaching != null)
            {
                writer.WriteLine(FormattableString.Invariant($"{(int)Coaching.Mode} {Orders.Count} {Coaching.Feedback.Count}"));
                writer.WriteLine(Coaching.Initial.ToString());
            }
            foreach (var order in Orders)
                writer.WriteLine(FormattableString.Invariant($"{order.Beat} {(int)order.Kind} {order.Value}"));
            if (Coaching != null)
                foreach (var item in Coaching.Feedback)
                    writer.WriteLine(FormattableString.Invariant(
                        $"{item.AfterBeat} {item.DecisionBeat} {(int)item.Action} {(int)item.Verdict}"));
        }

        public static RegionReplay Read(TextReader reader)
        {
            string format = reader.ReadLine();
            if (format != Format && format != CoachingFormat) throw new InvalidDataException("Unsupported region replay.");
            int seed = ReadInt(reader.ReadLine());
            var orders = new List<RegionOrder>();
            if (format == CoachingFormat)
            {
                var header = Row(reader.ReadLine(), 3);
                if (header[1] < 0 || header[1] > RegionVillage.Deadline ||
                    header[2] < 0 || header[2] > GuardianPreference.FeedbackBudget)
                    throw new InvalidDataException("Invalid coaching replay counts.");
                var weights = PreferenceWeights.Parse(reader.ReadLine());
                for (int i = 0; i < header[1]; i++) orders.Add(ReadOrder(reader.ReadLine()));
                var feedback = new List<EscortFeedback>();
                for (int i = 0; i < header[2]; i++)
                {
                    var fields = Row(reader.ReadLine(), 4);
                    feedback.Add(new EscortFeedback(fields[0], fields[1], (EscortChoice)fields[2], (FeedbackVerdict)fields[3]));
                }
                if (reader.ReadLine() != null) throw new InvalidDataException("Unexpected coaching replay fields.");
                return new RegionReplay(seed, orders, new RegionCoaching((PreferenceMode)header[0], weights, feedback));
            }
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (orders.Count >= RegionVillage.Deadline) throw new InvalidDataException("Too many region orders.");
                orders.Add(ReadOrder(line));
            }
            return new RegionReplay(seed, orders);
        }

        private static RegionOrder ReadOrder(string line)
        {
            var fields = Row(line, 3);
            return new RegionOrder(fields[0], (OrderKind)fields[1], fields[2]);
        }

        private static int[] Row(string line, int columns)
        {
            var fields = line?.Split(' ');
            if (fields == null || fields.Length != columns) throw new InvalidDataException("Malformed region replay row.");
            var values = new int[columns];
            for (int i = 0; i < columns; i++) values[i] = ReadInt(fields[i]);
            return values;
        }

        private static int ReadInt(string value)
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                throw new InvalidDataException("Expected an integer replay field.");
            return number;
        }
    }
}
