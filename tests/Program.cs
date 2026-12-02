using System;
using System.Collections.Generic;
using System.Linq;
using ValeWardens;

internal static class Program
{
    private static int passed;

    private static int Main(string[] args)
    {
        if (args.Contains("--trace"))
        {
            foreach (var (seed, ring, brace, west) in new[]
                { (4, -1, -1, false), (4, 3, -1, false), (4, -1, 9, false),
                    (4, -1, 0, false), (4, 9, -1, true), (1, -1, -1, false) })
            {
                var world = Run(seed, ring, brace, west ? new Cell(1, 1) : VillageWorld.Landing);
                Console.WriteLine($"=== {seed} ring {ring} brace {brace} west {west}: {world.Ending}");
                foreach (var entry in world.Events)
                    Console.WriteLine($"{entry.Tick,2} {entry.Location} {entry.Text}");
            }
            return 0;
        }

        try
        {
            Test("illegal and stale requests don't settle; accepted requests settle once", ValidateOrders);
            Test("a physical diversion changes the bridge and expires", Diversion);
            Test("villagers work and evacuate independently", Villagers);
            Test("guardian policy cannot rescue an unobserved resident", PrivateGuardian);
            Test("a bell changes the next physical movement", Bell);
            Test("pause, stepping and speed control world time", Clock);
            Test("seed and command schedule reproduce the full scene and receipts", Determinism);
            Test("same village supports victory, partial evacuation and failure", Endings);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        Console.WriteLine($"{passed} simulation checks passed.");
        return 0;
    }

    private static void Test(string name, Action check)
    {
        check();
        Console.WriteLine($"PASS {name}");
        passed++;
    }

    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }

    private static VillageWorld Run(int seed, int ring = -1, int brace = -1, Cell? aim = null,
        List<string> frames = null)
    {
        var world = new VillageWorld(seed);
        while (world.Ending == Ending.InProgress)
        {
            if (world.Tick == ring)
                Require(world.Request(1, world.Tick, Intervention.Ring, aim ?? VillageWorld.Landing) ==
                    OrderResult.Queued, "ring queued");
            if (world.Tick == brace)
                Require(world.Request(2, world.Tick, Intervention.Brace, VillageWorld.Sluice) == OrderResult.Queued, "brace queued");
            world.Advance();
            frames?.Add($"{world.Guardian}:{world.Carrying}:{world.Stage}:{Fingerprint(world)}");
        }
        return world;
    }

    private static void ValidateOrders()
    {
        var world = new VillageWorld(4);
        Require(world.Request(1, 0, Intervention.Ring, new Cell(-1, 3)) == OrderResult.Illegal, "off-map order");
        Require(world.Request(1, 0, Intervention.Brace, VillageWorld.Mill) == OrderResult.Illegal, "wrong object");
        Require(world.Request(1, 0, (Intervention)999, VillageWorld.Sluice) == OrderResult.Illegal, "unknown order");
        Require(world.Request(1, 9, Intervention.Brace, VillageWorld.Sluice) == OrderResult.Stale, "future revision");
        Require(world.Request(1, 0, Intervention.Brace, VillageWorld.Sluice) == OrderResult.Queued, "accepted order");
        Require(world.Request(1, 0, Intervention.Brace, VillageWorld.Sluice) == OrderResult.Duplicate, "retry in flight");
        Require(world.Request(1, 0, Intervention.Ring, VillageWorld.Landing) == OrderResult.Conflict, "ID changed");
        Require(world.Request(2, 0, Intervention.Ring, VillageWorld.Landing) == OrderResult.Busy, "one order per tick");
        Require(!world.BraceSpent && world.Tick == 0, "orders settle with the next tick only");
        world.Advance();
        Require(world.Request(1, 0, Intervention.Brace, VillageWorld.Sluice) == OrderResult.Duplicate, "late retry");
        Require(world.Request(3, 1, Intervention.Brace, VillageWorld.Sluice) == OrderResult.Spent, "separate repeat");
        world.Advance();
        Require(world.Events.Count(e => e.Text.Contains("lifts the oak board")) == 1, "exactly one physical settlement");
    }

    private static void Diversion()
    {
        var held = new VillageWorld(4);
        var plain = new VillageWorld(4);
        for (int i = 0; i < 4; i++) { held.Advance(); plain.Advance(); }
        held.Request(1, held.Tick, Intervention.Brace, VillageWorld.Sluice);
        for (int i = 0; i < 7; i++) { held.Advance(); plain.Advance(); }
        Require(held.Source == plain.Source && held.Diverted == 2, "conserved inflow");
        Require(held.Depth(VillageWorld.Bridge) == 0 && plain.Depth(VillageWorld.Bridge) == 1, "paired bridge openness");
        Require(held.Advance(), "next beat settles");
        Require(!held.BraceActive && held.Depth(VillageWorld.Bridge) > 0, "flow returns after board expires");
    }

