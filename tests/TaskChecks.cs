using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ValeWardens.Region;
using static Program;

internal static class TaskChecks
{
    private static RegionVillage Village(int seed = 4) => new RegionVillage(seed, RegionScenario.TaskSeason);

    private static void Post(RegionVillage world, OrderKind kind, int value = 0, int argument = 0)
    {
        Require(world.Queue(new RegionOrder(world.Beat, kind, value, argument), out string reason), reason ?? "order accepted");
        Step(world);
    }

    private static void Step(RegionVillage world)
    {
        Require(world.Advance(), "advance a real beat");
        Accounting(world);
    }

    private static void Until(RegionVillage world, int beat)
    {
        while (world.Beat < beat) Step(world);
    }

    private static void Accounting(RegionVillage world)
    {
        int food = world.Food + world.InvestedFood + world.Eaten + world.LostFood + world.SpoiledFood +
            world.Workers.Sum(w => w.Food + (w.PackedMeal ? 1 : 0));
        int wood = world.Wood + world.InvestedWood + world.Burned + world.LostWood + world.Workers.Sum(w => w.Wood);
        Require(food == RegionVillage.InitialFood + world.HarvestedFood &&
            wood == RegionVillage.InitialWood + world.HarvestedWood, "all stock, committed material and packs reconcile");
        foreach (var task in world.Tasks)
        {
            var owners = world.Workers.Where(w => w.ClaimedTaskId == task.Id).ToArray();
            int cargo = world.Workers.Where(w => w.CargoTaskId == task.Id).Sum(w => w.CargoUnits);
            Require(owners.Length <= task.Capacity && (task.State != TaskState.Cancelled && task.State != TaskState.Done ||
                owners.Length == 0), "task capacity is bounded and terminal tasks have no owners");
            Require(task.InTransit == cargo && task.Progress >= 0 &&
                task.Progress + cargo + owners.Sum(w => w.ReservedUnits) <= task.Target,
                "reservation, pack and progress counts are bounded");
            Require(task.State != TaskState.Done || task.Progress == task.Target, "done requires the full physical target");
            Require(task.State != TaskState.Blocked || !string.IsNullOrWhiteSpace(task.Reason), "a blocked task has an explanation");
        }
        Require(world.Workers.All(w => w.Load <= RegionVillage.Capacity && w.ReservedUnits >= 0 &&
            w.Fatigue >= 0 && w.Fatigue <= RegionVillage.ResidentFatigueLimit &&
            (w.ClaimedTaskId.HasValue || w.ReservedUnits == 0) && (w.CargoTaskId.HasValue == (w.CargoUnits > 0))),
            "resident capacity and task provenance reconcile");
    }

    internal static void Production()
    {
        var world = Village();
        Post(world, OrderKind.Produce);
        var task = world.Tasks.Single();
        Require(task.State == TaskState.Claimed && task.Progress == 0 && world.Food == 2 &&
            world.Workers.Select(w => w.ClaimedTaskId ?? 0).SequenceEqual(new[] { 1, 1, 0 }) &&
            world.Workers.Select(w => w.ReservedUnits).SequenceEqual(new[] { 2, 2, 0 }),
            "deterministic resident order fills both slots before a third worker can claim");
        int events = world.Events.Count;
        Require(!world.Queue(new RegionOrder(world.Beat, OrderKind.Produce, 0)) && world.Events.Count == events,
            "duplicate supplies are denied without advancing the world");
        Until(world, 3);
        Require(task.State == TaskState.Claimed && task.Progress == 0 && task.InTransit == 0, "travel and arrival cannot harvest");
        Step(world);
        Require(task.State == TaskState.InProgress && task.Progress == 0 && task.InTransit == 1, "harvest enters the pack only");
        Step(world);
        var wound = world.Events.Single(e => e.Kind == EventKind.Injury);
        var release = world.Events.Single(e => e.Kind == EventKind.TaskReleased);
        Require(release.Evidence == wound.Id && world.Workers[1].ClaimedTaskId == null &&
            world.Workers[1].CargoTaskId == task.Id && world.Workers[1].ReservedUnits == 0,
            "real injury releases unharvested capacity and keeps physical cargo");
        Until(world, 12);
        Require(world.Events.Any(e => e.Kind == EventKind.Rescue && e.Text.Contains("Fen")) && task.Progress == 3,
            "rescued cargo credits the task once when it arrives");
        Until(world, 23);
        Require(task.State == TaskState.Done && task.InTransit == 0 && task.Progress == 4 &&
            world.Events.Count(e => e.Kind == EventKind.TaskClaimed) >= 3, "released work is reclaimed and completed");
        var receipts = world.Events.Where(e => e.Kind == EventKind.TaskProgress && e.Text.Contains("at the store")).ToArray();
        Require(receipts.Length == 3 && receipts.Select(e => e.Evidence).Distinct().Count() == receipts.Length &&
            receipts.All(e => world.Events[e.Evidence - 1].Kind == EventKind.Deliver),
            "only distinct deliveries can produce task credit");

        var withoutLift = new RegionVillage(4, new DeclinesVisits(), scenario: RegionScenario.TaskSeason);
        Post(withoutLift, OrderKind.Produce);
        Until(withoutLift, 12);
        var eaten = withoutLift.Events.Single(e => e.Text.Contains("Fen eats 1 gathered food"));
        Require(withoutLift.Events.Any(e => e.Kind == EventKind.TaskProgress && e.Evidence == eaten.Id &&
            e.Text.Contains("loses 1")) && withoutLift.Tasks[0].Progress == 2 &&
            withoutLift.Workers[1].CargoTaskId == null, "a tagged unit eaten on the road frees quota without crediting a delivery");
    }

