using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ValeWardens.Region;
using static Program;

internal static class SeasonChecks
{
    private static RegionReplay Paired(VillageProject project, int foodAt = 72, int? balancedAt = 96)
    {
        var orders = new List<RegionOrder>
        {
            new RegionOrder(60, OrderKind.Build, (int)project),
            new RegionOrder(foodAt, OrderKind.Priority, (int)Priority.Food)
        };
        if (balancedAt.HasValue)
            orders.Add(new RegionOrder(balancedAt.Value, OrderKind.Priority, (int)Priority.Balanced));
        return new RegionReplay(4, orders, scenario: RegionScenario.Season);
    }

    internal static void Playbooks()
    {
        var granary = Paired(VillageProject.Granary).Play();
        var hearth = Paired(VillageProject.Hearth).Play();
        var wait = new RegionReplay(4, Array.Empty<RegionOrder>(), scenario: RegionScenario.Season).Play();
        Require(wait.Survivors == 3 && !wait.Stable, "a resident-only season can endure without reaching the development goal");
        Require(granary.Stable && hearth.Stable && granary.Beat == 144 && hearth.Beat == 144, "both investments have a complete solution");
        Require(granary.Events.TakeWhile(e => e.Beat <= 60).SequenceEqual(hearth.Events.TakeWhile(e => e.Beat <= 60)),
            "the same seed, opening and event history precede the investment decision");
        Require(granary.GranaryBuilt && !granary.HearthBuilt && hearth.HearthBuilt && !hearth.GranaryBuilt &&
            granary.Food == 6 && hearth.Food == 4 && granary.HeatReserve == 4 && hearth.HeatReserve == 15,
            "more protected food trades against a larger winter heat reserve");
        Require(granary.HarvestedFood == hearth.HarvestedFood && granary.HarvestedWood == hearth.HarvestedWood &&
            granary.Eaten == hearth.Eaten && granary.SpoiledFood == 0 && hearth.SpoiledFood == 2 &&
            granary.Burned == 16 && hearth.Burned == 13, "material differences reconcile to preserved food and fuel efficiency");
        Require(granary.Events.Any(e => e.Kind == EventKind.Assist &&
            granary.Events[e.Evidence - 1].Kind == EventKind.Rescue) &&
            granary.Events.Any(e => e.Kind == EventKind.Shield), "the season retains actual reciprocity and protection");

        var foodGranary = Paired(VillageProject.Granary, 108, null).Play();
        var foodHearth = Paired(VillageProject.Hearth, 108, null).Play();
        var finalGranary = foodGranary.Dusks.Skip(9).ToArray();
        var finalHearth = foodHearth.Dusks.Skip(9).ToArray();
        Require(finalGranary.All(d => d.Cold) && finalHearth.All(d => d.Cold) &&
            finalGranary.Count(d => d.Heated) == 1 && finalHearth.Count(d => d.Heated) == 3 &&
            finalGranary.Sum(d => d.ColdExposures) > finalHearth.Sum(d => d.ColdExposures),
            "an overcommitment to food leaves the granary village cold under the same final weather");
        Require(!foodGranary.Stable && !foodHearth.Stable && foodGranary.Food == 10 && foodHearth.HeatReserve < 4,
            "a full pantry or a warm last evening cannot substitute for the end reserves");

        var fuel = new RegionVillage(4, RegionScenario.Season);
        Require(fuel.Queue(new RegionOrder(0, OrderKind.Priority, (int)Priority.Fuel)), "post the largest fuel push at the opening");
        fuel.Advance();
        Require(fuel.Workers[0].Job == Material.Food && fuel.Workers.Skip(1).All(p => p.Job == Material.Wood),
            "Mara still works for food when both supplies are dangerously low");
    }

