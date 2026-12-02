using System;
using ValeWardens;

internal static class LayoutSurvey
{
    internal static int Trace()
    {
        Trace(VillageLayout.Forkwater, 4, -1, -1, null);
        Trace(VillageLayout.Forkwater, 4, -1, 9, null);
        Trace(VillageLayout.Stonecut, 4, -1, 9, null);
        Trace(VillageLayout.Stonecut, 4, -1, -1, FloodPhase.Recession);
        Trace(VillageLayout.Stonecut, 4, 3, -1, null);
        return 0;
    }

    private static void Trace(VillageLayout layout, int seed, int ring, int brace, FloodPhase? trigger)
    {
        var passages = new System.Collections.Generic.List<string>();
        var previous = new Cell[3];
        var world = Play(layout, seed, ring, brace, trigger, out int orderBeat, step =>
        {
            for (int index = 0; index < step.Residents.Count; index++)
            {
                var resident = step.Residents[index];
                if (!resident.Position.Equals(previous[index]) &&
                    "BFH".IndexOf(step.Terrain(resident.Position)) >= 0)
                    passages.Add($"{step.Tick,2} {resident.Name} enters {resident.Position} as {resident.State}.");
                previous[index] = resident.Position;
            }
        });
        Console.WriteLine($"=== {layout.Id} seed={seed} ring={ring} brace={brace} observed={trigger} order={orderBeat}");
        foreach (var entry in world.Events) Console.WriteLine($"{entry.Tick,2} {entry.Location} {entry.Text}");
        foreach (string passage in passages) Console.WriteLine(passage);
    }

    internal static int Run()
    {
        Console.WriteLine("layout,seed,strategy,order_beat,ending,sheltered,grain,spoiled,injury");
        foreach (var layout in VillageLayout.All)
        foreach (int firstSeed in new[] { 0, 100 })
        for (int seed = firstSeed; seed < firstSeed + 24; seed++)
        {
            Print(layout, seed, "wait");
            for (int tick = 0; tick < VillageWorld.Deadline; tick++)
            {
                Print(layout, seed, $"brace-{tick}", brace: tick);
                Print(layout, seed, $"ring-landing-{tick}", ring: tick);
                Print(layout, seed, $"ring-crossing-{tick}", ring: tick, aim: layout.Bridge);
            }
            Print(layout, seed, "observed-first-surge", trigger: FloodPhase.FirstSurge);
            Print(layout, seed, "observed-recession", trigger: FloodPhase.Recession);
        }
        return 0;
    }

    private static void Print(VillageLayout layout, int seed, string strategy, int ring = -1, int brace = -1,
        FloodPhase? trigger = null, Cell? aim = null)
    {
        var world = Play(layout, seed, ring, brace, trigger, out int orderBeat, aim: aim);
        Console.WriteLine($"{layout.Id},{seed},{strategy},{orderBeat},{world.Ending},{world.SafeCount}," +
            $"{world.Grain},{world.SpoiledGrain},{world.Injury}");
    }

    internal static VillageWorld Play(VillageLayout layout, int seed, int ring, int brace, FloodPhase? trigger,
        out int orderBeat, Action<VillageWorld> frame = null, Cell? aim = null)
    {
        var world = new VillageWorld(seed, layout, null, hasRelationships: false);
        orderBeat = -1;
        while (world.Ending == Ending.InProgress)
        {
            if (world.Tick == ring)
            {
                RequireQueued(world.Request(1, world.Tick, Intervention.Ring, aim ?? layout.Landing));
                orderBeat = world.Tick;
            }
            if (world.Tick == brace || (!world.BraceSpent && world.Phase == trigger))
            {
                RequireQueued(world.Request(2, world.Tick, Intervention.Brace, layout.Sluice));
                orderBeat = world.Tick;
            }
            world.Advance();
            frame?.Invoke(world);
        }
        return world;
    }

    private static void RequireQueued(OrderResult result)
    {
        if (result != OrderResult.Queued) throw new InvalidOperationException($"Survey order rejected: {result}");
    }
}
