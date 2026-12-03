using System;
using System.IO;
using System.Linq;
using ValeWardens;
using static Program;

internal static class RelationshipChecks
{
    private static VillageWorld Watch(RelationshipUse mode = RelationshipUse.Both) =>
        new VillageWorld(4, VillageLayout.Mistbell, null, hasRelationships: true, relationshipUse: mode);

    internal static void Evidence()
    {
        var silent = new VillageWorld(7, VillageLayout.Mistbell, new StayAtTower());
        silent.Request(1, 0, Intervention.Ring, silent.Layout.Landing);
        while (silent.Advance()) { }
        Require(silent.Events.Any(e => e.Text.Contains("calls for help")) && silent.RelationshipHistory.Count == 0,
            "distant distress, not helping, and a player's bell cannot create relationship evidence");

        var world = RelationshipSurvey.Play(VillageLayout.Mistbell, 4, "wait", RelationshipUse.Both);
        var evidence = world.RelationshipHistory;
        Require(evidence.Count(e => e.Kind == InteractionKind.HeardCall) == 1, "ongoing distress credited once");
        Require(evidence.Count(e => e.Kind == InteractionKind.OfferedHelp) == 1, "adjacent offer credited once");
        Require(evidence.Select(e => e.EventId).Distinct().Count() == evidence.Count, "one update per evidence receipt");
        int[,] state = new int[world.Residents.Count, 2];
        foreach (var item in evidence)
        {
            var entry = world.Events[item.EventId - 1];
            int witness = (int)item.Witness;
            Require(entry.Tick == item.Tick && item.Before == state[item.ResidentIndex, witness], "chronology and identity");
            Require(item.After >= item.Before && item.After <= VillageWorld.MaxRelationship, "bounded");
            state[item.ResidentIndex, witness] = item.After;
        }
        Require(world.Residents[1].TrustInGraywing == VillageWorld.MaxRelationship &&
            world.Residents[0].TrustInGraywing == 0 && world.Residents[2].TrustInGraywing == 0,
            "only the actual rescue beneficiary reaches the trust cap");
        Require(world.Residents[1].GraywingFamiliarity == 2 && state[1, 1] == 2,
            "heard call and later aid are separate witnessed events");
    }

    private sealed class StayAtTower : IGuardianPolicy
    {
        public GuardianGoal Choose(GuardianView view) => new GuardianGoal(GoalKind.Watch, view.Tower);
    }

    internal static void GuardianChoice()
    {
        var social = Watch();
        var without = Watch(RelationshipUse.Resident);
        for (int i = 0; i < 12; i++) { social.Advance(); without.Advance(); }
        Require(Fingerprint(social) == Fingerprint(without), "same world, actions and recorded memories before the choice");
        var receipt = social.RelationshipHistory.Single(e => e.Kind == InteractionKind.HeardCall);
        Require(receipt.ResidentIndex == 1 && receipt.Witness == RelationshipWitness.Graywing, "Graywing heard Fen");
        social.Advance();
        without.Advance();
        Require(social.Events.Any(e => e.Tick == 13 && e.Text.Contains($"Fen from encounter #{receipt.EventId}")) &&
            without.Events.Any(e => e.Tick == 13 && e.Text.Contains("spots stranded Mara")), "same-distance rescue differs");
        social.Advance();
        without.Advance();
        Require(social.Carrying == 1 && without.Carrying == 0, "choice caused a different person to be lifted");

        var tight = RelationshipSurvey.Play(VillageLayout.Mistbell, 7, "wait", RelationshipUse.Both);
        var neutral = RelationshipSurvey.Play(VillageLayout.Mistbell, 7, "wait", RelationshipUse.Resident);
        Require(tight.SafeCount == neutral.SafeCount && tight.Grain == 0 && neutral.Grain == 2,
            "favoring the caller can sacrifice grain rather than becoming a free bonus");
    }

    internal static void ResidentChoice()
    {
        var social = Watch();
        var without = Watch(RelationshipUse.Graywing);
        bool observed = false;
        while (social.Ending == Ending.InProgress)
        {
            Require(Fingerprint(social) == Fingerprint(without), "same state and heard or witnessed acts before reciprocation");
            social.Advance();
            without.Advance();
            if (!social.RelationshipHistory.Any(e => e.Kind == InteractionKind.AssistedRecovery)) continue;
            var helped = social.RelationshipHistory.Single(e => e.Kind == InteractionKind.AssistedRecovery);
            var rescued = social.RelationshipHistory.Single(e => e.Kind == InteractionKind.ArrivedByRescue);
            Require(helped.ResidentIndex == rescued.ResidentIndex && helped.Tick > rescued.Tick &&
                social.Events[helped.EventId - 1].Text.Contains($"after rescue #{rescued.EventId}"), "actual reciprocal action links to the rescue");
            Require(!without.RelationshipHistory.Any(e => e.Kind == InteractionKind.AssistedRecovery) &&
                without.Residents[helped.ResidentIndex].TrustInGraywing == social.Residents[helped.ResidentIndex].TrustInGraywing,
                "only reading the resident's trust changes");
            Require(social.Stamina > without.Stamina, "assistance changes physical effort");
            observed = true;
            break;
        }
        Require(observed, "reciprocal action occurs in an ordinary watch");
        while (social.Advance()) { }
        Require(social.RelationshipHistory.Count(e => e.Kind == InteractionKind.AssistedRecovery) == 1,
            "standing near the same resident cannot recharge indefinitely");
    }

