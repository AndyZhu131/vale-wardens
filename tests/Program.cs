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
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Contains("--survey"))
            return LayoutSurvey.Run();
        if (args.Contains("--relationships"))
            return RelationshipSurvey.Run();
        if (args.Contains("--region-survey"))
            return RegionChecks.Survey();
        if (args.Contains("--region-trace"))
            return RegionChecks.Trace();
        if (args.Contains("--season-survey"))
            return SeasonChecks.Survey();
        if (args.Contains("--task-survey"))
            return TaskChecks.Survey();
        if (args.Contains("--emotion-survey"))
            return EmotionChecks.Survey();
        if (args.Contains("--preference-survey"))
        {
            Console.Error.WriteLine("The escort action survey is archival. See docs/region-preference.md.");
            return 1;
        }
        if (args.Contains("--relationship-trace"))
            return RelationshipSurvey.Trace();
        if (args.Contains("--layout-trace"))
            return LayoutSurvey.Trace();
        if (args.Contains("--trace"))
        {
            foreach (var (seed, ring, brace, west) in new[]
                { (4, -1, -1, false), (4, 3, -1, false), (4, -1, 9, false), (4, -1, 0, false),
                    (4, 9, -1, true), (0, -1, -1, false), (7, -1, -1, false),
                    (7, 9, -1, true), (7, -1, 9, false), (7, -1, 0, false) })
            {
                var world = Run(seed, ring, brace, west ? new Cell(1, 1) : VillageLayout.Mistbell.Landing);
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
            Test("a diversion changes dry access and delays an autonomous evacuation", ForkwaterPaths);
            Test("a narrow ford needs recession or a guardian rescue", StonecutChoices);
            Test("atomic checkpoint resumes with pending and settled orders without double settlement", Checkpoint);
            Test("a V1 save rebuilds the original map and may be saved separately as V3", MigrateCheckpoint);
            Test("malformed, impossible and unsupported checkpoint inputs are rejected", BadCheckpoints);
            Test("only personally received interactions create directed evidence and the scores are bounded",
                RelationshipChecks.Evidence);
            Test("same observations and recorded evidence yield a different rescue when Graywing reads the relationship",
                RelationshipChecks.GuardianChoice);
            Test("the same rescued resident physically reciprocates only when they use their relationship",
                RelationshipChecks.ResidentChoice);
            Test("treatment evidence can change a later recovery destination", RelationshipChecks.CareChoice);
            Test("V3 replays relationships and pending orders while V2 retains classic rules", RelationshipChecks.Persist);
            Test("migration keeps old files and corrupt newest save fails explicitly", RelationshipChecks.SaveSelection);
            Test("region journeys take bounded time and only co-located observers get requests and workers", RegionChecks.Travel);
            Test("region rejects stale commands, repeated same-day requests and remote guardian actions", RegionChecks.Validation);
            Test("region conserves all packed and stored resources at each beat", RegionChecks.Accounting);
            Test("region priorities change work and an observed crisis can leave supper and reserves short", RegionChecks.Economy);
            Test("a third missed local meal removes the worker and settles losses", RegionChecks.Starvation);
            Test("region resident reads their actual rescue before choosing a reciprocal assist", RegionChecks.ResidentEffect);
            Test("region Graywing reads actual help before accompanying and shielding later work", RegionChecks.GuardianEffect);
            Test("region replay reproduces new state, chronology and command rejection", RegionChecks.Replay);
            Test("paired season playbooks finish with different stores, fuel demands and welfare", SeasonChecks.Playbooks);
            Test("construction consumes on-site work and pays once, even when stalled or unfinished", SeasonChecks.Construction);
            Test("season ledgers reconcile every beat, with bounded travel and first-cold readiness", SeasonChecks.Accounting);
            Test("season records reproduce complete and partial runs with explicit rule versions", SeasonChecks.Replay);
            Test("task production reserves two residents and counts only physical deliveries after injury and reassignment", TaskChecks.Production);
            Test("cancellation and forest safety release workers and preserve cargo and travel", TaskChecks.CancellationAndSafety);
            Test("task rank, ability, dependencies and material costs govern construction and research", TaskChecks.ConstructionAndResearch);
            Test("local care shortens actual recovery while Graywing can decline a request", TaskChecks.CareAndAutonomy);
            Test("arrivals leave eligible work pending and role preferences yield to essential needs", TaskChecks.PendingAndRole);
            Test("V5 task replays preserve the seed, events and optional feedback alongside V4", TaskChecks.Replay);
            Test("the same local observation and concern produce the same program decision across model arms", EmotionChecks.DecisionBoundary);
            Test("urgent aid and physics take precedence over concern", EmotionChecks.Safety);
            Test("witnessed concern changes a real rescue tie and has mixed paired outcomes", EmotionChecks.NaturalEffect);
            Test("appraisals use personally experienced settled events and update only directed concern", EmotionChecks.Grounding);
            Test("emotion weights and recurrent state are bounded and invalid files are rejected", EmotionChecks.Bounds);
            Test("V3 reproduces emotion evidence and same-beat appraisals, and V2 is explicitly archived", EmotionChecks.Replay);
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

    internal static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }

    private static VillageWorld Run(int seed, int ring = -1, int brace = -1, Cell? aim = null,
        List<string> frames = null)
    {
        var world = new VillageWorld(seed, VillageLayout.Mistbell, null, hasRelationships: false);
        while (world.Ending == Ending.InProgress)
        {
            if (world.Tick == ring)
                Require(world.Request(1, world.Tick, Intervention.Ring, aim ?? VillageLayout.Mistbell.Landing) ==
                    OrderResult.Queued, "ring queued");
            if (world.Tick == brace)
                Require(world.Request(2, world.Tick, Intervention.Brace, VillageLayout.Mistbell.Sluice) == OrderResult.Queued, "brace queued");
            world.Advance();
            frames?.Add(Fingerprint(world));
        }
        return world;
    }

    private static void ValidateOrders()
    {
        var world = new VillageWorld(4);
        Require(world.Request(1, 0, Intervention.Ring, new Cell(-1, 3)) == OrderResult.Illegal, "off-map order");
        Require(world.Request(1, 0, Intervention.Brace, VillageLayout.Mistbell.Mill) == OrderResult.Illegal, "wrong object");
        Require(world.Request(1, 0, (Intervention)999, VillageLayout.Mistbell.Sluice) == OrderResult.Illegal, "unknown order");
        Require(world.Request(1, 9, Intervention.Brace, VillageLayout.Mistbell.Sluice) == OrderResult.Stale, "future revision");
        Require(world.Request(1, 0, Intervention.Brace, VillageLayout.Mistbell.Sluice) == OrderResult.Queued, "accepted order");
        Require(world.Request(1, 0, Intervention.Brace, VillageLayout.Mistbell.Sluice) == OrderResult.Duplicate, "retry in flight");
        Require(world.Request(1, 0, Intervention.Ring, VillageLayout.Mistbell.Landing) == OrderResult.Conflict, "ID changed");
        Require(world.Request(2, 0, Intervention.Ring, VillageLayout.Mistbell.Landing) == OrderResult.Busy, "one order per tick");
        Require(!world.BraceSpent && world.Tick == 0, "orders settle with the next tick only");
        world.Advance();
        Require(world.Request(1, 0, Intervention.Brace, VillageLayout.Mistbell.Sluice) == OrderResult.Duplicate, "late retry");
        Require(world.Request(3, 1, Intervention.Brace, VillageLayout.Mistbell.Sluice) == OrderResult.Spent, "separate repeat");
        world.Advance();
        Require(world.Events.Count(e => e.Text.Contains("lifts the oak board")) == 1, "exactly one physical settlement");
    }

    private static void Diversion()
    {
        var held = new VillageWorld(4);
        var plain = new VillageWorld(4);
        for (int i = 0; i < 4; i++) { held.Advance(); plain.Advance(); }
        held.Request(1, held.Tick, Intervention.Brace, VillageLayout.Mistbell.Sluice);
        for (int i = 0; i < 7; i++) { held.Advance(); plain.Advance(); }
        Require(held.Source == plain.Source && held.Diverted == 2, "conserved inflow");
        Require(held.Depth(VillageLayout.Mistbell.Bridge) == 0 && plain.Depth(VillageLayout.Mistbell.Bridge) == 1, "paired bridge openness");
        Require(held.Advance(), "next beat settles");
        Require(!held.BraceActive && held.Depth(VillageLayout.Mistbell.Bridge) > 0, "flow returns after board expires");
    }

    private static void AdvanceTo(VillageWorld world, int tick)
    {
        while (world.Tick < tick) Require(world.Advance(), "the world can still advance");
    }

    private static void FloodPhases()
    {
        var world = new VillageWorld(0, VillageLayout.Mistbell, null, hasRelationships: false);
        AdvanceTo(world, 10);
        Require(world.Phase == FloodPhase.FirstSurge && world.Depth(VillageLayout.Mistbell.Bridge) == 1, "first flood closes the bridge");
        AdvanceTo(world, 16);
        Require(world.Phase == FloodPhase.Recession && world.Depth(VillageLayout.Mistbell.Bridge) == 0, "falling water reopens the bridge");
        Require(world.Residents[1].Position.Equals(VillageLayout.Mistbell.Bridge), "Fen physically enters the dry bridge");
        world.Advance();
        Require(world.Phase == FloodPhase.Crest && world.Depth(VillageLayout.Mistbell.Bridge) == 2, "a later and higher crest closes it again");
        Require(world.Residents[1].State == ResidentState.Stranded && world.Residents[1].Exposure > 0, "no dry onward step");

        var longWindow = new VillageWorld(4, VillageLayout.Mistbell, null, hasRelationships: false);
        AdvanceTo(longWindow, 17);
        Require(longWindow.Phase == FloodPhase.Recession && longWindow.Residents[1].Position.Equals(VillageLayout.Mistbell.NorthBank),
            "extra dry beat lets Fen reach the other bank before the crest");
    }

    private static void Villagers()
    {
        var world = new VillageWorld(4);
        AdvanceTo(world, 8);
        Require(world.Residents[0].Grain == 2 && world.MillStock == 0, "miller converts existing stock into carried grain");
        Require(world.Residents[2].Position.Equals(VillageLayout.Mistbell.Tower) && !world.AlarmTick.HasValue,
            "the bellkeeper must reach the gauge");
        Require(world.Residents[1].Position.Equals(VillageLayout.Mistbell.Landing), "ferrier still waiting for a neighbor");
        world.Advance();
        Require(world.AlarmTick == 9 && !world.Residents[0].Position.Equals(VillageLayout.Mistbell.Mill), "Ivo warns Mara, who leaves");

        var muted = new VillageWorld(4);
        AdvanceTo(muted, 7);
        muted.Request(1, 7, Intervention.Brace, VillageLayout.Mistbell.Sluice);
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
            return new GuardianGoal(GoalKind.Rescue, VillageLayout.Mistbell.Landing, 1);
        }
    }

    private static void PrivateGuardian()
    {
        var world = new VillageWorld(4, new InvalidRescue());
        world.Advance();
        Require(world.Guardian.Equals(VillageLayout.Mistbell.Tower) && world.Carrying == -1, "hidden target rejected");
        Require(world.Events.Any(e => e.Text.Contains("outside Graywing's available observations")), "rejection traced");
    }

    private static void Bell()
    {
        var plain = new VillageWorld(4);
        var called = new VillageWorld(4);
        called.Request(1, 0, Intervention.Ring, VillageLayout.Mistbell.Landing);
        plain.Advance();
        called.Advance();
        Require(called.GuardianIntent == GoalKind.Investigate, "distinct intent");
        Require(called.Guardian.Distance(VillageLayout.Mistbell.Tower) == 1, "real movement by one cell");
        Require(plain.Guardian.Equals(VillageLayout.Mistbell.Tower) && called.Stage == plain.Stage, "bell changes attention only");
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
        var world = new VillageWorld(4, VillageLayout.Mistbell, witness, hasRelationships: false);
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
            if (retreat) return new GuardianGoal(GoalKind.Rest, seekCare ? VillageLayout.Mistbell.Shelter : VillageLayout.Mistbell.Tower);
            if (view.HeardAt.HasValue) return new GuardianGoal(GoalKind.Investigate, view.HeardAt.Value);
            if (view.Position.Equals(VillageLayout.Mistbell.Bridge)) return new GuardianGoal(GoalKind.Rest, view.Position);
            return new GuardianGoal(GoalKind.Watch, VillageLayout.Mistbell.Tower);
        }
    }

    private static void InjuryAndCare()
    {
        var world = new VillageWorld(0, new BridgeObserver());
        var control = new VillageWorld(0, new BridgeObserver());
        AdvanceTo(world, 14);
        world.Request(1, 14, Intervention.Ring, VillageLayout.Mistbell.Bridge);
        AdvanceTo(world, 22);
        AdvanceTo(control, 22);
        Require(world.Guardian.Equals(VillageLayout.Mistbell.Bridge) && world.Injury == 2 && world.Wetness == 3 &&
            world.LiftCapacity == 1, "staying in deep water reduces active lifting capacity");
        Require(control.Injury == 0 && control.LiftCapacity == 4, "same weather with a dry position leaves capacity intact");
        AdvanceTo(world, VillageWorld.Deadline);
        Require(world.Injury == 0 && world.LiftCapacity == 4 && world.Guardian.Equals(VillageLayout.Mistbell.Tower),
            "two recovery periods at the tower restore capacity before the end");

        var tended = new VillageWorld(0, new BridgeObserver(seekCare: true));
        AdvanceTo(tended, 14);
        tended.Request(1, 14, Intervention.Ring, VillageLayout.Mistbell.Bridge);
        AdvanceTo(tended, VillageWorld.Deadline);
        Require(tended.Injury == 0 && tended.Guardian.Equals(VillageLayout.Mistbell.Shelter) &&
            tended.Events.Count(e => e.Text.Contains("Ivo tends Graywing")) == 2, "sheltered bellkeeper can treat injuries");
        Require(tended.RelationshipHistory.Count(e => e.Kind == InteractionKind.ReceivedCare && e.ResidentIndex == 2 &&
                e.Witness == RelationshipWitness.Graywing) == 2 &&
            world.RelationshipHistory.All(e => e.Kind != InteractionKind.ReceivedCare),
            "two completed treatments credit the actual caregiver, tower rest does not");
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

    internal static string Fingerprint(VillageWorld world) => string.Join("|",
        new[] { $"{world.Layout.Id}:{world.Seed}:{world.Tick}:{world.Phase}:{world.Stage}:{world.AlarmTick}:{world.Guardian}:" +
            $"{world.GuardianIntent}:{world.Carrying}:{world.Stamina}:{world.Wetness}:{world.Injury}:" +
            $"{world.MillStock}:{world.Grain}:{world.SpoiledGrain}:{world.Cue}:{world.Ending}:" +
            $"{world.BraceActive}:{world.BraceSpent}:{world.OrderPending}" }
            .Concat(world.Events.Select(e => $"{e.Tick}:{e.Location}:{e.Text}"))
            .Concat(world.Residents.Select(r => $"{r.Name}:{r.State}:{r.Position}:{r.Grain}:{r.Exposure}:" +
                $"{r.TrustInGraywing}:{r.GraywingFamiliarity}:{r.AssistedGraywing}"))
            .Concat(world.RelationshipHistory.Select(e => $"{e.Tick}:{e.EventId}:{e.ResidentIndex}:{e.Witness}:" +
                $"{e.Kind}:{e.Before}:{e.After}")));

    private static void Determinism()
    {
        var first = new List<string>();
        var second = new List<string>();
        Run(4, 3, 9, frames: first);
        Run(4, 3, 9, frames: second);
        Require(first.SequenceEqual(second), "same seed and orders replay exactly");
        Require(Run(4).Ending != Run(7).Ending, "different hydrology changes a physical outcome");
        Require(Fingerprint(Run(int.MinValue)) == Fingerprint(Run(int.MinValue)), "signed seeds are reproducible");
        foreach (var layout in VillageLayout.All)
        {
            first.Clear();
            second.Clear();
            LayoutSurvey.Play(layout, 108, -1, -1, FloodPhase.Recession, out _, w => first.Add(Fingerprint(w)));
            LayoutSurvey.Play(layout, 108, -1, -1, FloodPhase.Recession, out _, w => second.Add(Fingerprint(w)));
            Require(first.SequenceEqual(second), $"layout and seed reproduce the full state for {layout.Id}");
        }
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
        Require(!held.Advance() && held.Request(9, held.Tick, Intervention.Ring, VillageLayout.Mistbell.Landing) ==
            OrderResult.Finished, "terminal state won't advance");
    }

    private static void ForkwaterPaths()
    {
        var layout = VillageLayout.Forkwater;
        var high = layout.Crossings[1];
        var spill = layout.ReliefApproaches.Single();
        var plain = new VillageWorld(4, layout);
        var redirected = new VillageWorld(4, layout);
        AdvanceTo(plain, 9);
        AdvanceTo(redirected, 9);
        Require(redirected.Request(1, 9, Intervention.Brace, VillageLayout.Mistbell.Sluice) == OrderResult.Illegal,
            "a different map's gate is not a legal target");
        Require(redirected.Request(1, 9, Intervention.Brace, layout.Sluice) == OrderResult.Queued, "actual map gate");
        plain.Advance();
        redirected.Advance();
        Require(plain.Source == redirected.Source && plain.Depth(layout.Bridge) > 0 && plain.Depth(spill) == 0,
            "first surge naturally leaves the high approach dry");
        Require(redirected.Depth(layout.Bridge) == 0 && redirected.Depth(spill) > 0 &&
            redirected.Depth(high) == 0, "diversion opens the low bridge but cuts access to the high deck");

        var plainRoute = new HashSet<Cell>();
        var redirectedRoute = new HashSet<Cell>();
        var unassisted = LayoutSurvey.Play(layout, 4, -1, -1, null, out _, w => plainRoute.Add(w.Residents[0].Position));
        var assisted = LayoutSurvey.Play(layout, 4, -1, 9, null, out _, w => redirectedRoute.Add(w.Residents[0].Position));
        Require(plainRoute.Contains(high) && !plainRoute.Contains(layout.Bridge) &&
            !unassisted.Events.Any(e => e.Text.Contains("Graywing lifts Mara")),
            "Mara walks the second crossing while the low bridge is closed");
        Require(redirectedRoute.Contains(high), "a resident already on the flooding approach can step off onto the dry deck");
        int Arrival(VillageWorld world) => world.Events.Single(e => e.Text.Contains("Fen reaches shelter")).Tick;
        Require(Arrival(unassisted) == 23 && Arrival(assisted) == 32 && assisted.BraceSpent,
            "Fen departs on different observations and reaches shelter later with the board");
        Require(unassisted.Ending == Ending.Victory && assisted.Ending == Ending.Victory,
            "the alternative route is a complete solution");
    }

    private static void StonecutChoices()
    {
        var layout = VillageLayout.Stonecut;
        var early = new VillageWorld(4, layout);
        AdvanceTo(early, 9);
        early.Request(1, 9, Intervention.Brace, layout.Sluice);
        early.Advance();
        Require(early.Diverted == 1 && early.Depth(layout.Bridge) == 1, "capacity is insufficient during the first surge");
        AdvanceTo(early, VillageWorld.Deadline);

        var late = LayoutSurvey.Play(layout, 4, -1, -1, FloodPhase.Recession, out int beat);
        var warned = LayoutSurvey.Play(layout, 4, 3, -1, null, out _);
        Require(early.Ending == Ending.Evacuated && late.Ending == Ending.Victory && beat == 22,
            "a physically available dry window rewards a different time");
        Require(late.Events.Any(e => e.Text.Contains("ford emerges")) &&
            warned.Events.Count(e => e.Text.Contains("Graywing lifts")) == 2 && warned.Ending == Ending.Victory,
            "settled alternatives include walking and two rescues");
        var shortLull = LayoutSurvey.Play(layout, 7, -1, -1, FloodPhase.Recession, out _);
        Require(shortLull.Ending == Ending.Evacuated, "reacting to recession can be too late for the next-beat order");
    }

    private static void Checkpoint()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "checkpoint-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "watch.txt");
        var world = new VillageWorld(0, VillageLayout.Stonecut);
        AdvanceTo(world, 16);
        world.Request(90, world.Tick, Intervention.Brace, world.Layout.Sluice);
        try
        {
            VillageCheckpoint.Save(path, world);
            var loaded = VillageCheckpoint.Load(path);
            Require(Fingerprint(world) == Fingerprint(loaded) && loaded.OrderPending && !loaded.BraceSpent,
                "paused pending order round-trips without side effects");
            Require(loaded.NextOrderId() != 90, "room for another unique player order");
            Require(loaded.Request(90, 16, Intervention.Brace, world.Layout.Sluice) == OrderResult.Duplicate,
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
            Require(twice.Request(90, 16, Intervention.Brace, world.Layout.Sluice) == OrderResult.Duplicate,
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

    private static void MigrateCheckpoint()
    {
        const string legacy = "Vale Wardens Flood Watch 1\n7 9\n42 9 1 2 3\n";
        var migrated = VillageCheckpoint.Read(new StringReader(legacy));
        Require(migrated.Layout == VillageLayout.Mistbell && migrated.Tick == 9 && migrated.OrderPending,
            "V1 means Mistbell with the old action and coordinates");
        using var buffer = new StringWriter();
        VillageCheckpoint.Write(buffer, migrated);
        using var reader = new StringReader(buffer.ToString());
        Require(reader.ReadLine() == "Vale Wardens Flood Watch 3" && reader.ReadLine() == "mistbell" &&
            reader.ReadLine() == "classic", "a new write explicitly identifies the layout and preserves old rules");
        var v2 = VillageCheckpoint.Read(new StringReader(buffer.ToString()));
        AdvanceTo(migrated, VillageWorld.Deadline);
        AdvanceTo(v2, VillageWorld.Deadline);
        Require(Fingerprint(migrated) == Fingerprint(v2) && migrated.Ending == Ending.Victory,
            "both versions reproduce the historical seed-7 intervention");
    }

    private static void BadCheckpoints()
    {
        foreach (string contents in new[]
        {
            "old\n0 0\n", "Vale Wardens Flood Watch 1\n0 999\n",
            "Vale Wardens Flood Watch 1\n0 9\n1 8 1 2 3\n1 9 1 2 3\n",
            "Vale Wardens Flood Watch 1\n0 9\n1 8 0 100 3\n",
            "Vale Wardens Flood Watch 1\n0 0\n1 0 0 2 3\n2 0 1 2 3\n",
            "Vale Wardens Flood Watch 2\nunknown\n0 0\n",
            "Vale Wardens Flood Watch 2\nstonecut\n0 0\n1 0 1 2 3\n",
            "Vale Wardens Flood Watch 3\nmistbell\nunknown\n0 0\n",
            "Vale Wardens Flood Watch 4\nmistbell\nrelationships\n0 0\n"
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
