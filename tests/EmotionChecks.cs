using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ValeWardens.Region;
using static Program;

internal static class EmotionChecks
{
    private static readonly EmotionWeights Candidate = EmotionWeights.Candidate;
    private static readonly EmotionWeights BaselineEquivalent = new EmotionWeights(4, 4, 0, 0);

    private static RegionReplay Plan(int seed, Priority priority, RegionEmotion emotion = null) =>
        new RegionReplay(seed, new[] { new RegionOrder(0, OrderKind.Priority, (int)priority) }, emotion);

    internal static int Survey()
    {
        Console.WriteLine("seed,priority,arm,appraisal_beat,appraisal_event,first_divergence,stable,alive,food,wood,missed," +
            "injuries,rescues,assists,follows,screens,shields,experienced_aid,witnessed_injury");
        foreach (int seed in Enumerable.Range(0, 24).Concat(Enumerable.Range(100, 12)))
            foreach (var priority in new[] { Priority.Balanced, Priority.Food, Priority.Fuel })
            {
                var baselineFrames = new List<string>();
                var candidateFrames = new List<string>();
                var baseline = Plan(seed, priority).Play(RelationshipUse.Both, w => baselineFrames.Add(Physical(w)));
                var candidate = Plan(seed, priority, new RegionEmotion(Candidate))
                    .Play(RelationshipUse.Both, w => candidateFrames.Add(Physical(w)));
                var source = candidate.EmotionChanges.FirstOrDefault();
                Print("Baseline", baseline, default, 0);
                Print("Candidate", candidate, default, Difference(baselineFrames, candidateFrames));
                foreach (var appraisal in new[] { CareAppraisal.MoreConcern, CareAppraisal.LessConcern })
                {
                    var feedback = source.SourceEvent == 0 ? Array.Empty<EmotionFeedback>() :
                        new[] { new EmotionFeedback(source.Beat, source.SourceEvent, appraisal) };
                    var frames = new List<string>();
                    var world = Plan(seed, priority, new RegionEmotion(Candidate, feedback))
                        .Play(RelationshipUse.Both, w => frames.Add(Physical(w)));
                    int divergence = Difference(candidateFrames, frames);
                    Require(divergence == 0 || divergence > source.Beat, "appraisals leave the settled prefix intact");
                    Print(appraisal.ToString(), world, source, divergence);
                }

                void Print(string arm, RegionVillage world, EmotionChange experience, int firstDivergence)
                {
                    int Count(EventKind kind) => world.Events.Count(e => e.Kind == kind);
                    int Observed(EmotionExperience type) => world.EmotionChanges.Count(c => c.Experience == type && !c.Appraisal.HasValue);
                    Console.WriteLine($"{seed},{priority},{arm},{experience.Beat},{experience.SourceEvent},{firstDivergence}," +
                        $"{(world.Stable ? 1 : 0)},{world.Survivors},{world.Food},{world.Wood},{world.UnfedMeals},{world.Injuries}," +
                        $"{Count(EventKind.Rescue)},{Count(EventKind.Assist)},{Count(EventKind.Follow)},{Count(EventKind.Screen)}," +
                        $"{Count(EventKind.Shield)},{Observed(EmotionExperience.ReceivedAid)},{Observed(EmotionExperience.WitnessedInjury)}");
                }
            }
        return 0;
    }

    private static int Difference(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        for (int i = 0; i < left.Count; i++)
            if (left[i] != right[i]) return i + 1;
        return 0;
    }

    private static string Physical(RegionVillage w) =>
        $"{w.Food}:{w.Wood}:{w.Stamina}:{w.Passenger}:{w.UnfedMeals}:{w.Injuries}:{Trip(w.Guardian)}|" +
        string.Join("|", w.Workers.Select(p => $"{Trip(p.Travel)}:{p.Carried}:{p.Alive}:{p.Food}:{p.Wood}:" +
            $"{p.PackedMeal}:{p.Hunger}:{p.WoundedUntil}:{p.ColdUntil}:{p.Trust}")) + "|" +
        string.Join("|", w.Events.Where(e => e.Beat == w.Beat).Select(e =>
            $"{e.Kind}:{(e.Kind == EventKind.Assist ? e.Text.Split('.')[0] : e.Text)}"));

