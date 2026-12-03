using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ValeWardens.Region
{
    public sealed class RegionReplay
    {
        private const string Format = "Vale Wardens Region 1";
        private const string ArchivedFormat = "Vale Wardens Region 2";
        private const string EmotionFormat = "Vale Wardens Region 3";
        public int Seed { get; }
        public IReadOnlyList<RegionOrder> Orders { get; }
        public RegionEmotion Emotion { get; }

        public RegionReplay(int seed, IEnumerable<RegionOrder> orders, RegionEmotion emotion = null)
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
            Emotion = emotion;
        }

        public RegionVillage Play() => Play(RelationshipUse.Both);

        internal RegionVillage Play(RelationshipUse use, Action<RegionVillage> afterBeat = null)
        {
            var world = new RegionVillage(Seed, null, use, Emotion?.Weights);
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
                if (Emotion != null)
                    while (nextFeedback < Emotion.Feedback.Count && Emotion.Feedback[nextFeedback].AfterBeat == world.Beat)
                        world.ApplyEmotionFeedback(Emotion.Feedback[nextFeedback++]);
                afterBeat?.Invoke(world);
            }
            return world;
        }

        public void Write(TextWriter writer)
        {
            writer.WriteLine(Emotion == null ? Format : EmotionFormat);
            writer.WriteLine(Seed.ToString(CultureInfo.InvariantCulture));
            if (Emotion != null)
            {
                writer.WriteLine(FormattableString.Invariant($"{Orders.Count} {Emotion.Feedback.Count}"));
                writer.WriteLine(EmotionWeights.Format);
                writer.WriteLine(Emotion.Weights.ToString());
            }
            foreach (var order in Orders)
                writer.WriteLine(FormattableString.Invariant($"{order.Beat} {(int)order.Kind} {order.Value}"));
            if (Emotion != null)
                foreach (var item in Emotion.Feedback)
                    writer.WriteLine(FormattableString.Invariant($"{item.AfterBeat} {item.SourceEvent} {(int)item.Appraisal}"));
        }

        public static RegionReplay Read(TextReader reader)
        {
            string format = reader.ReadLine();
            if (format == ArchivedFormat)
                throw new InvalidDataException("Region V2 is an archival escort-action replay. Use its original runtime to inspect it.");
            if (format != Format && format != EmotionFormat) throw new InvalidDataException("Unsupported region replay.");
            int seed = ReadInt(reader.ReadLine());
            var orders = new List<RegionOrder>();
            if (format == EmotionFormat)
            {
                var header = Row(reader.ReadLine(), 2);
                if (header[0] < 0 || header[0] > RegionVillage.Deadline ||
                    header[1] < 0 || header[1] > RegionEmotion.FeedbackBudget)
                    throw new InvalidDataException("Invalid emotion replay counts.");
                if (reader.ReadLine() != EmotionWeights.Format)
                    throw new InvalidDataException("Unsupported guardian emotion model version in replay.");
                var weights = EmotionWeights.Parse(reader.ReadLine());
                for (int i = 0; i < header[0]; i++) orders.Add(ReadOrder(reader.ReadLine()));
                var feedback = new List<EmotionFeedback>();
                for (int i = 0; i < header[1]; i++)
                {
                    var fields = Row(reader.ReadLine(), 3);
                    feedback.Add(new EmotionFeedback(fields[0], fields[1], (CareAppraisal)fields[2]));
                }
                if (reader.ReadLine() != null) throw new InvalidDataException("Unexpected emotion replay fields.");
                return new RegionReplay(seed, orders, new RegionEmotion(weights, feedback));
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
