using System;
using System.Linq;
using ValeWardens;

internal static class RelationshipSurvey
{
    private static readonly RelationshipUse[] Modes =
        { RelationshipUse.Neither, RelationshipUse.Resident, RelationshipUse.Graywing, RelationshipUse.Both };

    internal static int Run()
    {
        Console.WriteLine("layout,seed,order,mode,ending,safe,grain,injury,heard,offers,rescues,assists,care,rescue_choices,care_choices");
        foreach (var layout in VillageLayout.All)
            foreach (int seed in Enumerable.Range(0, 24).Concat(Enumerable.Range(100, 12)))
                foreach (var order in new[] { "wait", "ring3", "brace9" })
                    foreach (var mode in Modes)
                    {
                        var world = Play(layout, seed, order, mode);
                        int Count(InteractionKind kind) => world.RelationshipHistory.Count(e => e.Kind == kind);
                        int rescueChoices = world.Events.Count(e => e.Text.StartsWith("Graywing recognizes"));
                        int careChoices = world.Events.Count(e => e.Text.StartsWith("Earlier care"));
                        Console.WriteLine($"{layout.Id},{seed},{order},{mode},{world.Ending},{world.SafeCount},{world.Grain}," +
                            $"{world.Injury},{Count(InteractionKind.HeardCall)},{Count(InteractionKind.OfferedHelp)}," +
                            $"{Count(InteractionKind.ArrivedByRescue)},{Count(InteractionKind.AssistedRecovery)}," +
                            $"{Count(InteractionKind.ReceivedCare)},{rescueChoices},{careChoices}");
                    }
        return 0;
    }

    internal static int Trace()
    {
        foreach (int seed in new[] { 4, 7 })
        foreach (var mode in Modes)
        {
            var world = Play(VillageLayout.Mistbell, seed, "wait", mode);
            Console.WriteLine($"=== {seed} {mode}");
            for (int index = 0; index < world.Events.Count; index++)
            {
                var entry = world.Events[index];
                Console.WriteLine($"#{index + 1} beat={entry.Tick} cell={entry.Location} {entry.Text}");
            }
            foreach (var entry in world.RelationshipHistory)
            {
                string name = world.Residents[entry.ResidentIndex].Name;
                string direction = entry.Witness == RelationshipWitness.Resident ? $"{name} -> Graywing" : $"Graywing -> {name}";
                Console.WriteLine($"Evidence #{entry.EventId}: {direction} {entry.Kind} {entry.Before}->{entry.After}");
            }
        }
        return 0;
    }

    internal static VillageWorld Play(VillageLayout layout, int seed, string order, RelationshipUse mode,
        Action<VillageWorld> onStep = null)
    {
        var world = new VillageWorld(seed, layout, null, hasRelationships: true, relationshipUse: mode);
        while (world.Ending == Ending.InProgress)
        {
            if (world.Tick == 3 && order == "ring3")
                Queue(world, Intervention.Ring, layout.Landing);
            if (world.Tick == 9 && order == "brace9")
                Queue(world, Intervention.Brace, layout.Sluice);
            world.Advance();
            onStep?.Invoke(world);
        }
        return world;
    }

    private static void Queue(VillageWorld world, Intervention kind, Cell target)
    {
        if (world.Request(1, world.Tick, kind, target) != OrderResult.Queued)
            throw new InvalidOperationException("Study order rejected.");
    }
}
