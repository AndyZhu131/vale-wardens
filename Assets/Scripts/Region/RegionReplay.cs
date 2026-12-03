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
        private const string SeasonFormat = "Vale Wardens Region 4";
        private const string TaskFormat = "Vale Wardens Region 5";
        private const string Programmatic = "programmatic";
        public int Seed { get; }
        public IReadOnlyList<RegionOrder> Orders { get; }
        public RegionEmotion Emotion { get; }
        public RegionScenario Scenario { get; }
        public int ThroughBeat { get; }

        public RegionReplay(int seed, IEnumerable<RegionOrder> orders, RegionEmotion emotion = null,
            RegionScenario scenario = RegionScenario.Watch, int? throughBeat = null)
        {
            Seed = seed;
            Scenario = scenario;
            int deadline = RegionVillage.DeadlineFor(scenario);
            ThroughBeat = throughBeat ?? deadline;
            if (ThroughBeat < 0 || ThroughBeat > deadline || (scenario == RegionScenario.Watch && ThroughBeat != deadline))
                throw new InvalidDataException("Invalid replay end beat. Only season replays may stop early.");
            var ordered = new List<RegionOrder>(orders);
            ordered.Sort((x, y) => x.Beat.CompareTo(y.Beat));
            for (int i = 0; i < ordered.Count; i++)
            {
                int beat = ordered[i].Beat;
                if (beat < 0 || beat >= ThroughBeat || (i > 0 && ordered[i - 1].Beat == beat))
                    throw new InvalidDataException("Orders must occupy distinct decision beats before the replay end.");
                if (scenario != RegionScenario.TaskSeason && ((int)ordered[i].Kind > (int)OrderKind.Build ||
                    ordered[i].Argument != 0))
                    throw new InvalidDataException("Task orders require a Region V5 replay.");
            }
            Orders = ordered.AsReadOnly();
            Emotion = emotion;
            if (Emotion != null && Emotion.Feedback.Count > 0 &&
                Emotion.Feedback[Emotion.Feedback.Count - 1].AfterBeat > ThroughBeat)
                throw new InvalidDataException("Emotion appraisal is after the replay end.");
        }

        public RegionVillage Play() => Play(RelationshipUse.Both);

        internal RegionVillage Play(RelationshipUse use, Action<RegionVillage> afterBeat = null)
        {
            var world = new RegionVillage(Seed, null, use, Emotion?.Weights, Scenario);
            int next = 0, nextFeedback = 0;
            while (world.Beat < ThroughBeat)
            {
                if (next < Orders.Count && world.Beat == Orders[next].Beat)
                {
                    if (!world.Queue(Orders[next], out string rejection))
                        throw new InvalidDataException($"Order denied at beat {world.Beat}. {rejection}");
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
            writer.WriteLine(Scenario == RegionScenario.TaskSeason ? TaskFormat :
                Scenario == RegionScenario.Season ? SeasonFormat : Emotion == null ? Format : EmotionFormat);
            writer.WriteLine(Seed.ToString(CultureInfo.InvariantCulture));
            if (Scenario != RegionScenario.Watch)
            {
                writer.WriteLine(FormattableString.Invariant($"{ThroughBeat} {Orders.Count} {Emotion?.Feedback.Count ?? 0}"));
                if (Emotion == null) writer.WriteLine(Programmatic);
            }
            else if (Emotion != null)
            {
                writer.WriteLine(FormattableString.Invariant($"{Orders.Count} {Emotion.Feedback.Count}"));
            }
            if (Emotion != null)
            {
                writer.WriteLine(EmotionWeights.Format);
                writer.WriteLine(Emotion.Weights.ToString());
            }
            foreach (var order in Orders)
                writer.WriteLine(Scenario == RegionScenario.TaskSeason
                    ? FormattableString.Invariant($"{order.Beat} {(int)order.Kind} {order.Value} {order.Argument}")
                    : FormattableString.Invariant($"{order.Beat} {(int)order.Kind} {order.Value}"));
            if (Emotion != null)
                foreach (var item in Emotion.Feedback)
                    writer.WriteLine(FormattableString.Invariant($"{item.AfterBeat} {item.SourceEvent} {(int)item.Appraisal}"));
        }

        public static RegionReplay Read(TextReader reader)
        {
            string format = reader.ReadLine();
            if (format == ArchivedFormat)
                throw new InvalidDataException("Region V2 is an archival escort-action replay. Use its original runtime to inspect it.");
            if (format != Format && format != EmotionFormat && format != SeasonFormat && format != TaskFormat)
                throw new InvalidDataException("Unsupported region replay.");
            int seed = ReadInt(reader.ReadLine());
            var orders = new List<RegionOrder>();
            if (format != Format)
            {
                bool tasks = format == TaskFormat;
                bool season = format == SeasonFormat || tasks;
                int end = season ? RegionVillage.SeasonDeadline : RegionVillage.Deadline;
                var header = Row(reader.ReadLine(), season ? 3 : 2);
                int through = season ? header[0] : end;
                int orderCount = header[header.Length - 2], feedbackCount = header[header.Length - 1];
                if (through < 0 || through > end || orderCount < 0 || orderCount > through ||
                    feedbackCount < 0 || feedbackCount > RegionEmotion.FeedbackBudget)
                    throw new InvalidDataException("Invalid region replay counts or end beat.");
                string model = reader.ReadLine();
                EmotionWeights? weights = null;
                if (model == EmotionWeights.Format) weights = EmotionWeights.Parse(reader.ReadLine());
                else if (!season || model != Programmatic || feedbackCount != 0)
                    throw new InvalidDataException("Unsupported guardian emotion model version in replay.");
                for (int i = 0; i < orderCount; i++) orders.Add(ReadOrder(reader.ReadLine(), tasks));
                var feedback = new List<EmotionFeedback>();
                for (int i = 0; i < feedbackCount; i++)
                {
                    var fields = Row(reader.ReadLine(), 3);
                    feedback.Add(new EmotionFeedback(fields[0], fields[1], (CareAppraisal)fields[2]));
                }
                if (reader.ReadLine() != null) throw new InvalidDataException("Unexpected region replay fields.");
                return new RegionReplay(seed, orders, weights.HasValue ? new RegionEmotion(weights.Value, feedback) : null,
                    tasks ? RegionScenario.TaskSeason : season ? RegionScenario.Season : RegionScenario.Watch, through);
            }
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (orders.Count >= RegionVillage.Deadline) throw new InvalidDataException("Too many region orders.");
                orders.Add(ReadOrder(line));
            }
            return new RegionReplay(seed, orders);
        }

        private static RegionOrder ReadOrder(string line, bool tasks = false)
        {
            var fields = Row(line, tasks ? 4 : 3);
            return new RegionOrder(fields[0], (OrderKind)fields[1], fields[2], tasks ? fields[3] : 0);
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