    private static string Trip(Traveller traveller) => $"{traveller.Location}:{traveller.Destination}:{traveller.ArrivalBeat}";

    private sealed class CaptureRules : IRegionGuardianPolicy
    {
        private readonly RegionGuardianRules rules = new RegionGuardianRules();
        public string Observation;
        public GuardianAction Action;

        public GuardianAction Choose(GuardianObservation view)
        {
            Observation = $"{view.Location}:{view.Request}:{view.Stamina}:{view.Carrying}:{view.SeesShortage}:" +
                $"{view.FamiliarDeparture}:{view.BeatsToSupper}|" + string.Join("|", view.Nearby.Select(p =>
                    $"{p.Index}:{p.Load}:{p.Familiarity}:{p.Wounded}:{p.Working}"));
            return Action = rules.Choose(view);
        }
    }

    internal static void DecisionBoundary()
    {
        int matched = 0, different = 0;
        foreach (int seed in new[] { 0, 4, 7, 12, 21, 23, 100, 103, 111 })
            foreach (var priority in new[] { Priority.Balanced, Priority.Food, Priority.Fuel })
            {
                var plain = new CaptureRules();
                var equal = new CaptureRules();
                var experimental = new CaptureRules();
                var baseline = new RegionVillage(seed, plain);
                var equivalent = new RegionVillage(seed, equal, weights: BaselineEquivalent);
                var candidate = new RegionVillage(seed, experimental, weights: Candidate);
                bool branched = false;
                foreach (var w in new[] { baseline, equivalent, candidate })
                    w.Queue(new RegionOrder(0, OrderKind.Priority, (int)priority));
                while (!baseline.Complete)
                {
                    plain.Observation = equal.Observation = experimental.Observation = null;
                    baseline.Advance();
                    equivalent.Advance();
                    candidate.Advance();
                    Require(plain.Observation == equal.Observation && plain.Action.Equals(equal.Action) &&
                        Physical(baseline) == Physical(equivalent), "equivalent state has exactly the same rules and physical settlement");
                    if (!branched)
                    {
                        branched = Physical(baseline) != Physical(candidate);
                        Require(!branched || plain.Observation != experimental.Observation,
                            "identical observed state also settles identically in the candidate");
                    }
                    if (plain.Observation == null || experimental.Observation == null) continue;
                    if (plain.Observation == experimental.Observation)
                    {
                        Require(plain.Action.Equals(experimental.Action),
                            "same complete observation and projected concern have the same program decision");
                        matched++;
                    }
                    else if (!plain.Action.Equals(experimental.Action)) different++;
                }
            }
        Require(matched > 100 && different > 0, "test exercises both equal observations and diverging decisions");
    }