    internal static void Construction()
    {
        var world = new RegionVillage(4, RegionScenario.Season);
        RegionOrder Build(VillageProject project) => new RegionOrder(world.Beat, OrderKind.Build, (int)project);
        Require(!world.Queue(Build(VillageProject.Granary), out var rejection) && rejection.Contains("stored wood"),
            "carried or unharvested material cannot pay for a project");
        while (world.Beat < 60) world.Advance();
        var granary = Build(VillageProject.Granary);
        Require(world.Food == 5 && world.Wood == 4 && world.Queue(granary) &&
            !world.Queue(Build(VillageProject.Hearth)) && world.Food == 5 && world.Wood == 4,
            "one queued order and no early debit");
        world.Advance();
        Require(world.ActiveProject == VillageProject.Granary && world.InvestedFood == 2 && world.InvestedWood == 4 &&
            world.Food == 3 && world.Wood == 0 && world.ProjectWork == 1 && world.FoodStorage == 5,
            "the settlement pays once, and the first shift has no finished benefit");
        Require(!world.Queue(granary) && !world.Queue(Build(VillageProject.Granary)) && !world.Queue(Build(VillageProject.Hearth)),
            "stale, same-project and competing orders cannot overlap construction");
        while (!world.GranaryBuilt && !world.Complete)
        {
            world.Advance();
            var work = world.Events.LastOrDefault(e => e.Kind == EventKind.ProjectWork);
            if (work.Beat != world.Beat) continue;
            var ivo = world.Workers[2];
            Require(ivo.Travel.Location == Place.Village && !ivo.Carried &&
                ivo.WoundedUntil <= world.Beat && ivo.ColdUntil <= world.Beat &&
                !world.Events.Any(e => e.Beat == world.Beat && e.Kind == EventKind.Depart && e.Text.StartsWith("Ivo")),
                "the builder is able to work locally and forgoes departure that beat");
        }
        var started = world.Events.Single(e => e.Kind == EventKind.ProjectStarted);
        var finished = world.Events.Single(e => e.Kind == EventKind.ProjectFinished);
        var shifts = world.Events.Where(e => e.Kind == EventKind.ProjectWork).ToArray();
        Require(shifts.Length == 4 && shifts.All(e => e.Evidence == started.Id) &&
            shifts.GroupBy(e => (e.Beat - 1) / 12).All(day => day.Count() <= 2) &&
            shifts.All(e => (e.Beat - 1) % 12 < 6) && finished.Evidence == shifts.Last().Id,
            "four morning shifts with a two-per-day limit ground the upgrade in actual labor");
        Require(finished.Beat == 100 && world.FoodStorage == 10 && !world.Queue(Build(VillageProject.Granary)) &&
            world.InvestedFood == 2 && world.InvestedWood == 4, "time away delays the benefit and the built project cannot be bought twice");
        while (world.Beat < 132) world.Advance();
        while (!world.Complete && (world.Food < 2 || world.Wood < 4)) world.Advance();
        Require(world.Queue(Build(VillageProject.Hearth)), "the other project can be commissioned after completion");
        while (world.Advance()) { }
        Require(!world.HearthBuilt && world.ActiveProject == VillageProject.Hearth && world.ProjectWork < 4 &&
            world.InvestedFood == 4 && world.InvestedWood == 8 && !world.BankedHeat,
            "a late purchase still costs stock without granting a finished benefit");
    }

    private static RegionVillage Manage(int seed, VillageProject? investment, Action<RegionVillage> observe = null)
    {
        var world = new RegionVillage(seed, RegionScenario.Season);
        bool commissioned = false;
        while (!world.Complete)
        {
            int day = world.Beat / RegionVillage.BeatsPerDay + 1;
            int tonight = world.ColdOn(day) ? 2 : 1;
            if (investment.HasValue && !commissioned && day >= 4 && day <= 9 &&
                world.Food >= 5 && world.Wood >= 4 + tonight)
                commissioned = world.Queue(new RegionOrder(world.Beat, OrderKind.Build, (int)investment.Value));
            else if (world.Beat % RegionVillage.BeatsPerDay == 0)
            {
                var priority = Priority.Balanced;
                if (world.Food >= 5 && world.HeatReserve < 2) priority = Priority.Fuel;
                else if (world.HeatReserve >= 6 && world.Food < (world.GranaryBuilt ? 6 : 3))
                    priority = Priority.Food;
                if (priority != world.Priority)
                    Require(world.Queue(new RegionOrder(world.Beat, OrderKind.Priority, (int)priority)), "valid priority update");
            }
            world.Advance();
            observe?.Invoke(world);
        }
        return world;
    }

    internal static int Survey()
    {
        Console.WriteLine("seed,playbook,ready_day4,first_missed,first_cold,complete_beat,goal,alive,food,wood,heat," +
            "missed,cold,injuries,spoiled,burned,final_heated,rescues,assists,shields");
        foreach (int seed in Enumerable.Range(0, 24).Concat(Enumerable.Range(100, 12)))
            foreach (var project in new VillageProject?[] { null, VillageProject.Granary, VillageProject.Hearth })
            {
                var w = Manage(seed, project);
                var first = w.Dusks.Skip(4).Take(2);
                var final = w.Dusks.Skip(9);
                int Count(EventKind kind) => w.Events.Count(e => e.Kind == kind);
                int finished = w.Events.FirstOrDefault(e => e.Kind == EventKind.ProjectFinished).Beat;
                Console.WriteLine($"{seed},{project?.ToString() ?? "NoBuild"},{(w.Dusks[3].Ready ? 1 : 0)}," +
                    $"{first.Sum(d => d.MissedMeals)},{first.Sum(d => d.ColdExposures)},{finished},{(w.Stable ? 1 : 0)}," +
                    $"{w.Survivors},{w.Food},{w.Wood},{w.HeatReserve},{w.UnfedMeals},{w.ColdExposures},{w.Injuries}," +
                    $"{w.SpoiledFood},{w.Burned},{final.Count(d => d.Heated)},{Count(EventKind.Rescue)}," +
                    $"{Count(EventKind.Assist)},{Count(EventKind.Shield)}");
            }
        return 0;
    }