    internal static void CareChoice()
    {
        var rules = new GuardianRules();
        var layout = VillageLayout.Mistbell;
        var position = new Cell(6, 2); // The abbey is one step farther than the tower by the card's metric.
        GuardianView View(bool knowsCare) => new GuardianView(position, null, null, Array.Empty<SeenResident>(),
            false, true, 8, 0, 2, 2, layout.Tower, layout.Shelter, layout.NorthBank, knowsCare);
        Require(rules.Choose(View(false)).Target.Equals(layout.Tower) &&
            rules.Choose(View(true)).Target.Equals(layout.Shelter), "the same injury and options use a past care fact");
    }

    internal static void Persist()
    {
        var world = Watch();
        while (!world.RelationshipHistory.Any(e => e.Kind == InteractionKind.AssistedRecovery) && world.Advance()) { }
        Require(world.Ending == Ending.InProgress, "checkpoint follows a real witnessed rescue and reciprocal aid");
        int revision = world.Tick;
        Require(world.Request(37, revision, Intervention.Ring, world.Layout.Bridge) == OrderResult.Queued, "pending bell");
        using var buffer = new StringWriter();
        VillageCheckpoint.Write(buffer, world);
        var restored = VillageCheckpoint.Read(new StringReader(buffer.ToString()));
        Require(Fingerprint(restored) == Fingerprint(world), "seed and accepted orders reconstruct the evidence");
        var held = new VillageClock(restored);
        held.Update(100);
        Require(Fingerprint(restored) == Fingerprint(world), "pause has no relationship side effects");
        Require(restored.Request(37, revision, Intervention.Ring, world.Layout.Bridge) == OrderResult.Duplicate,
            "no duplicate order at resume");
        while (world.Advance()) Require(restored.Advance() && Fingerprint(restored) == Fingerprint(world), "same future frame");
        Require(restored.RelationshipHistory.Count(e => e.Kind == InteractionKind.AssistedRecovery) == 1,
            "restored history and continuation count one actual aid");

        const string old = "Vale Wardens Flood Watch 2\nmistbell\n4 13\n";
        var classic = VillageCheckpoint.Read(new StringReader(old));
        Require(!classic.HasRelationships && classic.RelationshipHistory.Count == 0 &&
            classic.Events.Any(e => e.Tick == 13 && e.Text.Contains("spots stranded Mara")), "V2 uses its original rules");
    }

    internal static void SaveSelection()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "migration-" + Guid.NewGuid().ToString("N"));
        string v1 = Path.Combine(directory, "flood-watch.v1");
        string v2 = Path.Combine(directory, "flood-watch.v2");
        string v3 = Path.Combine(directory, VillageCheckpoint.CurrentFileName);
        const string oldest = "Vale Wardens Flood Watch 1\n4 12\n";
        const string oldMap = "Vale Wardens Flood Watch 2\nstonecut\n7 3\n";
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(v1, oldest);
            Require(VillageCheckpoint.LoadLatest(directory).Tick == 12, "V1 fallback");
            File.WriteAllText(v2, oldMap);
            var legacy = VillageCheckpoint.LoadLatest(directory);
            Require(legacy.Layout == VillageLayout.Stonecut && !legacy.HasRelationships && legacy.Tick == 3, "V2 before V1");
            VillageCheckpoint.Save(v3, legacy);
            Require(Fingerprint(VillageCheckpoint.LoadLatest(directory)) == Fingerprint(legacy), "V3 retains classic behavior");
            Require(File.ReadAllText(v1) == oldest && File.ReadAllText(v2) == oldMap, "older saves remain byte-for-byte");
            File.WriteAllText(v3, "invalid");
            try
            {
                VillageCheckpoint.LoadLatest(directory);
                throw new InvalidOperationException("corrupt new save silently fell back to an old watch");
            }
            catch (InvalidDataException) { }
        }
        finally
        {
            File.Delete(v3);
            File.Delete(v2);
            File.Delete(v1);
            Directory.Delete(directory);
        }
    }
}