    internal static void Safety()
    {
        var rules = new RegionGuardianRules();
        var bay = new[] { new LocalWorker(0, 5, 3, true, false), new LocalWorker(1, 2, 3, false, true),
            new LocalWorker(2, 4, 0, true, false) };
        GuardianAction Choose(int stamina, bool carrying = false) => rules.Choose(
            new GuardianObservation(Place.Forest, null, stamina, carrying, false, bay, -1, 6));
        Require(Choose(8).Kind == ActionKind.Lift && Choose(8).Person == 2,
            "eligible injured stranger precedes both a familiar worker and an overweight patient");
        Require(Choose(8, true).Equals(new GuardianAction(ActionKind.Travel)) &&
            Choose(2, true).Kind == ActionKind.Rest && Choose(2).Kind == ActionKind.Rest,
            "passenger return and safe stamina take precedence regardless of concern");
        var request = new GuardianObservation(Place.Village, Place.Farm, 8, false, false, Array.Empty<LocalWorker>(), 1, 6);
        Require(rules.Choose(request).Equals(new GuardianAction(ActionKind.Travel, Place.Farm)),
            "the local request retains its priority over a departure");

        foreach (int seed in Enumerable.Range(0, 24).Concat(Enumerable.Range(100, 12)))
            foreach (var priority in new[] { Priority.Balanced, Priority.Food, Priority.Fuel })
                Plan(seed, priority, new RegionEmotion(Candidate)).Play(RelationshipUse.Both, w =>
                {
                    Require(w.Food + w.Eaten + w.LostFood + w.Workers.Sum(p => p.Food + (p.PackedMeal ? 1 : 0)) ==
                        RegionVillage.InitialFood + w.HarvestedFood, "food is conserved with model state");
                    Require(w.Wood + w.Burned + w.LostWood + w.Workers.Sum(p => p.Wood) ==
                        RegionVillage.InitialWood + w.HarvestedWood, "wood is conserved with model state");
                    Require(w.Stamina >= 0 && w.Stamina <= RegionVillage.MaxStamina &&
                        w.Workers.Count(p => p.Carried) == (w.Passenger < 0 ? 0 : 1) &&
                        w.Workers.All(p => p.Load <= RegionVillage.Capacity && p.Familiarity >= 0 && p.Familiarity <= 3),
                        "stamina, passenger, cargo and projected concern stay bounded");
                    Require(w.Events.All(e => e.Evidence >= 0 && e.Evidence < e.Id), "causal links are earlier settled events");
                });
    }

    internal static void Grounding()
    {
        var world = new RegionVillage(4, Candidate);
        while (world.Beat < 5) world.Advance();
        var remote = world.Events.Single(e => e.Kind == EventKind.Injury);
        Require(world.Guardian.Location == null && world.EmotionChanges.Count == 0,
            "the public journal sees an injury while Graywing is in transit, its state sees nothing");
        Reject(() => world.ApplyEmotionFeedback(new EmotionFeedback(5, remote.Id, CareAppraisal.MoreConcern)));
        while (world.Beat < 13) world.Advance();
        var aid = world.EmotionChanges.Single();
        Require(aid.Beat == 13 && aid.Person == 1 && aid.Before == 0 && aid.After == 4 &&
            aid.Experience == EmotionExperience.ReceivedAid && world.Events[aid.SourceEvent - 1].Kind == EventKind.Assist,
            "only Fen's actual assistance creates this directed state");
        Reject(() => world.ApplyEmotionFeedback(new EmotionFeedback(13, aid.SourceEvent + 1000, CareAppraisal.MoreConcern)));
        Reject(() => world.ApplyEmotionFeedback(new EmotionFeedback(13, aid.SourceEvent - 1, CareAppraisal.MoreConcern)));
        Reject(() => world.ApplyEmotionFeedback(new EmotionFeedback(12, aid.SourceEvent, CareAppraisal.MoreConcern)));
        Reject(() => world.ApplyEmotionFeedback(new EmotionFeedback(13, aid.SourceEvent, (CareAppraisal)9)));
        Require(world.EmotionChanges.Count == 1 && world.Workers[1].Concern == 4, "invalid input is inert");
        string before = Physical(world);
        var result = world.ApplyEmotionFeedback(new EmotionFeedback(13, aid.SourceEvent, CareAppraisal.LessConcern));
        Require(result.Before == 4 && result.After == 0 && result.Person == 1 && result.SourceEvent == aid.SourceEvent &&
            world.Workers.All(p => p.Concern == 0) && world.EmotionModel.ToString() == Candidate.ToString() &&
            Physical(world) == before, "appraisal updates only concern, with physical state and weights intact");
        Reject(() => world.ApplyEmotionFeedback(new EmotionFeedback(13, aid.SourceEvent, CareAppraisal.MoreConcern)));
        world.Advance();
        Require(!world.Events.Any(e => e.Beat == 14 && e.Kind == EventKind.Follow), "subsequent choices still come from the rules");
        while (world.Advance()) { }
        Require(!world.Stable && world.Food == 2 && world.Wood == 10 && world.UnfedMeals == 1 && world.Injuries == 4,
            "an appraisal that suppresses real care can make the outcome worse");

        var untreated = Plan(4, Priority.Balanced, new RegionEmotion(Candidate)).Play();
        var witness = untreated.EmotionChanges.Single(c => c.Experience == EmotionExperience.WitnessedInjury);
        Require(witness.Beat == 41 && witness.Person == 2 && witness.After == 4 &&
            untreated.Events[witness.SourceEvent - 1].Kind == EventKind.Injury &&
            untreated.Events.Any(e => e.Beat == 41 && e.Kind == EventKind.Lift && e.Evidence == witness.SourceEvent),
            "a directly seen injury supports concern, while urgent aid still settles at that beat");
    }