    private static (Place? location, Place? target, int arrival) Leg(Traveller trip) =>
        (trip.Location, trip.Destination, trip.ArrivalBeat);

    internal static void Accounting()
    {
        bool hitReadiness = false, sawColdLoss = false, sawBankedHeat = false, sawShortage = false, sawLift = false;
        foreach (int seed in Enumerable.Range(0, 24).Concat(Enumerable.Range(100, 12)).Append(int.MinValue))
            foreach (var project in new VillageProject?[] { null, VillageProject.Granary, VillageProject.Hearth })
            {
                var before = new[] { ((Place?)Place.Den, (Place?)null, 0), (Place.Village, null, 0),
                    (Place.Village, null, 0), (Place.Village, null, 0) };
                int burned = 0;
                int eventCount = 0;
                bool banked = false;
                var world = Manage(seed, project, w =>
                {
                    Require(w.Food + w.Eaten + w.SpoiledFood + w.InvestedFood + w.LostFood +
                        w.Workers.Sum(p => p.Food + (p.PackedMeal ? 1 : 0)) == RegionVillage.InitialFood + w.HarvestedFood,
                        "food reconciles after every beat");
                    Require(w.Wood + w.Burned + w.InvestedWood + w.LostWood + w.Workers.Sum(p => p.Wood) ==
                        RegionVillage.InitialWood + w.HarvestedWood, "wood reconciles after every beat");
                    Require(w.Food >= 0 && w.Wood >= 0 && w.Stamina >= 0 && w.Stamina <= RegionVillage.MaxStamina &&
                        w.Workers.All(p => p.Load >= 0 && p.Load <= RegionVillage.Capacity), "stock, stamina and capacity bounds");
                    Require(w.Workers.Count(p => p.Carried) == (w.Passenger < 0 ? 0 : 1), "one actual passenger");
                    if (w.Passenger >= 0)
                    {
                        Require(Leg(w.Workers[w.Passenger].Travel) == Leg(w.Guardian) ||
                            (w.Guardian.Location.HasValue && w.Workers[w.Passenger].Travel.Location == w.Guardian.Location),
                            "the lifted resident occupies Graywing's site or journey");
                        sawLift = true;
                    }
                    var current = new[] { Leg(w.Guardian), Leg(w.Workers[0].Travel), Leg(w.Workers[1].Travel), Leg(w.Workers[2].Travel) };
                    for (int i = 0; i < current.Length; i++)
                    {
                        if (i > 0 && !w.Workers[i - 1].Alive) continue;
                        var now = current[i];
                        var (origin, target, arrival) = before[i];
                        if (target.HasValue)
                            Require(w.Beat == arrival ? now.location == target && !now.target.HasValue : now == before[i],
                                "in-flight residents and Graywing reach the site only on the scheduled beat");
                        else if (now.target.HasValue)
                            Require(origin.HasValue && now.arrival == w.Beat + RegionVillage.TravelTime(origin.Value, now.target.Value) &&
                                now.arrival > w.Beat && !now.location.HasValue, "a new journey uses a physical route and takes time");
                        else
                            Require(now.location == origin, "no relocation without a completed journey");
                    }
                    before = current;
                    if (w.Beat % RegionVillage.BeatsPerDay == 0)
                    {
                        var dusk = w.Dusks.Last();
                        int spent = w.Burned - burned;
                        int needed = dusk.Cold ? 2 : 1;
                        int available = (w.Wood + spent) * (w.HearthBuilt ? 2 : 1) + (banked ? 1 : 0);
                        Require(dusk.Heated == (available >= needed) &&
                            w.HeatReserve == available - (dusk.Heated ? needed : 0) && dusk.Cold == w.ColdOn(dusk.Day) &&
                            dusk.HeatReserve == w.HeatReserve && w.Food <= w.FoodStorage, "suppers settle heat and protected stock");
                        sawBankedHeat |= w.BankedHeat;
                        sawShortage |= dusk.Cold && !dusk.Heated;
                        sawColdLoss |= dusk.ColdExposures > 0;
                    }
                    else
                    {
                        Require(burned == w.Burned && banked == w.BankedHeat, "supper alone uses fuel or banked heat");
                        foreach (var worker in w.Workers.Where(p => p.ColdUntil > w.Beat))
                            Require(!w.Events.Skip(eventCount).Any(e => (e.Kind == EventKind.ProjectWork ||
                                e.Kind == EventKind.WorkChoice || e.Kind == EventKind.Harvest) && e.Text.StartsWith(worker.Name)),
                                "cold exposure interrupts the resident's actual work");
                    }
                    burned = w.Burned;
                    banked = w.BankedHeat;
                    eventCount = w.Events.Count;
                });
                foreach (var day in world.Events.Where(e => e.Kind == EventKind.Harvest && e.Text.Contains("collects 1 Wood"))
                    .GroupBy(e => (e.Beat - 1) / 12))
                    Require(day.Count() <= 3, "daily forest yield stays finite as priorities change");
                hitReadiness |= world.Dusks[3].Ready;
            }
        Require(hitReadiness && sawColdLoss && sawBankedHeat && sawShortage && sawLift,
            $"accounting exercises readiness ({hitReadiness}), shortages ({sawShortage}), exposure ({sawColdLoss}), " +
            $"heat carryover ({sawBankedHeat}) and carriage ({sawLift})");
    }

