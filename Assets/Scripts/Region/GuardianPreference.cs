using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ValeWardens.Region
{
    public enum PreferenceMode { Rule, Frozen, Online }
    public enum EscortChoice { Follow, Rest }
    public enum FeedbackVerdict { Encourage, Discourage }

    public readonly struct PreferenceWeights
    {
        private const string Format = "Vale Wardens Escort Preferences 1";
        public const int Limit = 8;
        public static PreferenceWeights Initial => new PreferenceWeights(1, 0, 0);
        public readonly int Bias, Reserve, Late;

        public PreferenceWeights(int bias, int reserve, int late)
        {
            if (bias < -Limit || bias > Limit || reserve < -Limit || reserve > Limit || late < -Limit || late > Limit)
                throw new ArgumentOutOfRangeException(nameof(bias), "Escort weights must be between -8 and 8.");
            Bias = bias;
            Reserve = reserve;
            Late = late;
        }

        public int Score(bool reserve, bool late) => Bias + (reserve ? Reserve : 0) + (late ? Late : 0);

        internal PreferenceWeights Learn(bool reserve, bool late, int label)
        {
            if (label * Score(reserve, late) >= 2) return this;
            int step = label * 2;
            return new PreferenceWeights(Clamp(Bias + step), Clamp(Reserve + (reserve ? step : 0)),
                Clamp(Late + (late ? step : 0)));
        }

        private static int Clamp(int value) => Math.Max(-Limit, Math.Min(value, Limit));
        public override string ToString() => FormattableString.Invariant($"{Bias} {Reserve} {Late}");

        public void Write(TextWriter writer)
        {
            writer.WriteLine(Format);
            writer.WriteLine(ToString());
        }

        public static PreferenceWeights Read(TextReader reader)
        {
            if (reader.ReadLine() != Format) throw new InvalidDataException("Unsupported escort model version.");
            var weights = Parse(reader.ReadLine());
            if (reader.ReadLine() != null) throw new InvalidDataException("Unexpected escort model fields.");
            return weights;
        }

        internal static PreferenceWeights Parse(string line)
        {
            var parts = line?.Split(' ');
            if (parts == null || parts.Length != 3) throw new InvalidDataException("Expected exactly three escort weights.");
            var values = new int[3];
            for (int i = 0; i < values.Length; i++)
                if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]) ||
                    values[i] < -Limit || values[i] > Limit)
                    throw new InvalidDataException("Invalid or out-of-bounds escort weight.");
            return new PreferenceWeights(values[0], values[1], values[2]);
        }
    }

    public readonly struct EscortEpisode
    {
        public readonly int Beat, ActionEvent, Person, Score;
        public readonly bool Reserve, Late;
        public readonly EscortChoice Action;

        internal EscortEpisode(int beat, int actionEvent, int person, int score, bool reserve, bool late, EscortChoice action)
        {
            Beat = beat;
            ActionEvent = actionEvent;
            Person = person;
            Score = score;
            Reserve = reserve;
            Late = late;
            Action = action;
        }
    }

    public readonly struct EscortFeedback
    {
        public readonly int AfterBeat, DecisionBeat;
        public readonly EscortChoice Action;
        public readonly FeedbackVerdict Verdict;

        public EscortFeedback(int afterBeat, int decisionBeat, EscortChoice action, FeedbackVerdict verdict)
        {
            AfterBeat = afterBeat;
            DecisionBeat = decisionBeat;
            Action = action;
            Verdict = verdict;
        }
    }

    public readonly struct PreferenceUpdate
    {
        public readonly EscortFeedback Feedback;
        public readonly int ActionEvent;
        public readonly PreferenceWeights Before, After;

        internal PreferenceUpdate(EscortFeedback feedback, int actionEvent, PreferenceWeights before, PreferenceWeights after)
        {
            Feedback = feedback;
            ActionEvent = actionEvent;
            Before = before;
            After = after;
        }
    }

    public sealed class RegionCoaching
    {
        public PreferenceMode Mode { get; }
        public PreferenceWeights Initial { get; }
        public IReadOnlyList<EscortFeedback> Feedback { get; }

        public RegionCoaching(PreferenceMode mode, PreferenceWeights initial, IEnumerable<EscortFeedback> feedback)
        {
            GuardianPreference.ValidateMode(mode);
            if (feedback == null) throw new ArgumentNullException(nameof(feedback));
            var list = new List<EscortFeedback>();
            var seen = new HashSet<int>();
            foreach (var item in feedback)
            {
                if (list.Count == GuardianPreference.FeedbackBudget)
                    throw new InvalidDataException("Escort feedback budget exhausted.");
                if (item.DecisionBeat < 1 || item.AfterBeat < item.DecisionBeat || item.AfterBeat > RegionVillage.Deadline ||
                    (item.Action != EscortChoice.Follow && item.Action != EscortChoice.Rest) ||
                    (item.Verdict != FeedbackVerdict.Encourage && item.Verdict != FeedbackVerdict.Discourage) ||
                    !seen.Add(item.DecisionBeat))
                    throw new InvalidDataException("Escort feedback requires a distinct prior decision, action and verdict.");
                list.Add(item);
            }
            Mode = mode;
            Initial = initial;
            // Stable ordering preserves the original submission order within a beat.
            Feedback = list.OrderBy(item => item.AfterBeat).ToList().AsReadOnly();
        }
    }

    public sealed class GuardianPreference
    {
        public const int FeedbackBudget = 8;
        private readonly List<EscortEpisode> episodes = new List<EscortEpisode>();
        private readonly List<PreferenceUpdate> updates = new List<PreferenceUpdate>();
        public PreferenceMode Mode { get; }
        public PreferenceWeights Weights { get; private set; }
        public IReadOnlyList<EscortEpisode> Episodes { get; }
        public IReadOnlyList<PreferenceUpdate> Updates { get; }

        internal GuardianPreference(PreferenceMode mode, PreferenceWeights weights)
        {
            ValidateMode(mode);
            Mode = mode;
            Weights = weights;
            Episodes = episodes.AsReadOnly();
            Updates = updates.AsReadOnly();
        }

        internal static void ValidateMode(PreferenceMode mode)
        {
            if (mode != PreferenceMode.Rule && mode != PreferenceMode.Frozen && mode != PreferenceMode.Online)
                throw new InvalidDataException("Unknown escort policy.");
        }

        internal static bool Eligible(GuardianObservation view, GuardianAction rule, int beat) =>
            view.Location == Place.Village && !view.Carrying && !view.SeesShortage && !view.Request.HasValue &&
            view.Stamina >= 4 && view.Stamina < RegionVillage.MaxStamina && beat <= RegionVillage.Deadline - 5 &&
            view.FamiliarDeparture >= 0 && rule.Kind == ActionKind.Travel &&
            rule.Target == Place.Forest && rule.Person == view.FamiliarDeparture;

        internal int Score(GuardianObservation view) => Weights.Score(view.Stamina >= 6, view.BeatsToSupper <= 6);

        internal void Settle(GuardianObservation before, int beat, int eventId, int score, EscortChoice action) =>
            episodes.Add(new EscortEpisode(beat, eventId, before.FamiliarDeparture, score,
                before.Stamina >= 6, before.BeatsToSupper <= 6, action));

        internal PreferenceUpdate Teach(int currentBeat, EscortFeedback feedback)
        {
            if (feedback.AfterBeat != currentBeat || feedback.DecisionBeat > currentBeat ||
                (feedback.Verdict != FeedbackVerdict.Encourage && feedback.Verdict != FeedbackVerdict.Discourage))
                throw new InvalidDataException("Feedback must follow its settled decision and use a known verdict.");
            foreach (var prior in updates)
                if (prior.Feedback.DecisionBeat == feedback.DecisionBeat)
                    throw new InvalidDataException("This decision already has feedback.");
            if (updates.Count >= FeedbackBudget) throw new InvalidDataException("Escort feedback budget exhausted.");
            foreach (var episode in episodes)
            {
                if (episode.Beat != feedback.DecisionBeat) continue;
                if (episode.Action != feedback.Action)
                    throw new InvalidDataException("Feedback action does not match the action that settled.");
                var before = Weights;
                int label = (episode.Action == EscortChoice.Follow ? 1 : -1) *
                    (feedback.Verdict == FeedbackVerdict.Encourage ? 1 : -1);
                if (Mode == PreferenceMode.Online) Weights = Weights.Learn(episode.Reserve, episode.Late, label);
                var update = new PreferenceUpdate(feedback, episode.ActionEvent, before, Weights);
                updates.Add(update);
                return update;
            }
            throw new InvalidDataException("There is no settled escort preference episode on that beat.");
        }
    }
}