    internal static void NaturalEffect()
    {
        foreach (var (seed, priority, beat, injuryDelta, missedDelta) in new[]
            { (23, Priority.Food, 43, -1, -1), (22, Priority.Fuel, 56, 1, 1) })
        {
            var baselineFrames = new List<string>();
            var candidateFrames = new List<string>();
            var baseline = Plan(seed, priority).Play(RelationshipUse.Both, w => baselineFrames.Add(Physical(w)));
            var candidate = Plan(seed, priority, new RegionEmotion(Candidate)).Play(RelationshipUse.Both, w =>
            {
                candidateFrames.Add(Physical(w));
                if (w.Beat != beat) return;
                var prior = w.EmotionChanges.Last();
                Require(w.Passenger == 2 && prior.Beat == beat && prior.Person == 2 &&
                    prior.After / EmotionWeights.Unit > prior.Before / EmotionWeights.Unit &&
                    prior.Experience == EmotionExperience.WitnessedInjury && w.Events[prior.SourceEvent - 1].Kind == EventKind.Injury,
                    "the witnessed injury raised concern for the eligible patient Graywing lifted");
            });
            var lift = baseline.Events.Single(e => e.Beat == beat && e.Kind == EventKind.Lift);
            Require(Difference(baselineFrames, candidateFrames) == beat && lift.Text.Contains("wounded Fen") &&
                candidate.Events.Any(e => e.Beat == beat && e.Kind == EventKind.Lift && e.Text.Contains("wounded Ivo")),
                "the first physical difference is the rules' choice among two locally injured residents");
            Require(candidate.Injuries - baseline.Injuries == injuryDelta && candidate.UnfedMeals - baseline.UnfedMeals == missedDelta &&
                candidate.Events.Count(e => e.Kind == EventKind.Rescue) == baseline.Events.Count(e => e.Kind == EventKind.Rescue),
                "the new rescue preference has contradictory safety and meal outcomes across seeds");
        }
    }

    internal static void Bounds()
    {
        for (int retention = 0; retention <= 4; retention++)
            for (int signal = 0; signal <= 4; signal++)
                for (int state = 0; state <= EmotionWeights.Limit; state++)
                {
                    var weights = new EmotionWeights(retention, signal, signal, signal);
                    foreach (int next in new[] { weights.Observe(state, EmotionExperience.ReceivedAid),
                        weights.Observe(state, EmotionExperience.WitnessedInjury), weights.Appraise(state, CareAppraisal.MoreConcern),
                        weights.Appraise(state, CareAppraisal.LessConcern) })
                        Require(next >= 0 && next <= EmotionWeights.Limit, "all allowed parameters and states respect limits");
                }
        Require(Candidate.Observe(4, EmotionExperience.ReceivedAid) == 7 &&
            Candidate.Observe(12, EmotionExperience.WitnessedInjury) == 12 &&
            Candidate.Appraise(11, CareAppraisal.MoreConcern) == 12 && Candidate.Appraise(3, CareAppraisal.LessConcern) == 0,
            "known recurrence and both saturation edges");
        string header = EmotionWeights.Format + "\n";
        Require(EmotionWeights.Read(new StringReader(header + Candidate + "\n")).ToString() == Candidate.ToString(), "load named model format");
        foreach (string data in new[] { "", header, header + "3 4 5 4\n", header + "3 4 4\n", header + "-1 4 4 4\n",
            header + "3 NaN 4 4\n", header + "3 4 2147483648 4\n", header + "3 4 4 4\nextra\n",
            "Vale Wardens Guardian Emotion 2\n3 4 4 4\n", "Vale Wardens Escort Preferences 1\n1 0 0\n" })
            Reject(() => EmotionWeights.Read(new StringReader(data)));
        Reject(() => new RegionEmotion(Candidate, Enumerable.Range(1, 9)
            .Select(n => new EmotionFeedback(13, n, CareAppraisal.MoreConcern))));
    }

