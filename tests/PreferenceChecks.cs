using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ValeWardens.Region;
using static Program;

internal static class PreferenceChecks
{
    internal static int Survey()
    {
        Console.WriteLine("seed,priority,prior,arm,teaching_beat,examples,rest_choices,first_rest,first_reserve,first_late," +
            "reserve_examples,late_examples,reserve_rest,late_rest," +
            "bias,reserve,late,stable,alive,food,wood,missed,injuries,shields");
        foreach (int seed in Enumerable.Range(0, 24).Concat(Enumerable.Range(100, 12)))
            foreach (var priority in new[] { Priority.Balanced, Priority.Food, Priority.Fuel })
                foreach (var weights in new[] { new PreferenceWeights(1, 0, 0), new PreferenceWeights(1, 1, 0),
                    new PreferenceWeights(1, 0, 1) })
                {
                    var rule = Plan(seed, priority, PreferenceMode.Rule, weights).Play();
                    var prefix = rule.Preference.Episodes.FirstOrDefault();
                    foreach (var arm in new[] { "Rule", "Frozen", "Online", "Reversed" })
                    {
                        var feedback = prefix.Beat == 0 ? Array.Empty<EscortFeedback>() : new[] { Feedback(prefix.Beat,
                            arm == "Reversed" ? FeedbackVerdict.Encourage : FeedbackVerdict.Discourage) };
                        var mode = arm == "Rule" ? PreferenceMode.Rule : arm == "Frozen" ? PreferenceMode.Frozen : PreferenceMode.Online;
                        var world = Plan(seed, priority, mode, weights, feedback).Play();
                        var rest = world.Preference.Episodes.Where(e => e.Action == EscortChoice.Rest).ToArray();
                        var after = world.Preference.Weights;
                        Console.WriteLine($"{seed},{priority},{weights},{arm},{prefix.Beat},{world.Preference.Episodes.Count}," +
                            $"{rest.Length},{rest.FirstOrDefault().Beat},{Convert.ToInt32(prefix.Reserve)},{Convert.ToInt32(prefix.Late)}," +
                            $"{world.Preference.Episodes.Count(e => e.Reserve)},{world.Preference.Episodes.Count(e => e.Late)}," +
                            $"{rest.Count(e => e.Reserve)},{rest.Count(e => e.Late)}," +
                            $"{after.Bias},{after.Reserve},{after.Late},{Convert.ToInt32(world.Stable)},{world.Survivors}," +
                            $"{world.Food},{world.Wood},{world.UnfedMeals},{world.Injuries},{world.Events.Count(e => e.Kind == EventKind.Shield)}");
                    }
                }
        return 0;
    }

    private static EscortFeedback Feedback(int beat, FeedbackVerdict verdict) =>
        new EscortFeedback(beat, beat, EscortChoice.Follow, verdict);

    private static RegionReplay Plan(int seed, Priority priority, PreferenceMode mode, PreferenceWeights weights,
        params EscortFeedback[] feedback) => new RegionReplay(seed,
        new[] { new RegionOrder(0, OrderKind.Priority, (int)priority) }, new RegionCoaching(mode, weights, feedback));

    private static GuardianObservation View(Place site = Place.Village, int stamina = 4, int familiar = 1,
        bool carrying = false, bool shortage = false, Place? request = null, int supper = 10) =>
        new GuardianObservation(site, request, stamina, carrying, shortage, Array.Empty<LocalWorker>(), familiar, supper);

    internal static void Eligibility()
    {
        var follow = new GuardianAction(ActionKind.Travel, Place.Forest, 1);
        Require(GuardianPreference.Eligible(View(), follow, 14), "two distinct available actions");
        foreach (var view in new[] { View(site: Place.Den), View(stamina: 3), View(stamina: 8), View(familiar: -1),
            View(carrying: true), View(shortage: true), View(request: Place.Farm) })
            Require(!GuardianPreference.Eligible(view, follow, 14), "hard eligibility mask comes before scores");
        Require(!GuardianPreference.Eligible(View(), follow, 56) &&
            !GuardianPreference.Eligible(View(), new GuardianAction(ActionKind.Lift, person: 2), 14) &&
            !GuardianPreference.Eligible(View(), new GuardianAction(ActionKind.Travel, Place.Forest, 2), 14),
            "never replace emergency aid, an unheard departure or a terminal leg");

        var preference = new GuardianPreference(PreferenceMode.Online, new PreferenceWeights(1, 3, -2));
        Require(preference.Score(View(familiar: 0)) == 1 && preference.Score(View(familiar: 2)) == 1 &&
            preference.Score(View(stamina: 6, supper: 7)) == 4 && preference.Score(View(stamina: 5, supper: 6)) == -1 &&
            preference.Score(View(stamina: 6, supper: 6)) == 2, "identity excluded; only two local features affect score");
        var plan = new RegionReplay(4, new[] { new RegionOrder(13, OrderKind.RequestVisit, (int)Place.Farm) },
            new RegionCoaching(PreferenceMode.Frozen, new PreferenceWeights(-8, 0, 0), Array.Empty<EscortFeedback>()));
        var world = plan.Play();
        Require(world.Events.Any(e => e.Beat == 14 && e.Kind == EventKind.Depart && e.Text.StartsWith("Graywing") &&
            e.Text.Contains("Farm")) && !world.Preference.Episodes.Any(e => e.Beat == 14),
            "a real player visit bypasses even a very strong rest preference");
    }