    internal static void CancellationAndSafety()
    {
        var cancelled = Village();
        Post(cancelled, OrderKind.Produce);
        Until(cancelled, 4);
        Post(cancelled, OrderKind.Cancel, 1);
        var first = cancelled.Tasks.Single();
        Require(first.State == TaskState.Cancelled && first.Progress == 0 && first.InTransit == 1 &&
            cancelled.Workers.All(w => w.ClaimedTaskId == null), "cancel releases both slots and preserves physical cargo");
        Post(cancelled, OrderKind.Produce);
        Until(cancelled, 35);
        Require(first.InTransit == 0 && first.Progress == 0 && cancelled.Tasks[1].Progress > 0 &&
            cancelled.Events.Any(e => e.Kind == EventKind.Deliver && e.Text.StartsWith("Mara delivers 1 food")),
            "old cargo goes to the pantry without crediting the cancelled or replacement task");

        var safety = Village();
        Post(safety, OrderKind.Produce, (int)Material.Wood);
        Require(safety.Workers.Where(w => w.ClaimedTaskId == 1).Select(w => w.Name).SequenceEqual(new[] { "Fen", "Ivo" }),
            "Mara chooses essential food and the other two reserve wood");
        Post(safety, OrderKind.ForestPause, 1);
        Require(safety.Tasks[0].State == TaskState.Blocked && safety.Tasks[0].Reason.Contains("paused") &&
            safety.Workers[1].Travel.Destination == Place.Forest && safety.Workers[1].ClaimedTaskId == null,
            "pause releases reservations without teleporting residents in transit");
        Until(safety, 11);
        Require(safety.Events.All(e => e.Kind != EventKind.Harvest || !e.Text.Contains("Forest")) &&
            safety.Events.Any(e => e.Kind == EventKind.Arrive && e.Text == "Fen arrives at Village."),
            "forest restriction applies to routine work and outstanding trips until safe return");
        Post(safety, OrderKind.ForestPause);
        Until(safety, 25);
        Require(safety.Events.Any(e => e.Beat > 12 && e.Kind == EventKind.TaskClaimed && e.Text.Contains("(Wood, ")),
            "resuming allows a fresh autonomous claim");
    }