    private static void Villagers()
    {
        var world = new VillageWorld(4);
        for (int i = 0; i < 8; i++) world.Advance();
        Require(world.Residents[0].Grain == 2, "milling physically produces grain");
        Require(!world.Residents[0].Position.Equals(VillageWorld.Mill), "miller moves without an order");
        Require(world.Residents[2].State == ResidentState.Safe, "abbey runner reaches refuge");
        Require(world.Residents[1].State == ResidentState.Working, "ferrier has different departure");
    }

    private sealed class InvalidRescue : IGuardianPolicy
    {
        public GuardianGoal Choose(GuardianView view)
        {
            Require(view.Nearby.All(r => r.Position.Distance(view.Position) <= 2), "private card sight boundary");
            return new GuardianGoal(GoalKind.Rescue, VillageWorld.Landing, 1);
        }
    }

    private static void PrivateGuardian()
    {
        var world = new VillageWorld(4, new InvalidRescue());
        world.Advance();
        Require(world.Guardian.Equals(VillageWorld.Tower) && world.Carrying == -1, "hidden target rejected");
    }

    private static void Bell()
    {
        var plain = new VillageWorld(4);
        var called = new VillageWorld(4);
        called.Request(1, 0, Intervention.Ring, VillageWorld.Landing);
        plain.Advance();
        called.Advance();
        Require(called.GuardianIntent == GoalKind.Investigate, "distinct intent");
        Require(called.Guardian.Distance(VillageWorld.Tower) == 1, "real movement by one cell");
        Require(plain.Guardian.Equals(VillageWorld.Tower) && called.Stage == plain.Stage, "bell changes attention only");
    }

    private static void Clock()
    {
        var world = new VillageWorld(4);
        var clock = new VillageClock(world);
        clock.Update(10);
        Require(world.Tick == 0, "paused starts frozen");
        clock.Play();
        clock.Update(VillageClock.SecondsPerTick / 2);
        clock.Pause();
        clock.Update(10);
        Require(world.Tick == 0, "pause neither settles nor accumulates");
        clock.ToggleSpeed();
        clock.Play();
        clock.Update(VillageClock.SecondsPerTick / 2);
        Require(world.Tick == 1, "double speed settles in half the time");
        clock.Step();
        clock.Update(10);
        Require(world.Tick == 2 && !clock.Playing, "single step pauses auto");
        clock.Play();
        clock.Update(100);
        Require(world.Tick == 3, "no catch-up settlement after suspension");
    }

    private static string Fingerprint(VillageWorld world) => string.Join("|",
        world.Events.Select(e => $"{e.Tick}:{e.Location}:{e.Text}")
            .Concat(world.Residents.Select(r => $"{r.Name}:{r.State}:{r.Position}:{r.Grain}:{r.Exposure}")));

    private static void Determinism()
    {
        var first = new List<string>();
        var second = new List<string>();
        Run(4, 3, 9, frames: first);
        Run(4, 3, 9, frames: second);
        Require(first.SequenceEqual(second), "same seed and orders replay exactly");
        Require(Fingerprint(Run(4)) != Fingerprint(Run(1)), "seed changes the physical timeline");
    }

    private static void Endings()
    {
        var held = Run(4, brace: 9);
        var plain = Run(4);
        var early = Run(4, brace: 0);
        var called = Run(4, ring: 3);
        var distracted = Run(4, ring: 9, aim: new Cell(1, 1));
        Require(held.Ending == Ending.Victory && held.SafeCount == 3 && held.Grain == 2, "timed diversion victory");
        Require(plain.Ending == Ending.Evacuated && plain.SafeCount >= 2, "partial without orders");
        Require(called.Ending == Ending.Victory, "advance warning allows both physical rescues");
        Require(early.Grain == 0 && early.Ending != Ending.Victory, "an early diversion starves the mill");
        Require(distracted.Ending == Ending.Lost && distracted.SafeCount < 2, "misplaced attention can cause failure");
        Require(distracted.Residents.Count(r => r.State == ResidentState.Missing) == 2, "physical flood losses");
        Require(called.Events.Count(e => e.Text.Contains("lifts")) == 2 &&
            !held.Events.Any(e => e.Text.Contains("Graywing lifts")), "win branches use different physical actions");
        Require(!held.Advance() && held.Request(9, held.Tick, Intervention.Ring, VillageWorld.Landing) ==
            OrderResult.Finished, "terminal state won't advance");
    }
}
