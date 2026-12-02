using System;

namespace ValeWardens
{
    public enum RelationshipWitness { Resident, Graywing }
    public enum InteractionKind { HeardCall, OfferedHelp, ArrivedByRescue, AssistedRecovery, ReceivedCare }

    public readonly struct RelationshipEvidence
    {
        public readonly int EventId, Tick, ResidentIndex, Before, After;
        public readonly RelationshipWitness Witness;
        public readonly InteractionKind Kind;

        internal RelationshipEvidence(int eventId, int tick, int residentIndex, RelationshipWitness witness,
            InteractionKind kind, int before, int after)
        {
            EventId = eventId;
            Tick = tick;
            ResidentIndex = residentIndex;
            Witness = witness;
            Kind = kind;
            Before = before;
            After = after;
        }
    }

    [Flags]
    internal enum RelationshipUse
    {
        Neither = 0,
        Resident = 1,
        Graywing = 2,
        Both = Resident | Graywing
    }
}