    private static string Journal(RegionVillage world) => string.Join("\n", world.EmotionChanges.Select(c =>
        $"{c.Beat}:{c.SourceEvent}:{c.Person}:{c.Experience}:{c.Before}:{c.After}:{c.Appraisal}"));

    internal static void Replay()
    {
        var original = Plan(4, Priority.Balanced, new RegionEmotion(Candidate)).Play();
        var ivo = original.EmotionChanges.Where(e => e.Person == 2).ToArray();
        var feedback = new[] { new EmotionFeedback(47, ivo[1].SourceEvent, CareAppraisal.MoreConcern),
            new EmotionFeedback(47, ivo[0].SourceEvent, CareAppraisal.LessConcern) };
        var plan = Plan(4, Priority.Balanced, new RegionEmotion(new EmotionWeights(4, 4, 4, 4), feedback));
        using var output = new StringWriter();
        plan.Write(output);
        var restored = RegionReplay.Read(new StringReader(output.ToString()));
        Require(output.ToString().StartsWith("Vale Wardens Region 3") && restored.Emotion.Weights.ToString() == "4 4 4 4" &&
            restored.Emotion.Feedback.Select(f => f.SourceEvent).SequenceEqual(feedback.Select(f => f.SourceEvent)),
            "V3 embeds the exact weights and same-beat order");
        var originalFrames = new List<string>();
        var replayFrames = new List<string>();
        var first = plan.Play(RelationshipUse.Both, w => originalFrames.Add(Physical(w)));
        var second = restored.Play(RelationshipUse.Both, w => replayFrames.Add(Physical(w)));
        Require(originalFrames.SequenceEqual(replayFrames) && Journal(first) == Journal(second) &&
            first.Events.SequenceEqual(second.Events), "V3 rebuilds every event and state transition");
        var appraisals = second.EmotionChanges.Where(c => c.Appraisal.HasValue).ToArray();
        Require(appraisals.Length == 2 && appraisals[0].Before == 8 && appraisals[0].After == 12 && appraisals[1].After == 8,
            "same-beat appraisals credit different events in submitted order");
        var legacy = RegionReplay.Read(new StringReader("Vale Wardens Region 1\n4\n")).Play();
        Require(!legacy.EmotionModel.HasValue && legacy.Food == 6 && legacy.Wood == 7 && legacy.Stable, "V1 keeps its procedural meaning");
        const string v2 = "Vale Wardens Region 2\n4\n2 1 1\n1 0 0\n0 0 0\n14 14 0 1\n";
        string error = "";
        try { RegionReplay.Read(new StringReader(v2)); }
        catch (InvalidDataException rejected) { error = rejected.Message; }
        Require(error.Contains("archival"), "V2 explicitly requires its original action-model runtime");
        foreach (string invalid in new[] { "Vale Wardens Region 4\n4\n", "Vale Wardens Region 3\n4\n0 9\n",
            output + "extra\n", output.ToString().Replace(EmotionWeights.Format, "Vale Wardens Guardian Emotion 2"),
            output.ToString().Replace("4 4 4 4", "4 4 9 4"), output.ToString().Replace("47 ", "12 ") })
            Reject(() => RegionReplay.Read(new StringReader(invalid)).Play());
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Accepted invalid model, appraisal, or replay data.");
    }
}
