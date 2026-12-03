using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ValeWardens.Region;
using static Program;

internal static class RegionChecks
{
    internal static int Survey()
    {
        Console.WriteLine("seed,priority,mode,stable,survivors,food,wood,missed,injuries,rescues,assists,follows,screens,shields");
        foreach (int seed in Enumerable.Range(0, 24).Concat(Enumerable.Range(100, 12)))
            foreach (var priority in new[] { Priority.Balanced, Priority.Food, Priority.Fuel })
                foreach (var mode in new[] { RelationshipUse.Neither, RelationshipUse.Residents, RelationshipUse.Graywing, RelationshipUse.Both })
                {
                    var world = Plan(seed, priority).Play(mode);
                    int Count(EventKind kind) => world.Events.Count(e => e.Kind == kind);
                    Console.WriteLine($"{seed},{priority},{mode},{(world.Stable ? 1 : 0)},{world.Survivors},{world.Food}," +
                        $"{world.Wood},{world.UnfedMeals},{world.Injuries},{Count(EventKind.Rescue)}," +
                        $"{Count(EventKind.Assist)},{Count(EventKind.Follow)},{Count(EventKind.Screen)},{Count(EventKind.Shield)}");
                }
        return 0;
    }

    internal static int Trace()
    {
        foreach (var mode in new[] { RelationshipUse.Both, RelationshipUse.Residents, RelationshipUse.Graywing, RelationshipUse.Neither })
        {
            var world = Plan(4, Priority.Balanced).Play(mode);
            Console.WriteLine($"=== seed 4 Balanced {mode}");
            foreach (var e in world.Events)
                Console.WriteLine($"#{e.Id} {e.Beat} {e.Kind} [#{e.Evidence}] {e.Text}");
        }
        return 0;
    }

    private static RegionReplay Plan(int seed, Priority priority) =>
        new RegionReplay(seed, new[] { new RegionOrder(0, OrderKind.Priority, (int)priority) });

    private sealed class Witness : IRegionGuardianPolicy
    {
        private readonly RegionGuardianRules rules = new RegionGuardianRules();
        internal RegionVillage World;

        public GuardianAction Choose(GuardianObservation view)
        {
            Require(World.Guardian.Location == view.Location, "card belongs to guardian's settled location");
            var local = World.Workers.Select((worker, i) => (worker, i)).Where(x => x.worker.Alive &&
                !x.worker.Carried && x.worker.Travel.Location == view.Location).Select(x => x.i);
            Require(local.SequenceEqual(view.Nearby.Select(w => w.Index)), "only the local workers are in the private card");
            Require(view.Location == Place.Village || (!view.SeesShortage && !view.Request.HasValue),
                "the public notice and store are available in the village only");
            return rules.Choose(view);
        }
    }

    internal static void Travel()
    {
        var witness = new Witness();
        var world = new RegionVillage(4, witness);
        witness.World = world;
        Require(world.Queue(new RegionOrder(0, OrderKind.RequestVisit, (int)Place.Farm)), "queue local notice");
        Require(world.Guardian.Location == Place.Den && world.Events.Count == 0, "queue does not settle or move");
        world.Advance();
        var mara = world.Workers[0];
        Require(mara.Travel.Location == null && mara.Travel.ArrivalBeat == 3 &&
            world.Guardian.Destination == Place.Village && world.Guardian.Location == null, "departures create bounded legs");
        world.Advance();
        Require(mara.Travel.Location == null && world.HarvestedFood == 0, "in transit neither seeing a place nor working");
        world.Advance();
        Require(mara.Travel.Location == Place.Farm && world.Guardian.Location == Place.Village &&
            world.HarvestedFood == 0, "arrival is a separate beat");
        world.Advance();
        Require(mara.Food == 1 && world.Guardian.Destination == Place.Farm && world.Guardian.ArrivalBeat == 6,
            "the actual work and locally read request occur only after arriving");
        var request = world.Events.Single(e => e.Kind == EventKind.Order);
        Require(world.Events.Any(e => e.Beat == 4 && e.Kind == EventKind.Depart && e.Evidence == request.Id),
            "request is linked to a real paid journey");
        while (world.Advance()) { }
    }

    private sealed class RemoteLift : IRegionGuardianPolicy
    {
        public GuardianAction Choose(GuardianObservation view) => new GuardianAction(ActionKind.Lift, person: 1);
    }