    internal static void ConstructionAndResearch()
    {
        var world = Village();
        Post(world, OrderKind.Research);
        Require(world.Tasks[0].State == TaskState.Blocked && world.Tasks[0].Reason.Contains("completed Granary"),
            "research observes its actual dependency");
        Post(world, OrderKind.Build, (int)VillageProject.Hearth);
        Post(world, OrderKind.Build, (int)VillageProject.Granary);
        Post(world, OrderKind.Rank, 3, (int)TaskRank.High);
        Require(world.InvestedFood == 0 && world.InvestedWood == 0 && !world.GranaryBuilt, "posting does not spend or build");
        Until(world, 60);
        Require(world.InvestedWood == 0, "insufficient eligible windows or materials cannot debit the queue");
        Step(world);
        var granary = world.Tasks[2];
        Require(granary.State == TaskState.InProgress && granary.Progress == 1 && granary.Capacity == 1 &&
            world.ActiveProject == VillageProject.Granary && world.InvestedFood == 2 && world.InvestedWood == 4 &&
            world.Workers.Single(w => w.ClaimedTaskId == granary.Id).Name == "Ivo" && world.Tasks[1].Reason.Contains("slot"),
            "higher-ranked work wins, only skilled Ivo claims, and the first shift spends once");
        world.Workers[2].WoundedUntil = 66;
        Step(world);
        Require(granary.State == TaskState.Blocked && granary.Progress == 1 && granary.Reason.Contains("injury") &&
            world.Workers[2].ClaimedTaskId == null && world.InvestedWood == 4, "ineligibility releases a paid project with work intact");
        Post(world, OrderKind.Cancel, granary.Id);
        Require(granary.State == TaskState.Cancelled && world.ActiveProject == null && world.InvestedWood == 4 &&
            world.Tasks[0].Reason.Contains("completed Granary"), "cancellation clears the slot without refunding sunk cost or unlocking research");
        Post(world, OrderKind.Build, (int)VillageProject.Granary);
        Require(world.Tasks[3].Id != granary.Id && !world.Tasks[3].MaterialsCommitted, "a fresh project has its own unpaid record");

        var finish = Village();
        Post(finish, OrderKind.Research);
        Post(finish, OrderKind.Build, (int)VillageProject.Granary);
        Until(finish, 72);
        Post(finish, OrderKind.Priority, (int)Priority.Food);
        Until(finish, 96);
        Post(finish, OrderKind.Priority, (int)Priority.Balanced);
        Until(finish, 120);
        Require(finish.GranaryBuilt && finish.PreservationLearned && finish.FoodStorage == 12 &&
            finish.InvestedFood == 2 && finish.InvestedWood == 5, "actual build and research shifts grant their benefits and charge exactly once");
        var built = finish.Events.Single(e => e.Kind == EventKind.ProjectFinished);
        Require(finish.Events.Count(e => e.Kind == EventKind.ProjectWork) == 4 &&
            finish.Events.Where(e => e.Kind == EventKind.ProjectWork).GroupBy(e => (e.Beat - 1) / 12).All(d => d.Count() <= 2) &&
            finish.Events.Where(e => e.Kind == EventKind.TaskClaimed && e.Text.Contains("Preservation")).All(e => e.Id > built.Id),
            "dependency order and construction shifts have physical event receipts");
        Require(!finish.Queue(new RegionOrder(finish.Beat, OrderKind.Research, 0)), "completed research cannot be purchased again");

        var tie = Village();
        Post(tie, OrderKind.Build, (int)VillageProject.Hearth);
        Post(tie, OrderKind.Build, (int)VillageProject.Granary);
        Until(tie, 61);
        Require(tie.ActiveProject == VillageProject.Hearth, "equal work ranks and role preferences use posting order");
    }

    private sealed class DeclinesVisits : IRegionGuardianPolicy
    {
        internal bool SawRequest;

        public GuardianAction Choose(GuardianObservation observation)
        {
            if (observation.Location == Place.Den) return new GuardianAction(ActionKind.Travel);
            SawRequest |= observation.Request == Place.Forest;
            return new GuardianAction(ActionKind.Rest);
        }
    }

