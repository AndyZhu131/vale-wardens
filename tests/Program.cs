using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ValeWardens;

internal static class Program
{
    private static int passed;

    private static int Main(string[] args)
    {
        if (args.Contains("--survey"))
        {
            for (int seed = 0; seed < 24; seed++)
            {
                var plain = Run(seed);
                var called = Run(seed, ring: 3);
                var early = Run(seed, brace: 0);
                var held = Run(seed, brace: 9);
                var wrong = Run(seed, ring: 9, aim: new Cell(1, 1));
                Console.WriteLine($"{seed}: {string.Join(" | ", new[] { plain, called, early, held, wrong }
                    .Select(w => $"{w.Ending}:{w.SafeCount}:{w.Grain}"))}");
            }
            return 0;
        }
        if (args.Contains("--trace"))
        {
            foreach (var (seed, ring, brace, west) in new[]
                { (4, -1, -1, false), (4, 3, -1, false), (4, -1, 9, false), (4, -1, 0, false),
                    (4, 9, -1, true), (0, -1, -1, false), (7, -1, -1, false),
                    (7, 9, -1, true), (7, -1, 9, false), (7, -1, 0, false) })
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
            Test("river recession opens the bridge before the final crest can trap walkers", FloodPhases);
            Test("bellkeeper, miller and ferrier react to settled local conditions", Villagers);
            Test("diverting the final crest protects physical stock", MillInventory);
            Test("guardian policy cannot rescue an unobserved resident", PrivateGuardian);
            Test("a bell changes the next physical movement", Bell);
            Test("Fen's call guides the guardian from outside sight", ResidentDistress);
            Test("carrying consumes effort and forces rest without teleporting or double-delivering", Carrying);
            Test("deep water injures Graywing and dry treatment restores lifting capacity", InjuryAndCare);
            Test("pause, stepping and speed control world time", Clock);
            Test("seed and command schedule reproduce the full scene and receipts", Determinism);
            Test("new and legacy schedules settle victories, partial evacuation and failure", Endings);
            Test("atomic checkpoint resumes with pending and settled orders without double settlement", Checkpoint);
            Test("malformed, impossible and unsupported checkpoint inputs are rejected", BadCheckpoints);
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
            frames?.Add(Fingerprint(world));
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

    private static void AdvanceTo(VillageWorld world, int tick)
    {
        while (world.Tick < tick) Require(world.Advance(), "the world can still advance");
    }

    private static void FloodPhases()
    {
        var world = new VillageWorld(0);
        AdvanceTo(world, 10);
        Require(world.Phase == FloodPhase.FirstSurge && world.Depth(VillageWorld.Bridge) == 1, "first flood closes the bridge");
        AdvanceTo(world, 16);
        Require(world.Phase == FloodPhase.Recession && world.Depth(VillageWorld.Bridge) == 0, "falling water reopens the bridge");
        Require(world.Residents[1].Position.Equals(VillageWorld.Bridge), "Fen physically enters the dry bridge");
        world.Advance();
        Require(world.Phase == FloodPhase.Crest && world.Depth(VillageWorld.Bridge) == 2, "a later and higher crest closes it again");
        Require(world.Residents[1].State == ResidentState.Stranded && world.Residents[1].Exposure > 0, "no dry onward step");

        var longWindow = new VillageWorld(4);
        AdvanceTo(longWindow, 17);
        Require(longWindow.Phase == FloodPhase.Recession && longWindow.Residents[1].Position.Equals(VillageWorld.NorthBank),
            "extra dry beat lets Fen reach the other bank before the crest");
    }

    private static void Villagers()
    {
        var world = new VillageWorld(4);
        AdvanceTo(world, 8);
        Require(world.Residents[0].Grain == 2 && world.MillStock == 0, "miller converts existing stock into carried grain");
        Require(world.Residents[2].Position.Equals(VillageWorld.Tower) && !world.AlarmTick.HasValue,
            "the bellkeeper must reach the gauge");
        Require(world.Residents[1].Position.Equals(VillageWorld.Landing), "ferrier still waiting for a neighbor");
        world.Advance();
        Require(world.AlarmTick == 9 && !world.Residents[0].Position.Equals(VillageWorld.Mill), "Ivo warns Mara, who leaves");

        var muted = new VillageWorld(4);
        AdvanceTo(muted, 7);
        muted.Request(1, 7, Intervention.Brace, VillageWorld.Sluice);
        AdvanceTo(muted, 10);
        world.Advance();
        Require(!muted.AlarmTick.HasValue && muted.Residents[0].State == ResidentState.Working,
            "the same upstream pressure diverts enough water to delay the warning");
        Require(world.Residents[1].State == ResidentState.Stranded && muted.Residents[1].State == ResidentState.Working,
            "at high local water Fen leaves his post even without a neighbor");
        AdvanceTo(muted, 15);
        Require(muted.AlarmTick == 15, "the alarm sounds after the board washes out and the gauge rises");
    }

    private static void MillInventory()
    {
        var dryMill = Run(0, brace: 16);
        var plain = Run(0);
        Require(plain.SpoiledGrain == 1 && plain.MillStock == 0, "unmilled stock is physically spoiled at the crest");
        Require(dryMill.SpoiledGrain == 0 && dryMill.MillStock == 1, "the diversion preserves the same sack");
        Require(dryMill.Grain == 2, "only grain carried to the abbey counts");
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
        Require(world.Events.Any(e => e.Text.Contains("outside Graywing's available observations")), "rejection traced");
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

    private sealed class DistressWitness : IGuardianPolicy
    {
        private readonly GuardianRules rules = new GuardianRules();
        public bool HeardOutsideSight;

        public GuardianGoal Choose(GuardianView view)
        {
            if (view.DistressAt.HasValue && view.Position.Distance(view.DistressAt.Value) == 3)
            {
                Require(!view.Nearby.Any(r => r.Index == 1), "heard Fen without a private sight record");
                HeardOutsideSight = true;
            }
            return rules.Choose(view);
        }
    }

    private static void ResidentDistress()
    {
        var witness = new DistressWitness();
        var world = new VillageWorld(4, witness);
        AdvanceTo(world, 13);
        Require(witness.HeardOutsideSight && world.Events.Any(e => e.Text.Contains("follows Fen's call")),
            "a real call causes investigation before visual contact");
        Require(world.Events.Any(e => e.Text.Contains("spots stranded Mara")),
            "arrival can reveal a different nearby resident");
    }

    private static void Carrying()
    {
        var world = new VillageWorld(4);
        bool lifted = false, loadedMove = false, loadedRest = false;
        while (world.Ending == Ending.InProgress)
        {
            int passenger = world.Carrying, beforeStamina = world.Stamina;
            var before = world.Guardian;
            world.Advance();
            if (passenger < 0 && world.Carrying >= 0)
            {
                lifted = true;
                Require(world.Residents[world.Carrying].Grain + 2 <= world.LiftCapacity, "current capacity paid at lift");
            }
            if (passenger >= 0)
            {
                int distance = before.Distance(world.Guardian);
                Require(distance <= 1 && world.Residents[passenger].Position.Equals(world.Guardian), "passenger follows the physical step");
                if (distance == 1)
                {
                    Require(beforeStamina - world.Stamina >= 2, "loaded movement spends more effort than dry unladen movement");
                    loadedMove = true;
                }
                if (world.Carrying == passenger && distance == 0 && world.Stamina > beforeStamina) loadedRest = true;
            }
            Require(world.Stamina >= 0 && world.Stamina <= VillageWorld.MaxStamina, "bounded stamina");
        }
        Require(lifted && loadedMove && loadedRest, "load constraint changes a real rescue trajectory");
        Require(world.Grain == 2 && world.Events.Count(e => e.Text.Contains("Mara reaches shelter")) == 1,
            "grain and passenger settle once");
    }

    private sealed class BridgeObserver : IGuardianPolicy
    {
        private bool retreat;
        private readonly bool seekCare;

        public BridgeObserver(bool seekCare = false) { this.seekCare = seekCare; }

        public GuardianGoal Choose(GuardianView view)
        {
            if (view.Injury >= 2) retreat = true;
            if (retreat) return new GuardianGoal(GoalKind.Rest, seekCare ? VillageWorld.Shelter : VillageWorld.Tower);
            if (view.HeardAt.HasValue) return new GuardianGoal(GoalKind.Investigate, view.HeardAt.Value);
            if (view.Position.Equals(VillageWorld.Bridge)) return new GuardianGoal(GoalKind.Rest, view.Position);
            return new GuardianGoal(GoalKind.Watch, VillageWorld.Tower);
        }
    }

    private static void InjuryAndCare()
    {
        var world = new VillageWorld(0, new BridgeObserver());
        var control = new VillageWorld(0, new BridgeObserver());
        AdvanceTo(world, 14);
        world.Request(1, 14, Intervention.Ring, VillageWorld.Bridge);
        AdvanceTo(world, 22);
        AdvanceTo(control, 22);
        Require(world.Guardian.Equals(VillageWorld.Bridge) && world.Injury == 2 && world.Wetness == 3 &&
            world.LiftCapacity == 1, "staying in deep water reduces active lifting capacity");
        Require(control.Injury == 0 && control.LiftCapacity == 4, "same weather with a dry position leaves capacity intact");
        AdvanceTo(world, VillageWorld.Deadline);
        Require(world.Injury == 0 && world.LiftCapacity == 4 && world.Guardian.Equals(VillageWorld.Tower),
            "two recovery periods at the tower restore capacity before the end");

        var tended = new VillageWorld(0, new BridgeObserver(seekCare: true));
        AdvanceTo(tended, 14);
        tended.Request(1, 14, Intervention.Ring, VillageWorld.Bridge);
        AdvanceTo(tended, VillageWorld.Deadline);
        Require(tended.Injury == 0 && tended.Guardian.Equals(VillageWorld.Shelter) &&
            tended.Events.Count(e => e.Text.Contains("Ivo tends Graywing")) == 2, "sheltered bellkeeper can treat injuries");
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
        new[] { $"{world.Seed}:{world.Tick}:{world.Phase}:{world.Stage}:{world.AlarmTick}:{world.Guardian}:" +
            $"{world.GuardianIntent}:{world.Carrying}:{world.Stamina}:{world.Wetness}:{world.Injury}:" +
            $"{world.MillStock}:{world.Grain}:{world.SpoiledGrain}:{world.Cue}:{world.Ending}:" +
            $"{world.BraceActive}:{world.BraceSpent}:{world.OrderPending}" }
            .Concat(world.Events.Select(e => $"{e.Tick}:{e.Location}:{e.Text}"))
            .Concat(world.Residents.Select(r => $"{r.Name}:{r.State}:{r.Position}:{r.Grain}:{r.Exposure}")));

    private static void Determinism()
    {
        var first = new List<string>();
        var second = new List<string>();
        Run(4, 3, 9, frames: first);
        Run(4, 3, 9, frames: second);
        Require(first.SequenceEqual(second), "same seed and orders replay exactly");
        Require(Run(4).Ending != Run(7).Ending, "different hydrology changes a physical outcome");
        Require(Fingerprint(Run(int.MinValue)) == Fingerprint(Run(int.MinValue)), "signed seeds are reproducible");
    }

    private static void Endings()
    {
        var held = Run(7, brace: 9);
        var plain = Run(7);
        var early = Run(7, brace: 0);
        var called = Run(4, ring: 3);
        var distracted = Run(7, ring: 9, aim: new Cell(1, 1));
        var receded = Run(4);
        Require(held.Ending == Ending.Victory && held.SafeCount == 3 && held.Grain == 2, "timed diversion victory");
        Require(plain.Ending == Ending.Evacuated && plain.SafeCount >= 2, "partial without orders");
        Require(called.Ending == Ending.Victory && receded.Ending == Ending.Victory, "old default survives longer recession");
        Require(early.Grain == 0 && early.Ending != Ending.Victory, "an early diversion starves the mill");
        Require(distracted.Ending == Ending.Lost && distracted.SafeCount < 2, "misplaced attention can cause failure");
        Require(distracted.Residents.Count(r => r.State == ResidentState.Missing) == 2, "physical flood losses");
        Require(called.Events.Any(e => e.Text.Contains("Graywing lifts Fen")) &&
            receded.Events.Any(e => e.Text.Contains("Graywing lifts Mara")) &&
            !held.Events.Any(e => e.Text.Contains("Graywing lifts")), "bell changes the physical rescue, diversion lets residents walk");
        Require(!held.Advance() && held.Request(9, held.Tick, Intervention.Ring, VillageWorld.Landing) ==
            OrderResult.Finished, "terminal state won't advance");
    }

    private static void Checkpoint()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "checkpoint-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "watch.txt");
        var world = new VillageWorld(0);
        AdvanceTo(world, 16);
        world.Request(90, world.Tick, Intervention.Brace, VillageWorld.Sluice);
        try
        {
            VillageCheckpoint.Save(path, world);
            var loaded = VillageCheckpoint.Load(path);
            Require(Fingerprint(world) == Fingerprint(loaded) && loaded.OrderPending && !loaded.BraceSpent,
                "paused pending order round-trips without side effects");
            Require(loaded.NextOrderId() != 90, "room for another unique player order");
            Require(loaded.Request(90, 16, Intervention.Brace, VillageWorld.Sluice) == OrderResult.Duplicate,
                "duplicate still has the original revision on restore");
            var clock = new VillageClock(loaded);
            clock.Update(60);
            Require(loaded.Tick == 16 && clock.Step() && loaded.BraceSpent, "load stays paused; step settles");
            world.Advance();
            Require(Fingerprint(world) == Fingerprint(loaded), "same settlement immediately after resume");

            AdvanceTo(loaded, 22);
            VillageCheckpoint.Save(path, loaded);
            var twice = VillageCheckpoint.Load(path);
            Require(Directory.GetFiles(folder).Length == 1, "atomic replacement leaves one checkpoint");
            Require(twice.Request(90, 16, Intervention.Brace, VillageWorld.Sluice) == OrderResult.Duplicate,
                "accepted settled order is still a duplicate after another restore");
            AdvanceTo(twice, VillageWorld.Deadline);
            AdvanceTo(world, VillageWorld.Deadline);
            Require(Fingerprint(world) == Fingerprint(twice) &&
                twice.Events.Count(e => e.Text.Contains("lifts the oak board")) == 1, "resumed outcomes and chronology are identical");
        }
        finally
        {
            File.Delete(path);
            if (Directory.Exists(folder)) Directory.Delete(folder);
        }
    }

    private static void BadCheckpoints()
    {
        foreach (string contents in new[]
        {
            "old\n0 0\n", "Vale Wardens Flood Watch 1\n0 999\n",
            "Vale Wardens Flood Watch 1\n0 9\n1 8 1 2 3\n1 9 1 2 3\n",
            "Vale Wardens Flood Watch 1\n0 9\n1 8 0 100 3\n",
            "Vale Wardens Flood Watch 1\n0 0\n1 0 0 2 3\n2 0 1 2 3\n"
        })
        {
            try
            {
                VillageCheckpoint.Read(new StringReader(contents));
                throw new InvalidOperationException("bad checkpoint accepted");
            }
            catch (InvalidDataException) { }
        }
        try
        {
            VillageCheckpoint.Write(new StringWriter(), new VillageWorld(0, new BridgeObserver()));
            throw new InvalidOperationException("custom policy accepted without replay state");
        }
        catch (InvalidOperationException error)
        {
            Require(error.Message.Contains("replayable guardian rules"), "checkpoint must reject untracked policy state");
        }
    }
}