    internal static void Replay()
    {
        var planned = Paired(VillageProject.Granary);
        var originalFrames = new List<string>();
        var replayedFrames = new List<string>();
        var first = planned.Play(RelationshipUse.Both, w => originalFrames.Add(Frame(w)));
        var restored = RoundTrip(planned);
        var second = restored.Play(RelationshipUse.Both, w => replayedFrames.Add(Frame(w)));
        Require(restored.Scenario == RegionScenario.Season && restored.ThroughBeat == 144 && restored.Emotion == null &&
            originalFrames.SequenceEqual(replayedFrames) && first.Events.SequenceEqual(second.Events) &&
            first.Dusks.SequenceEqual(second.Dusks) && second.Stable,
            "V4 replays the same settled physics and event evidence");
        var partial = RoundTrip(new RegionReplay(planned.Seed, planned.Orders.Take(1), scenario: RegionScenario.Season, throughBeat: 62));
        var paused = partial.Play();
        Require(!paused.Complete && paused.Beat == 62 && paused.ProjectWork == 2 && paused.InvestedWood == 4 &&
            paused.Events.SequenceEqual(first.Events.TakeWhile(e => e.Beat <= 62)), "V4 reproduces the settled prefix and in-progress work");
        Require(RoundTrip(new RegionReplay(int.MinValue, Array.Empty<RegionOrder>(), scenario: RegionScenario.Season, throughBeat: 0))
            .Play().Events.Count == 0, "a recording may stop before the first beat");

        var emotion = new RegionEmotion(EmotionWeights.Candidate);
        var original = new RegionReplay(4, planned.Orders, emotion, RegionScenario.Season).Play();
        var observed = original.EmotionChanges.First(e => e.Beat > 60);
        var feedback = new EmotionFeedback(observed.Beat, observed.SourceEvent, CareAppraisal.MoreConcern);
        var trial = new RegionReplay(4, planned.Orders, new RegionEmotion(emotion.Weights, new[] { feedback }), RegionScenario.Season);
        var appraised = RoundTrip(trial).Play();
        Require(appraised.EmotionChanges.Any(e => e.Appraisal == feedback.Appraisal && e.SourceEvent == feedback.SourceEvent) &&
            appraised.Events.SequenceEqual(trial.Play().Events), "season records retain optional appraisals beyond the old horizon");

        const string header = "Vale Wardens Region 4\n4\n";
        foreach (string data in new[] { header + "145 0 0\nprogrammatic\n", header + "10 1 0\nprogrammatic\n10 0 0\n",
            header + "10 1 0\nprogrammatic\n0 2 0\n", header + "62 2 0\nprogrammatic\n60 2 0\n60 2 1\n",
            header + "62 0 1\nprogrammatic\n", header + "62 0 0\nprogrammatic\nextra\n",
            "Vale Wardens Region 1\n4\n60 0 0\n", "Vale Wardens Region 1\n4\n0 2 0\n", "Vale Wardens Region 5\n4\n" })
        {
            try { RegionReplay.Read(new StringReader(data)).Play(); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("An invalid or misversioned replay settled.");
        }
    }

    private static string Frame(RegionVillage w) =>
        $"{w.Food}:{w.Wood}:{w.HeatReserve}:{w.ActiveProject}:{w.ProjectWork}:{w.Stamina}:{w.Passenger}:{Leg(w.Guardian)}|" +
        string.Join("|", w.Workers.Select(p =>
            $"{Leg(p.Travel)}:{p.Alive}:{p.Carried}:{p.Food}:{p.Wood}:{p.PackedMeal}:{p.Hunger}:{p.WoundedUntil}:" +
            $"{p.ColdUntil}:{p.Trust}:{p.Familiarity}"));

    private static RegionReplay RoundTrip(RegionReplay replay)
    {
        using var output = new StringWriter();
        replay.Write(output);
        Require(output.ToString().StartsWith("Vale Wardens Region 4"), "season format marker");
        return RegionReplay.Read(new StringReader(output.ToString()));
    }
}