    internal static void Validation()
    {
        var world = new RegionVillage(4, new RemoteLift());
        Require(!world.Queue(new RegionOrder(1, OrderKind.Priority, 0)), "future revision denied");
        Require(!world.Queue(new RegionOrder(0, OrderKind.RequestVisit, (int)Place.Village)), "village is the posting site");
        Require(!world.Queue(new RegionOrder(0, (OrderKind)100, 0)), "unknown order");
        var request = new RegionOrder(0, OrderKind.RequestVisit, (int)Place.Forest);
        Require(world.Queue(request) && !world.Queue(request), "one pending order");
        world.Advance();
        Require(!world.Queue(new RegionOrder(1, OrderKind.RequestVisit, (int)Place.Den)), "one request per day");
        Require(world.Passenger == -1 && world.Guardian.Location == Place.Den &&
            !world.Workers[1].Carried && world.Events.Any(e => e.Text.Contains("unavailable")), "no remote pickup");
        while (world.Beat < RegionVillage.BeatsPerDay) world.Advance();
        Require(world.Queue(new RegionOrder(world.Beat, OrderKind.RequestVisit, (int)Place.Den)), "next day renews the request");
        while (world.Advance()) { }
        Require(!world.Queue(new RegionOrder(world.Beat, OrderKind.Priority, 0)), "finished state closed");
    }

    internal static void Accounting()
    {
        int realPacks = 0, loadedLegs = 0;
        foreach (int seed in new[] { 0, 4, 102 })
            foreach (var priority in new[] { Priority.Balanced, Priority.Fuel })
                Plan(seed, priority).Play(RelationshipUse.Both, w =>
                {
                    int cargoFood = w.Workers.Sum(p => p.Food + (p.PackedMeal ? 1 : 0));
                    Require(w.Food + w.Eaten + w.LostFood + cargoFood == RegionVillage.InitialFood + w.HarvestedFood,
                        "food conserved through packing, harvest, transfer and eating");
                    Require(w.Wood + w.Burned + w.LostWood + w.Workers.Sum(p => p.Wood) ==
                        RegionVillage.InitialWood + w.HarvestedWood, "wood conserved through work and heating");
                    Require(w.Workers.All(p => p.Load <= RegionVillage.Capacity && p.Food >= 0 && p.Wood >= 0) &&
                        w.Stamina >= 0 && w.Stamina <= RegionVillage.MaxStamina, "capacity and stamina bounds");
                    Require(w.Workers.Count(p => p.Carried) == (w.Passenger < 0 ? 0 : 1), "one passenger");
                    realPacks += w.Workers.Count(p => p.PackedMeal);
                    if (w.Passenger >= 0 && w.Guardian.Destination.HasValue)
                    {
                        var travel = w.Workers[w.Passenger].Travel;
                        Require(travel.Location == null && travel.Destination == w.Guardian.Destination &&
                            travel.ArrivalBeat == w.Guardian.ArrivalBeat, "passenger shares actual guardian journey");
                        loadedLegs++;
                    }
                    Require(w.Events.All(e => e.Evidence >= 0 && e.Evidence < e.Id), "evidence refers to older actual events");
                });
        Require(realPacks > 0 && loadedLegs > 0, "nontrivial resource movements occurred");
    }

    internal static void Economy()
    {
        var food = Plan(4, Priority.Food).Play();
        var fuel = Plan(4, Priority.Fuel).Play();
        Require(food.Complete && fuel.Complete && food.Food > fuel.Food && fuel.Wood > food.Wood, "priority shifts material outcome");
        Require(food.Events.Any(e => e.Kind == EventKind.WorkChoice && e.Text.Contains("priority Food")) &&
            fuel.Events.Any(e => e.Kind == EventKind.WorkChoice && e.Text.Contains("priority Fuel")), "local choice cites order");
        var crisis = Plan(103, Priority.Fuel).Play();
        Require(!crisis.Stable && crisis.Food == 2 && crisis.UnfedMeals == 1 && crisis.Injuries > 0 &&
            crisis.Events.Any(e => e.Kind == EventKind.Dinner && e.Text.Contains("misses supper")), "actual shortages settle");
    }

    internal static void Starvation()
    {
        var world = new RegionVillage(103);
        world.Queue(new RegionOrder(0, OrderKind.Priority, (int)Priority.Fuel));
        while (world.Beat < 23) world.Advance();
        // Isolate the threshold using the same upcoming missed meal as the ordinary seed-103 crisis.
        world.Workers[1].Hunger = 2;
        world.Advance();
        Require(world.Survivors == 2 && !world.Workers[1].Alive && world.Workers[1].Load == 0 &&
            world.Events.Any(e => e.Kind == EventKind.Death && e.Text.StartsWith("Fen")), "third missed meal has a terminal consequence");
        while (world.Advance()) { }
        Require(!world.Stable && world.Events.All(e => e.Beat <= 24 || e.Kind != EventKind.WorkChoice ||
            !e.Text.StartsWith("Fen")), "the worker cannot observe or take further work");
        Require(world.Wood + world.Burned + world.LostWood + world.Workers.Sum(p => p.Wood) ==
            RegionVillage.InitialWood + world.HarvestedWood, "lost pack is reflected in the ledger");
    }

