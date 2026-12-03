using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ValeWardens.Region
{
    public enum EmotionExperience { ReceivedAid, WitnessedInjury }
    public enum CareAppraisal { MoreConcern = 1, LessConcern = 2 }

    public readonly struct EmotionWeights
    {
        internal const string Format = "Vale Wardens Guardian Emotion 1";
        public const int Unit = 4, Limit = 12;
        public static EmotionWeights Candidate => new EmotionWeights(3, 4, 4, 4);
        public readonly int Retention, Aid, Injury, Appraisal;

        public EmotionWeights(int retention, int aid, int injury, int appraisal)
        {
            if (!IsWeight(retention) || !IsWeight(aid) || !IsWeight(injury) || !IsWeight(appraisal))
                throw new ArgumentOutOfRangeException(nameof(retention), "Emotion weights must be between 0 and 4.");
            Retention = retention;
            Aid = aid;
            Injury = injury;
            Appraisal = appraisal;
        }

        private static bool IsWeight(int value) => value >= 0 && value <= Unit;
        internal static int Clamp(int value) => Math.Max(0, Math.Min(value, Limit));

        internal int Observe(int before, EmotionExperience experience)
        {
            int signal = experience == EmotionExperience.ReceivedAid ? Aid : Injury;
            return Clamp((Retention * before + Unit / 2) / Unit + signal);
        }

        internal int Appraise(int before, CareAppraisal appraisal) =>
            Clamp(before + (appraisal == CareAppraisal.MoreConcern ? Appraisal : -Appraisal));

        public override string ToString() => FormattableString.Invariant($"{Retention} {Aid} {Injury} {Appraisal}");

        public static EmotionWeights Read(TextReader reader)
        {
            if (reader.ReadLine() != Format) throw new InvalidDataException("Unsupported guardian emotion model version.");
            var weights = Parse(reader.ReadLine());
            if (reader.ReadLine() != null) throw new InvalidDataException("Unexpected guardian emotion model fields.");
            return weights;
        }

        internal static EmotionWeights Parse(string line)
        {
            var fields = line?.Split(' ');
            if (fields == null || fields.Length != 4) throw new InvalidDataException("Expected exactly four emotion weights.");
            var values = new int[4];
            for (int i = 0; i < values.Length; i++)
                if (!int.TryParse(fields[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]) || !IsWeight(values[i]))
                    throw new InvalidDataException("Invalid or out-of-bounds emotion weight.");
            return new EmotionWeights(values[0], values[1], values[2], values[3]);
        }
    }

    public readonly struct EmotionFeedback
    {
        public readonly int AfterBeat, SourceEvent;
        public readonly CareAppraisal Appraisal;

        public EmotionFeedback(int afterBeat, int sourceEvent, CareAppraisal appraisal)
        {
            AfterBeat = afterBeat;
            SourceEvent = sourceEvent;
            Appraisal = appraisal;
        }

        internal bool IsValid => AfterBeat >= 1 && AfterBeat <= RegionVillage.SeasonDeadline && SourceEvent > 0 &&
            (Appraisal == CareAppraisal.MoreConcern || Appraisal == CareAppraisal.LessConcern);
    }

    public readonly struct EmotionChange
    {
        public readonly int Beat, SourceEvent, Person, Before, After;
        public readonly EmotionExperience Experience;
        public readonly CareAppraisal? Appraisal;

        internal EmotionChange(int beat, int sourceEvent, int person, EmotionExperience experience,
            int before, int after, CareAppraisal? appraisal = null)
        {
            Beat = beat;
            SourceEvent = sourceEvent;
            Person = person;
            Experience = experience;
            Before = before;
            After = after;
            Appraisal = appraisal;
        }
    }

    public sealed class RegionEmotion
    {
        public const int FeedbackBudget = 8;
        public EmotionWeights Weights { get; }
        public IReadOnlyList<EmotionFeedback> Feedback { get; }

        public RegionEmotion(EmotionWeights weights, IEnumerable<EmotionFeedback> feedback = null)
        {
            var list = new List<EmotionFeedback>();
            var seen = new HashSet<int>();
            foreach (var item in feedback ?? Array.Empty<EmotionFeedback>())
            {
                if (list.Count == FeedbackBudget) throw new InvalidDataException("Emotion appraisal budget exhausted.");
                if (!item.IsValid || !seen.Add(item.SourceEvent))
                    throw new InvalidDataException("Emotion appraisal requires a valid beat and a distinct source event.");
                list.Add(item);
            }
            Weights = weights;
            Feedback = list.OrderBy(item => item.AfterBeat).ToList().AsReadOnly();
        }
    }
}