    internal static void Credit()
    {
        var world = new RegionVillage(4, PreferenceMode.Online, PreferenceWeights.Initial);
        var pref = world.Preference;
        while (world.Beat < 13) world.Advance();
        Reject(() => world.ApplyEscortFeedback(Feedback(14, FeedbackVerdict.Discourage)), "unsettled decision");
        world.Advance();
        Reject(() => world.ApplyEscortFeedback(new EscortFeedback(14, 14, EscortChoice.Rest, FeedbackVerdict.Encourage)),
            "actual action mismatch");
        Reject(() => world.ApplyEscortFeedback(new EscortFeedback(14, 1, EscortChoice.Follow, FeedbackVerdict.Encourage)),
            "no teachable event");
        Require(pref.Updates.Count == 0 && pref.Weights.Bias == 1, "invalid feedback is inert");
        var update = world.ApplyEscortFeedback(Feedback(14, FeedbackVerdict.Discourage));
        Require(update.Before.Bias == 1 && update.After.Bias == -1 &&
            world.Events[update.ActionEvent - 1].Kind == EventKind.Depart &&
            world.Events.Last().Evidence == update.ActionEvent, "credits the actual paid departure");
        Reject(() => world.ApplyEscortFeedback(Feedback(14, FeedbackVerdict.Encourage)), "same episode already consumed");
        Require(pref.Updates.Count == 1 && pref.Weights.Bias == -1 && world.Events.Last().Kind == EventKind.EscortFeedback,
            "duplicate feedback does not learn again");
        while (world.Beat < 37) world.Advance();
        var correction = world.ApplyEscortFeedback(new EscortFeedback(37, 37, EscortChoice.Rest, FeedbackVerdict.Discourage));
        Require(pref.Updates.Count == 2 && correction.Before.Bias == -1 && correction.After.Bias == 1 &&
            world.Events[correction.ActionEvent - 1].Kind == EventKind.EscortRest, "a settled rest can be separately corrected");
    }

    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Accepted " + message);
    }

    internal static void Bounds()
    {
        var positive = new PreferenceWeights(8, -8, -8).Learn(true, true, 1);
        var negative = new PreferenceWeights(-8, 8, 8).Learn(true, true, -1);
        Require(positive.ToString() == "8 -6 -6" && negative.ToString() == "-8 6 6", "saturating updates are bounded");
        string header = "Vale Wardens Escort Preferences 1\n";
        foreach (string input in new[] { "", header, header + "9 0 0\n", header + "NaN 0 0\n", header + "0 0 2147483648\n",
            header + "1 0 0\nextra\n", "Vale Wardens Escort Preferences 999\n1 0 0\n" })
            Reject(() => PreferenceWeights.Read(new StringReader(input)), "bad model checkpoint");
        Reject(() => new RegionCoaching(PreferenceMode.Online, PreferenceWeights.Initial,
            OversizedFeedback()), "oversized feedback journal");
        Reject(() => new RegionVillage(4, (PreferenceMode)99, PreferenceWeights.Initial), "invalid live coaching mode");
        using var output = new StringWriter();
        positive.Write(output);
        Require(PreferenceWeights.Read(new StringReader(output.ToString())).ToString() == positive.ToString(),
            "model weight file round trip");
    }

    private static IEnumerable<EscortFeedback> OversizedFeedback()
    {
        for (int beat = 1; beat <= GuardianPreference.FeedbackBudget + 1; beat++)
            yield return Feedback(beat, FeedbackVerdict.Discourage);
        throw new InvalidOperationException("Read beyond the oversized feedback journal.");
    }

    private static string Evidence(RegionEvent e) => $"{e.Id}:{e.Beat}:{e.Kind}:{e.Evidence}:{e.Text}";

    internal static void Live()
    {
        var initial = PreferenceWeights.Initial;
        var teaching = Feedback(14, FeedbackVerdict.Discourage);
        var frames = new List<string>();
        var frozenFrames = new List<string>();
        string Frame(RegionVillage w) => $"{w.Stamina}:{w.Passenger}:{w.Guardian.Location}:{w.Guardian.Destination}:" +
            $"{w.Food}:{w.Wood}:" + string.Join("|", w.Events.Where(e => e.Kind != EventKind.EscortFeedback).Select(Evidence));
        var online = Plan(4, Priority.Balanced, PreferenceMode.Online, initial, teaching)
            .Play(RelationshipUse.Both, w => frames.Add(Frame(w)));
        var frozen = Plan(4, Priority.Balanced, PreferenceMode.Frozen, initial, teaching)
            .Play(RelationshipUse.Both, w => frozenFrames.Add(Frame(w)));
        var rule = Plan(4, Priority.Balanced, PreferenceMode.Rule, initial, teaching).Play();
        var reversed = Plan(4, Priority.Balanced, PreferenceMode.Online, initial, Feedback(14, FeedbackVerdict.Encourage)).Play();
        Require(frames.Take(36).SequenceEqual(frozenFrames.Take(36)) && frames[36] != frozenFrames[36],
            "same preceding state and actions, only read-out changes at beat 37");
        Require(rule.Events.Select(Evidence).SequenceEqual(frozen.Events.Select(Evidence)), "rule and frozen share the full action trace");
        Require(online.Preference.Episodes.Single(e => e.Beat == 37).Action == EscortChoice.Rest &&
            online.Preference.Weights.Bias == -1 && frozen.Preference.Weights.Bias == 1 &&
            reversed.Preference.Weights.Bias == 3, "real updates flip only the discouraged branch");
        Require(frozen.Preference.Episodes.All(e => e.Action == EscortChoice.Follow) && frozen.Stable &&
            rule.Stable && reversed.Stable && frozen.Food == 6 && !online.Stable && online.Food == 2,
            "preference adherence can sacrifice the village outcome");
        foreach (var world in new[] { online, frozen, reversed })
            Require(world.Food + world.Eaten + world.LostFood + world.Workers.Sum(w => w.Food + (w.PackedMeal ? 1 : 0)) ==
                RegionVillage.InitialFood + world.HarvestedFood &&
                world.Wood + world.Burned + world.LostWood + world.Workers.Sum(w => w.Wood) ==
                RegionVillage.InitialWood + world.HarvestedWood, "resources conserved on each branch");
    }

    internal static void Replay()
    {
        var plan = Plan(4, Priority.Balanced, PreferenceMode.Online, PreferenceWeights.Initial,
            new EscortFeedback(15, 14, EscortChoice.Follow, FeedbackVerdict.Discourage));
        using var output = new StringWriter();
        plan.Write(output);
        Require(output.ToString().StartsWith("Vale Wardens Region 2"), "teaching replay version");
        var original = plan.Play();
        var recovered = RegionReplay.Read(new StringReader(output.ToString())).Play();
        Require(original.Preference.Weights.ToString() == recovered.Preference.Weights.ToString() &&
            original.Events.Select(Evidence).SequenceEqual(recovered.Events.Select(Evidence)), "weights, deltas and world replay");
        var legacy = RegionReplay.Read(new StringReader("Vale Wardens Region 1\n4\n")).Play();
        Require(legacy.Preference == null && legacy.Stable && legacy.Food == 6, "V1 keeps rule behavior");
        foreach (string data in new[] { "Vale Wardens Region 3\n4\n", "Vale Wardens Region 2\n4\n2 0 9\n1 0 0\n",
            "Vale Wardens Region 2\n4\n2 0 1\n1 0 0\n12 14 0 1\n", output + "unexpected\n" })
            Reject(() => RegionReplay.Read(new StringReader(data)), "invalid teaching replay");
    }

    internal static void SameBeatReplay()
    {
        var initial = new PreferenceWeights(2, 0, 0);
        var world = new RegionVillage(4, PreferenceMode.Online, initial);
        while (world.Beat < 37) world.Advance();
        world.ApplyEscortFeedback(Feedback(37, FeedbackVerdict.Encourage));
        world.ApplyEscortFeedback(new EscortFeedback(37, 14, EscortChoice.Follow, FeedbackVerdict.Discourage));
        while (!world.Complete) world.Advance();

        var plan = new RegionReplay(world.Seed, Array.Empty<RegionOrder>(),
            new RegionCoaching(PreferenceMode.Online, initial, world.Preference.Updates.Select(u => u.Feedback)));
        using var output = new StringWriter();
        plan.Write(output);
        var recovered = RegionReplay.Read(new StringReader(output.ToString())).Play();
        Require(world.Preference.Weights.Bias == 0 && recovered.Preference.Weights.Bias == 0 &&
            world.Events.Select(Evidence).SequenceEqual(recovered.Events.Select(Evidence)),
            "feedback submitted on the same beat replays in the original submission order");
    }
}