    private static string Fingerprint(RegionVillage w) => $"{w.Beat}|{w.Food}|{w.Wood}|{w.Stamina}|{w.Passenger}|" +
        $"{w.Guardian.Location}:{w.Guardian.Destination}:{w.Guardian.ArrivalBeat}|" +
        string.Join("|", w.Workers.Select(p => $"{p.Alive}:{p.Travel.Location}:{p.Travel.Destination}:{p.Travel.ArrivalBeat}:" +
            $"{p.Load}:{p.Hunger}:{p.Trust}:{p.Familiarity}:{p.WoundedUntil}:{p.ColdUntil}")) + "|" +
        string.Join("|", w.Events.Select(e => $"{e.Id}:{e.Beat}:{e.Kind}:{e.Evidence}:{e.Text}"));

    private static List<string> Frames(RelationshipUse use, out RegionVillage world)
    {
        var frames = new List<string>();
        world = Plan(4, Priority.Balanced).Play(use, w => frames.Add(Fingerprint(w)));
        return frames;
    }

    internal static void ResidentEffect()
    {
        var bothFrames = Frames(RelationshipUse.Both, out var both);
        var withoutFrames = Frames(RelationshipUse.Graywing, out var without);
        Require(bothFrames.Take(12).SequenceEqual(withoutFrames.Take(12)), "same prefix including actual rescue before beat 13");
        var assist = both.Events.Single(e => e.Kind == EventKind.Assist && e.Beat == 13);
        Require(both.Events[assist.Evidence - 1].Kind == EventKind.Rescue &&
            !without.Events.Any(e => e.Kind == EventKind.Assist) &&
            without.Events.Any(e => e.Kind == EventKind.Rescue && e.Beat == 12), "same evidence, only the reader reciprocates");
        Require(bothFrames[12] != withoutFrames[12] && both.Workers[1].Familiarity > without.Workers[1].Familiarity,
            "the physical aid becomes individually witnessed evidence");
    }

    internal static void GuardianEffect()
    {
        var bothFrames = Frames(RelationshipUse.Both, out var both);
        var withoutFrames = Frames(RelationshipUse.Residents, out var without);
        Require(bothFrames.Take(13).SequenceEqual(withoutFrames.Take(13)), "same world and reciprocal assist before guardian choice");
        var follow = both.Events.Single(e => e.Kind == EventKind.Follow && e.Beat == 14);
        Require(both.Events.Any(e => e.Beat == 14 && e.Kind == EventKind.Depart && e.Evidence == follow.Id) &&
            !without.Events.Any(e => e.Beat == 14 && e.Kind == EventKind.Depart && e.Text.StartsWith("Graywing")),
            "reading the relationship causes a real journey the other guardian does not make");
        Require(without.Events.Any(e => e.Kind == EventKind.Injury && e.Beat == 54 && e.Text.StartsWith("Fen")) &&
            both.Events.Any(e => e.Kind == EventKind.Harvest && e.Beat == 54 && e.Text.StartsWith("Fen")),
            "Fen encounters the same timed hazard on the paired trajectories");
        var chain = new List<EventKind>();
        var next = both.Events.Single(e => e.Kind == EventKind.Shield);
        while (true)
        {
            chain.Add(next.Kind);
            if (next.Evidence == 0) break;
            next = both.Events[next.Evidence - 1];
        }
        Require(chain.SequenceEqual(new[] { EventKind.Shield, EventKind.Screen, EventKind.Assist, EventKind.Rescue,
            EventKind.Lift, EventKind.Injury, EventKind.Harvest, EventKind.WorkChoice }), "complete chain from observed scarcity");
        Require(both.Stable && !without.Stable && both.Food == 6 && without.Food == 2 &&
            both.Injuries == without.Injuries - 1, "settled safety and material cost differ");
    }

    internal static void Replay()
    {
        var plan = new RegionReplay(-102, new[] { new RegionOrder(0, OrderKind.Priority, (int)Priority.Fuel),
            new RegionOrder(4, OrderKind.RequestVisit, (int)Place.Farm), new RegionOrder(24, OrderKind.Priority, (int)Priority.Food) });
        using var writer = new StringWriter();
        plan.Write(writer);
        var restored = RegionReplay.Read(new StringReader(writer.ToString()));
        Require(Fingerprint(plan.Play()) == Fingerprint(restored.Play()), "replay reconstructs all events and material state");
        Require(Fingerprint(Plan(4, Priority.Balanced).Play()) != Fingerprint(Plan(5, Priority.Balanced).Play()),
            "different seeds settle different trajectories");
        foreach (string data in new[] { "Vale Wardens Flood Watch 3\n", "Vale Wardens Region 1\n4\n0 1 2\n0 0 0\n",
            "Vale Wardens Region 1\n4\n0 1 2\n1 1 2\n", "Vale Wardens Region 1\n4\n1 99 0\n" })
        {
            try
            {
                RegionReplay.Read(new StringReader(data)).Play();
                throw new InvalidOperationException("Invalid region record accepted.");
            }
            catch (InvalidDataException) { }
        }
    }
}