    internal static void CareAndAutonomy()
    {
        var policy = new DeclinesVisits();
        var world = new RegionVillage(4, policy, scenario: RegionScenario.TaskSeason);
        Post(world, OrderKind.Care);
        Require(world.Tasks.Single().State == TaskState.Blocked, "care is not a synthetic completion with no patient");
        Post(world, OrderKind.RequestVisit, (int)Place.Forest);
        Until(world, 4);
        Require(policy.SawRequest && world.Guardian.Location == Place.Village && world.Tasks.Count == 1 &&
            world.Events.Any(e => e.Kind == EventKind.Order && e.Text.Contains("request for Graywing")),
            "Graywing can read and decline a separate request");

        var care = Village();
        care.Workers[0].Hunger = 2;
        care.Workers[1].ColdUntil = 5;
        Post(care, OrderKind.Care);
        Require(care.Tasks[0].State == TaskState.Done && care.Workers[1].ColdUntil == 2 &&
            care.Events.Any(e => e.Kind == EventKind.TaskProgress && e.Text.StartsWith("Ivo tends Fen")) &&
            care.Workers[2].Travel.Location == Place.Village && care.Workers[0].Travel.Location == null,
            "a capable local resident uses their action to shorten real cold recovery, after the hungry worker declines");
        Step(care);
        Require(care.Workers[1].Travel.Destination.HasValue, "the beneficiary can work before their original recovery beat");

        var away = Village();
        away.Workers[1].Travel.Site = Place.Forest;
        away.Workers[1].WoundedUntil = 7;
        Post(away, OrderKind.Care);
        Require(away.Tasks[0].State == TaskState.Blocked && away.Workers[1].WoundedUntil == 7,
            "a resident in another region cannot receive village care");

        var rest = Village();
        rest.Workers[0].Fatigue = RegionVillage.ResidentFatigueLimit;
        rest.Workers[1].ColdUntil = 5;
        Post(rest, OrderKind.Care);
        Require(rest.Events.Any(e => e.Kind == EventKind.Recovery && e.Text.StartsWith("Mara rests")) &&
            rest.Events.All(e => e.Kind != EventKind.TaskClaimed || !e.Text.StartsWith("Mara")) &&
            rest.Workers[0].Fatigue < RegionVillage.ResidentFatigueLimit, "actual rest takes priority over taking work");
    }

    internal static void Replay()
    {
        var orders = new[]
        {
            new RegionOrder(0, OrderKind.Produce, 0),
            new RegionOrder(2, OrderKind.Role, 0, (int)WorkRole.Food),
            new RegionOrder(3, OrderKind.Rank, 1, (int)TaskRank.High),
            new RegionOrder(14, OrderKind.Research, 0)
        };
        var model = new RegionEmotion(EmotionWeights.Candidate);
        var baseReplay = new RegionReplay(4, orders, model, RegionScenario.TaskSeason, 25);
        var witnessed = baseReplay.Play().EmotionChanges.First();
        var feedback = new EmotionFeedback(witnessed.Beat, witnessed.SourceEvent, CareAppraisal.MoreConcern);
        var recording = new RegionReplay(4, orders, new RegionEmotion(model.Weights, new[] { feedback }), RegionScenario.TaskSeason, 25);
        using var output = new StringWriter();
        recording.Write(output);
        Require(output.ToString().StartsWith("Vale Wardens Region 5"), "new task season is versioned");
        var restored = RegionReplay.Read(new StringReader(output.ToString()));
        var original = recording.Play();
        var copy = restored.Play(RelationshipUse.Both, Accounting);
        Require(copy.Beat == 25 && copy.Scenario == RegionScenario.TaskSeason && copy.Events.SequenceEqual(original.Events) &&
            copy.EmotionChanges.SequenceEqual(original.EmotionChanges) && copy.Tasks[0].Rank == TaskRank.High &&
            copy.Tasks[0].State == TaskState.Done && copy.Workers[0].Role == WorkRole.Food,
            "V5 replays task events, command arguments and separate emotion feedback exactly");
        Require(!new RegionReplay(5, orders, scenario: RegionScenario.TaskSeason, throughBeat: 25).Play()
            .Events.Where(e => e.Kind == EventKind.Dawn).Select(e => e.Text).SequenceEqual(
                copy.Events.Where(e => e.Kind == EventKind.Dawn).Select(e => e.Text)),
            "a different seed can change actual weather");
        using var legacy = new StringReader("Vale Wardens Region 4\n4\n60 0 0\nprogrammatic\n");
        var baseline = RegionReplay.Read(legacy).Play();
        Require(!baseline.UsesTasks && baseline.Beat == 60 && baseline.Food == 5 && baseline.Wood == 4 &&
            baseline.Tasks.Count == 0, "a historical V4 recording runs under the archived season rules");
    }

    internal static void PendingAndRole()
    {
        var pending = Village();
        pending.Workers[0].Travel.Site = Place.Farm;
        pending.Workers[0].Travel.Destination = Place.Village;
        pending.Workers[0].Travel.ArrivalBeat = 1;
        pending.Workers[1].ColdUntil = 6;
        pending.Workers[2].WoundedUntil = 3;
        Post(pending, OrderKind.Care);
        Require(pending.Tasks[0].State == TaskState.Pending && pending.Tasks[0].Reason == null &&
            pending.Events.All(e => e.Kind != EventKind.TaskClaimed), "arrival creates an eligible worker without granting a second action");
        Step(pending);
        Require(pending.Tasks[0].State == TaskState.Done && pending.Events.Any(e => e.Text.StartsWith("Mara tends Fen")),
            "the pending task is claimed on a later eligible beat");

        var baseline = Village();
        var directed = Village();
        Until(baseline, 61);
        Until(directed, 60);
        Post(directed, OrderKind.Role, 0, (int)WorkRole.Fuel);
        Require(baseline.Workers[0].Travel.Destination == Place.Farm && directed.Workers[0].Travel.Destination == Place.Forest &&
            directed.Workers[0].Job == Material.Wood && directed.Workers[0].ClaimedTaskId == null,
            "a role direction influences the next eligible routine choice without creating a personal assignment");
        var scarce = Village();
        Post(scarce, OrderKind.Role, 0, (int)WorkRole.Fuel);
        Require(scarce.Workers[0].Travel.Destination == Place.Farm,
            "immediate village food needs can override a role preference");
    }

    internal static int Survey()
    {
        Console.WriteLine("seed,playbook,ready,built,research,production,care,goal,food,heat,missed,cold,injuries,warm,rescues,assists,shields");
        foreach (int seed in Enumerable.Range(0, 12).Concat(Enumerable.Range(100, 6)))
            foreach (string script in new[] { "NoOrders", "Hearth", "GranaryResearch", "HearthSupply", "HearthSupplySafety" })
            {
                var world = Village(seed);
                if (script != "NoOrders")
                    Post(world, OrderKind.Build, script == "GranaryResearch" ? (int)VillageProject.Granary : (int)VillageProject.Hearth);
                if (script == "GranaryResearch") Post(world, OrderKind.Research);
                bool supply = script == "HearthSupply" || script == "HearthSupplySafety";
                bool safety = script == "HearthSupplySafety";
                if (safety) Post(world, OrderKind.Care);
                int observedInjuries = 0;
                while (!world.Complete)
                {
                    int hour = world.Beat % RegionVillage.BeatsPerDay;
                    int day = world.Beat / RegionVillage.BeatsPerDay + 1;
                    if (safety && hour == 0 && world.ForestPaused) Post(world, OrderKind.ForestPause);
                    else if (safety && hour > 1 && world.Injuries > observedInjuries && !world.ForestPaused)
                    {
                        observedInjuries = world.Injuries;
                        Post(world, OrderKind.ForestPause, 1);
                    }
                    else if (supply && (day == 2 || day == 7) && hour == 1)
                    {
                        var material = world.Food < 4 ? Material.Food : Material.Wood;
                        var kind = material == Material.Food ? VillageTaskKind.Food : VillageTaskKind.Wood;
                        if (world.Tasks.Any(t => t.Kind == kind && !t.Closed)) Step(world);
                        else Post(world, OrderKind.Produce, (int)material);
                    }
                    else if (script != "NoOrders" && world.Beat == 72) Post(world, OrderKind.Priority, (int)Priority.Food);
                    else if (script != "NoOrders" && world.Beat == 96) Post(world, OrderKind.Priority, (int)Priority.Balanced);
                    else Step(world);
                }
                int Count(EventKind kind) => world.Events.Count(e => e.Kind == kind);
                int batches = world.Tasks.Count(t => t.IsProduction && t.State == TaskState.Done);
                int care = world.Tasks.Count(t => t.Kind == VillageTaskKind.Care && t.State == TaskState.Done);
                Console.WriteLine($"{seed},{script},{Flag(world.Dusks[3].Ready)},{Flag(world.HearthBuilt || world.GranaryBuilt)}," +
                    $"{Flag(world.PreservationLearned)},{batches},{care},{Flag(world.Stable)},{world.Food},{world.HeatReserve}," +
                    $"{world.UnfedMeals},{world.ColdExposures},{world.Injuries},{world.FinalWarmEvenings}," +
                    $"{Count(EventKind.Rescue)},{Count(EventKind.Assist)},{Count(EventKind.Shield)}");
            }
        return 0;
    }

    private static int Flag(bool value) => value ? 1 : 0;
}
