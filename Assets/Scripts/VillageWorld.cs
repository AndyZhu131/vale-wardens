using System;
using System.Collections.Generic;

namespace ValeWardens
{
    public readonly struct Cell : IEquatable<Cell>
    {
        public readonly int X, Y;
        public Cell(int x, int y) { X = x; Y = y; }
        public int Distance(Cell other) => Math.Abs(X - other.X) + Math.Abs(Y - other.Y);
        public bool Equals(Cell other) => X == other.X && Y == other.Y;
        public override bool Equals(object other) => other is Cell cell && Equals(cell);
        public override int GetHashCode() => X * 397 ^ Y;
        public override string ToString() => $"{X},{Y}";
    }

    public enum Intervention { Ring, Brace }
    public enum OrderResult { Queued, Duplicate, Conflict, Stale, Busy, Illegal, Spent, Finished }
    public enum Ending { InProgress, Victory, Evacuated, Lost }
    public enum ResidentState { Working, HeadingOut, Stranded, Carried, Safe, Missing }
    public enum ResidentRole { Miller, Ferrier, Bellkeeper }
    public enum FloodPhase { LowWater, Rising, FirstSurge, Recession, Crest, Runoff }
    public enum GoalKind { Watch, Investigate, Rescue, Deliver, Rest }

    public sealed class Resident
    {
        public string Name { get; }
        public ResidentRole Role { get; }
        public Cell Position { get; internal set; }
        public ResidentState State { get; internal set; }
        public int Grain { get; internal set; }
        public int Exposure { get; internal set; }
        public int TrustInGraywing { get; internal set; }
        public int GraywingFamiliarity { get; internal set; }
        internal int HelpOfferEvent, RescueEvent, FamiliarityEvent;
        internal bool AssistedGraywing;

        internal Resident(string name, ResidentRole role, Cell start)
        {
            Name = name;
            Role = role;
            Position = start;
        }
    }

    public readonly struct VillageEvent
    {
        public readonly int Tick;
        public readonly string Text;
        public readonly Cell? Location;

        public VillageEvent(int tick, string text, Cell? location)
        {
            Tick = tick;
            Text = text;
            Location = location;
        }
    }

    public readonly struct SeenResident
    {
        public readonly int Index;
        public readonly Cell Position;
        public readonly ResidentState State;
        public readonly int Weight, Familiarity;
        public SeenResident(int index, Cell position, ResidentState state, int weight, int familiarity)
        {
            Index = index;
            Position = position;
            State = state;
            Weight = weight;
            Familiarity = familiarity;
        }
    }

    public readonly struct GuardianView
    {
        public readonly Cell Position;
        public readonly Cell Tower, Shelter, WatchPost;
        public readonly Cell? HeardAt, DistressAt;
        public readonly IReadOnlyList<SeenResident> Nearby;
        public readonly bool Carrying, FloodWarning;
        public readonly int Stamina, Wetness, Injury, LiftCapacity;
        public readonly bool KnowsAbbeyCare;

        public GuardianView(Cell position, Cell? heardAt, Cell? distressAt, IReadOnlyList<SeenResident> nearby,
            bool carrying, bool floodWarning, int stamina, int wetness, int injury, int liftCapacity,
            Cell tower, Cell shelter, Cell watchPost, bool knowsAbbeyCare)
        {
            Position = position;
            Tower = tower;
            Shelter = shelter;
            WatchPost = watchPost;
            HeardAt = heardAt;
            DistressAt = distressAt;
            Nearby = nearby;
            Carrying = carrying;
            FloodWarning = floodWarning;
            Stamina = stamina;
            Wetness = wetness;
            Injury = injury;
            LiftCapacity = liftCapacity;
            KnowsAbbeyCare = knowsAbbeyCare;
        }
    }

    public readonly struct GuardianGoal : IEquatable<GuardianGoal>
    {
        public readonly GoalKind Kind;
        public readonly Cell Target;
        public readonly int ResidentIndex;

        public GuardianGoal(GoalKind kind, Cell target, int residentIndex = -1)
        {
            Kind = kind;
            Target = target;
            ResidentIndex = residentIndex;
        }

        public bool Equals(GuardianGoal other) =>
            Kind == other.Kind && Target.Equals(other.Target) && ResidentIndex == other.ResidentIndex;
    }

    public interface IGuardianPolicy
    {
        GuardianGoal Choose(GuardianView view);
    }

    public sealed class GuardianRules : IGuardianPolicy
    {
        public GuardianGoal Choose(GuardianView view) => Choose(view, useRelationships: true);

        internal GuardianGoal Choose(GuardianView view, bool useRelationships)
        {
            if (view.Stamina <= 2)
                return new GuardianGoal(GoalKind.Rest, view.Position);
            if (view.Carrying)
                return new GuardianGoal(GoalKind.Deliver, view.Shelter);
            SeenResident? closest = null;
            foreach (var resident in view.Nearby)
                if (resident.State == ResidentState.Stranded && resident.Weight <= view.LiftCapacity &&
                    (!closest.HasValue || PreferResident(view.Position, resident, closest.Value, useRelationships)))
                    closest = resident;
            if (closest.HasValue)
                return new GuardianGoal(GoalKind.Rescue, closest.Value.Position, closest.Value.Index);
            if (view.Injury > 0 &&
                (view.Position.Equals(view.Tower) || view.Position.Equals(view.Shelter)))
                return new GuardianGoal(GoalKind.Rest, view.Position);
            if (view.Injury >= 2)
                return new GuardianGoal(GoalKind.Rest,
                    view.Position.Distance(view.Shelter) < view.Position.Distance(view.Tower) ||
                        (useRelationships && view.KnowsAbbeyCare &&
                            view.Position.Distance(view.Shelter) <= view.Position.Distance(view.Tower) + 1)
                        ? view.Shelter : view.Tower);
            if (view.HeardAt.HasValue)
                return new GuardianGoal(GoalKind.Investigate, view.HeardAt.Value);
            if (view.DistressAt.HasValue && !view.Position.Equals(view.DistressAt.Value))
                return new GuardianGoal(GoalKind.Investigate, view.DistressAt.Value);
            return new GuardianGoal(GoalKind.Watch, view.FloodWarning ? view.WatchPost : view.Tower);
        }

        private static bool PreferResident(Cell from, SeenResident candidate, SeenResident current, bool useRelationships)
        {
            int distance = from.Distance(candidate.Position).CompareTo(from.Distance(current.Position));
            return distance < 0 || (distance == 0 && useRelationships && candidate.Familiarity > current.Familiarity);
        }
    }

    public sealed class VillageWorld
    {
        public const int Width = 13, Height = 9, Deadline = 34, GrainNeeded = 2;
        public const int MaxStamina = 14;
        public const int MaxRelationship = 3;
        private const int Sight = 2, Hearing = 9, DistressRange = 3, CueDuration = 9, ExposureLimit = 5;
        private const int PassengerWeight = 2, LiftEffort = 2;
        private static readonly GuardianRules DefaultPolicy = new GuardianRules();
        private static readonly Cell[] Neighbors =
        {
            new Cell(0, -1), new Cell(1, 0), new Cell(0, 1), new Cell(-1, 0)
        };

        private readonly struct Order : IEquatable<Order>
        {
            public readonly int Revision;
            public readonly Intervention Kind;
            public readonly Cell Target;
            public Order(int revision, Intervention kind, Cell target)
            {
                Revision = revision;
                Kind = kind;
                Target = target;
            }
            public bool Equals(Order other) =>
                Revision == other.Revision && Kind == other.Kind && Target.Equals(other.Target);
        }

        private readonly IGuardianPolicy policy;
        private readonly Resident[] residents;
        private readonly List<VillageEvent> events = new List<VillageEvent>();
        private readonly List<RelationshipEvidence> relationshipEvidence = new List<RelationshipEvidence>();
        private readonly RelationshipUse relationshipUse;
        private bool heardFen;
        private int abbeyCareEvent;
        private readonly Dictionary<int, Order> orders = new Dictionary<int, Order>();
        private Order? pending;
        private int braceUntil, cueUntil, carrying = -1;
        private Cell? cue;
        private bool warningHeard;
        private int deepWaterBeats, treatmentBeats;
        private GuardianGoal previousGoal;
        private readonly Resident miller, ferrier, bellkeeper;
        private readonly int firstSurge, recession, crest, runoff;

        public int Seed { get; }
        public VillageLayout Layout { get; }
        private Cell Tower => Layout.Tower;
        private Cell Shelter => Layout.Shelter;
        private Cell Bridge => Layout.Bridge;
        private Cell NorthBank => Layout.NorthBank;
        private Cell Mill => Layout.Mill;
        private Cell Landing => Layout.Landing;
        private Cell Sluice => Layout.Sluice;
        public int Tick { get; private set; }
        public int Source { get; private set; } = 1;
        public FloodPhase Phase { get; private set; }
        public int? AlarmTick { get; private set; }
        public int MillStock { get; private set; }
        public int SpoiledGrain { get; private set; }
        public int Stage { get; private set; } = 1;
        public int Diverted => Source - Stage;
        public bool BraceSpent { get; private set; }
        public bool BraceActive => BraceSpent && Tick < braceUntil;
        public Cell? Cue => cue;
        public bool OrderPending => pending.HasValue;
        public int Grain { get; private set; }
        public int SafeCount { get; private set; }
        public Ending Ending { get; private set; }
        public Cell Guardian { get; private set; }
        public GoalKind GuardianIntent => previousGoal.Kind;
        public int Carrying => carrying;
        public int Stamina { get; private set; } = MaxStamina;
        public int Wetness { get; private set; }
        public int Injury { get; private set; }
        public int LiftCapacity => 4 - Injury - (Wetness >= 2 ? 1 : 0);
        public IReadOnlyList<Resident> Residents { get; }
        public IReadOnlyList<VillageEvent> Events { get; }
        public IReadOnlyList<RelationshipEvidence> RelationshipHistory { get; }
        internal bool HasRelationships { get; }
        internal bool CanCheckpoint => policy is GuardianRules && relationshipUse == RelationshipUse.Both;

        internal int NextOrderId()
        {
            int id = 1;
            while (orders.ContainsKey(id)) id++;
            return id;
        }

        internal IEnumerable<(int Id, int Revision, Intervention Kind, Cell Target)> AcceptedOrders()
        {
            var accepted = new List<KeyValuePair<int, Order>>(orders);
            accepted.Sort((left, right) => left.Value.Revision.CompareTo(right.Value.Revision));
            foreach (var entry in accepted)
                yield return (entry.Key, entry.Value.Revision, entry.Value.Kind, entry.Value.Target);
        }

        public VillageWorld(int seed, IGuardianPolicy policy = null)
            : this(seed, VillageLayout.Mistbell, policy)
        {
        }

        public VillageWorld(int seed, VillageLayout layout, IGuardianPolicy policy = null)
            : this(seed, layout, policy, true, RelationshipUse.Both)
        {
        }

        internal VillageWorld(int seed, VillageLayout layout, IGuardianPolicy policy,
            bool hasRelationships, RelationshipUse relationshipUse = RelationshipUse.Both)
        {
            Seed = seed;
            Layout = layout ?? throw new ArgumentNullException(nameof(layout));
            Guardian = Tower;
            this.policy = policy ?? DefaultPolicy;
            HasRelationships = hasRelationships;
            this.relationshipUse = relationshipUse;
            uint variation = unchecked((uint)seed * 1664525u + 1013904223u) >> 16;
            firstSurge = 8 + (int)(variation % 3);
            recession = firstSurge + 6 + (int)((variation / 72) % (uint)Layout.SurgeLengthVariation);
            crest = recession + 1 + (int)((variation / 3) % 4);
            runoff = crest + 5 + (int)((variation / 12) % 3);
            MillStock = GrainNeeded + (int)((variation / 36) % 2);
            miller = new Resident("Mara", ResidentRole.Miller, Mill);
            ferrier = new Resident("Fen", ResidentRole.Ferrier, Landing);
            bellkeeper = new Resident("Ivo", ResidentRole.Bellkeeper, Layout.BellkeeperStart);
            residents = new[] { miller, ferrier, bellkeeper };
            Residents = Array.AsReadOnly(residents);
            Events = events.AsReadOnly();
            RelationshipHistory = relationshipEvidence.AsReadOnly();
            previousGoal = new GuardianGoal(GoalKind.Watch, Tower);
            Record("The village wakes below the bell. High water is coming.", Tower);
        }

        public char Terrain(Cell cell) => Layout.Terrain(cell);

        public int Depth(Cell cell) => Depth(cell, Stage, Diverted);

        private int Depth(Cell cell, int stage, int diverted)
        {
            switch (Terrain(cell))
            {
                case '~': return stage;
                case 'H': return Math.Max(0, stage - 4);
                case 'F': return Math.Max(0, stage - 1);
                case 'B':
                case 'D': return Math.Max(0, stage - 2);
                case 'l':
                case 'M': return Math.Max(0, stage - 3);
                case 'r': return Math.Max(0, diverted - 1);
                default: return 0;
            }
        }

        public OrderResult Request(int id, int revision, Intervention kind, Cell target)
        {
            var order = new Order(revision, kind, target);
            if (orders.TryGetValue(id, out var original))
                return order.Equals(original) ? OrderResult.Duplicate : OrderResult.Conflict;
            if (Ending != Ending.InProgress) return OrderResult.Finished;
            if (revision != Tick) return OrderResult.Stale;
            if (id <= 0) return OrderResult.Illegal;
            if (pending.HasValue) return OrderResult.Busy;
            switch (kind)
            {
                case Intervention.Brace:
                    if (!target.Equals(Sluice)) return OrderResult.Illegal;
                    if (BraceSpent) return OrderResult.Spent;
                    break;
                case Intervention.Ring:
                    if (!Grounded(target)) return OrderResult.Illegal;
                    break;
                default: return OrderResult.Illegal;
            }
            orders.Add(id, order);
            pending = order;
            return OrderResult.Queued;
        }

        public bool Advance()
        {
            if (Ending != Ending.InProgress) return false;
            Tick++;
            if (cue.HasValue && Tick >= cueUntil) cue = null;
            SettleOrder();
            Flow();
            WorkBell();
            foreach (var resident in residents) MoveResident(resident);
            ActGuardian();
            foreach (var resident in residents) SettleExposure(resident);
            if (Tick == Deadline) Finish();
            return true;
        }

        private void SettleOrder()
        {
            if (!pending.HasValue) return;
            var order = pending.Value;
            pending = null;
            if (order.Kind == Intervention.Brace)
            {
                BraceSpent = true;
                braceUntil = Tick + Layout.BraceDuration;
                Record("The god lifts the oak board from its rack and braces the sluice. The relief channel opens.",
                    Sluice);
                return;
            }

            if (Guardian.Distance(order.Target) <= Hearing)
            {
                cue = order.Target;
                cueUntil = Tick + CueDuration;
                Record("Graywing hears the god's bell. It marks a place to inspect.", order.Target);
            }
            else
            {
                Record("The god rings. Graywing is out of earshot.", order.Target);
            }
        }

        private void Flow()
        {
            int before = Stage;
            int priorDiverted = Diverted;
            var phase = Tick < 5 ? FloodPhase.LowWater : Tick < firstSurge ? FloodPhase.Rising :
                Tick < recession ? FloodPhase.FirstSurge : Tick < crest ? FloodPhase.Recession :
                Tick < runoff ? FloodPhase.Crest : FloodPhase.Runoff;
            if (Phase != phase)
            {
                Phase = phase;
                Record(PhaseText(phase), Bridge);
            }
            Source = phase == FloodPhase.Crest ? 4 :
                phase == FloodPhase.FirstSurge || phase == FloodPhase.Runoff ? 3 :
                phase == FloodPhase.LowWater ? 1 : 2;
            Stage = Math.Max(0, Source - (BraceActive ? Layout.DiversionCapacity : 0));
            if (BraceSpent && Tick == braceUntil)
                Record("The board washes free. The relief channel slows.", Sluice);
            if (Stage != before)
                Record($"Main river {before} → {Stage} (inflow {Source}, diverted {Diverted}).", Bridge);
            foreach (var crossing in Layout.Crossings)
                if ((Depth(crossing, before, priorDiverted) > 0) != (Depth(crossing) > 0))
                {
                    char terrain = Terrain(crossing);
                    string name = VillageLayout.CrossingName(terrain);
                    Record(Depth(crossing) > 0 ? $"Water covers the {name}. Foot passage closes."
                        : terrain == 'B' ? "The bridge deck emerges. Foot passage opens."
                        : $"The {name} emerges. Foot passage opens.", crossing);
                }
            foreach (var approach in Layout.ReliefApproaches)
                if (Depth(approach, before, priorDiverted) != Depth(approach))
                    Record(Depth(approach) > 0 ? "Diverted water covers the high causeway approach."
                        : "The high causeway approach drains.", approach);
            if (Depth(Mill) > 0 && MillStock > 0)
            {
                SpoiledGrain += MillStock;
                Record($"Floodwater spoils {MillStock} sack(s) of unmilled grain at the watermill.", Mill);
                MillStock = 0;
            }
        }

        private static string PhaseText(FloodPhase phase)
        {
            switch (phase)
            {
                case FloodPhase.Rising: return "The river begins to rise.";
                case FloodPhase.FirstSurge: return "The first surge reaches the village.";
                case FloodPhase.Recession: return "The first surge recedes. The lower crossing may reopen briefly.";
                case FloodPhase.Crest: return "The final crest reaches the low ground.";
                default: return "The crest passes. Runoff still feeds the river.";
            }
        }

        private void WorkBell()
        {
            if (bellkeeper.State != ResidentState.Working || Tick < 3) return;
            if (!bellkeeper.Position.Equals(Tower))
            {
                var step = NextStep(bellkeeper.Position, Tower, cell => Depth(cell) == 0);
                if (step.HasValue) bellkeeper.Position = step.Value;
                return;
            }
            if (Stage < 2) return;
            AlarmTick = Tick;
            warningHeard = Guardian.Distance(Tower) <= Hearing;
            bellkeeper.State = ResidentState.HeadingOut;
            Record("Ivo reads high water on the gauge and rings the abbey warning.", Tower);
        }

        private void MoveResident(Resident resident)
        {
            if (resident.State == ResidentState.Safe)
            {
                TryAssistGraywing(resident);
                return;
            }
            if (resident.State == ResidentState.Missing || resident.State == ResidentState.Carried)
                return;

            if (resident.State == ResidentState.Working && Depth(resident.Position) == 0)
            {
                if (resident.Role == ResidentRole.Bellkeeper) return;
                if (resident.Role == ResidentRole.Miller)
                {
                    if (Stage < 3 && resident.Grain < GrainNeeded && Stage > 0 && MillStock > 0)
                    {
                        MillStock--;
                        resident.Grain++;
                        Record($"{resident.Name} mills and bags grain ({resident.Grain}/{GrainNeeded}).", Mill);
                    }
                    if (Stage < 3 && (!AlarmTick.HasValue || (resident.Grain < GrainNeeded && MillStock > 0)))
                        return;
                }
                else if (Stage < 3 && (miller.Position.Distance(Landing) > Sight ||
                    miller.State == ResidentState.Safe || miller.State == ResidentState.Missing))
                {
                    // Fen waits at his post for someone he can actually see approaching.
                    return;
                }
            }

            if (resident.State == ResidentState.Working)
            {
                resident.State = ResidentState.HeadingOut;
                Record($"{resident.Name} leaves work for high ground.", resident.Position);
            }

            Cell? move = NextStep(resident.Position, Shelter, cell => Depth(cell) == 0);
            if (move.HasValue)
            {
                if (resident.State == ResidentState.Stranded)
                {
                    resident.State = ResidentState.HeadingOut;
                    Record($"A dry route reopens. {resident.Name} resumes walking.", resident.Position);
                }
                resident.Position = move.Value;
                if (resident.Position.Equals(Shelter)) ShelterResident(resident);
                return;
            }
            if (resident.State == ResidentState.Stranded) return;

            var bank = Bridge;
            Cell? approach = null;
            int shortest = int.MaxValue;
            foreach (var crossing in Layout.Crossings)
            {
                var access = new Cell(crossing.X, resident.Position.Y > crossing.Y ? crossing.Y + 1 : crossing.Y - 1);
                if (access.Equals(resident.Position))
                {
                    approach = null;
                    break;
                }
                var step = NextStep(resident.Position, access, cell => Depth(cell) == 0, out int distance);
                if (distance >= shortest) continue;
                shortest = distance;
                approach = step;
                bank = access;
            }
            if (approach.HasValue)
            {
                resident.Position = approach.Value;
                if (!resident.Position.Equals(bank)) return;
            }
            resident.State = ResidentState.Stranded;
            Record(resident.Role == ResidentRole.Ferrier
                ? $"{resident.Name} cannot reach high ground on foot and calls for help."
                : $"{resident.Name} cannot reach high ground on foot and waits for help.", resident.Position);
        }

        private void TryAssistGraywing(Resident resident)
        {
            if (!HasRelationships || (relationshipUse & RelationshipUse.Resident) == 0 ||
                resident.TrustInGraywing < 2 || resident.AssistedGraywing || carrying >= 0 ||
                !resident.Position.Equals(Guardian) || Depth(Guardian) != 0 || Stamina > MaxStamina - 3)
                return;

            resident.AssistedGraywing = true;
            Stamina += 3;
            int evidence = Record($"{resident.Name} helps Graywing recover 3 stamina after rescue #{resident.RescueEvent}.",
                Guardian);
            Relate(resident, InteractionKind.AssistedRecovery, RelationshipWitness.Graywing, evidence, 1);
        }

        private GuardianView Observe()
        {
            var nearby = new List<SeenResident>(residents.Length);
            Cell? distress = null;
            if (ferrier.State == ResidentState.Stranded && Guardian.Distance(ferrier.Position) <= DistressRange)
            {
                distress = ferrier.Position;
                if (HasRelationships && !heardFen)
                {
                    heardFen = true;
                    int evidence = Record("Graywing hears Fen's call for help nearby.", Guardian);
                    Relate(ferrier, InteractionKind.HeardCall, RelationshipWitness.Graywing, evidence, 1);
                }
            }
            bool useFamiliarity = HasRelationships && (relationshipUse & RelationshipUse.Graywing) != 0;
            for (int index = 0; index < residents.Length; index++)
            {
                var resident = residents[index];
                int distance = Guardian.Distance(resident.Position);
                if (distance <= Sight)
                    nearby.Add(new SeenResident(index, resident.Position, resident.State, PassengerWeight + resident.Grain,
                        useFamiliarity ? resident.GraywingFamiliarity : 0));
            }
            return new GuardianView(Guardian, cue, distress, nearby.AsReadOnly(), carrying >= 0, warningHeard,
                Stamina, Wetness, Injury, LiftCapacity, Tower, Shelter, NorthBank, useFamiliarity && abbeyCareEvent != 0);
        }

        private void ActGuardian()
        {
            var view = Observe();
            var goal = policy.Choose(view);
            if (!ValidGoal(view, goal))
            {
                Record("The guardian policy proposed a goal outside Graywing's available observations or actions.", Guardian);
                goal = DefaultPolicy.Choose(view);
            }
            if (HasRelationships && policy is GuardianRules && !goal.Equals(DefaultPolicy.Choose(view, false)))
            {
                if (goal.Kind == GoalKind.Rescue)
                {
                    var resident = residents[goal.ResidentIndex];
                    Record($"Graywing recognizes {resident.Name} from encounter #{resident.FamiliarityEvent} " +
                        "and picks them over an equally close rescue.", Guardian);
                }
                if (goal.Kind == GoalKind.Rest)
                    Record($"Earlier care #{abbeyCareEvent} draws Graywing to the abbey.", Guardian);
            }
            if (!goal.Equals(previousGoal))
            {
                switch (goal.Kind)
                {
                    case GoalKind.Rescue:
                        Record($"Graywing spots stranded {residents[goal.ResidentIndex].Name} and goes to help.", Guardian);
                        break;
                    case GoalKind.Investigate:
                        Record(view.HeardAt.HasValue && view.HeardAt.Value.Equals(goal.Target)
                            ? "Graywing turns to investigate the god's bell."
                            : "Graywing follows Fen's call for help.", goal.Target);
                        break;
                    case GoalKind.Watch:
                        Record(goal.Target.Equals(Tower) ? "Graywing returns to the bell tower."
                            : "Graywing heads to the north bank to watch the rising river.", goal.Target);
                        break;
                    case GoalKind.Rest:
                        Record(goal.Target.Equals(Guardian) ? "Graywing stops to catch its breath."
                            : "Graywing heads for shelter to recover.", goal.Target);
                        break;
                }
                previousGoal = goal;
            }

            bool moved = false;
            if (!Guardian.Equals(goal.Target))
            {
                var step = NextStep(Guardian, goal.Target, _ => true);
                if (step.HasValue)
                {
                    int cost = (carrying >= 0 ? 2 : 1) + (Depth(step.Value) > 0 ? 1 : 0);
                    if (Stamina >= cost)
                    {
                        Stamina -= cost;
                        Guardian = step.Value;
                        moved = true;
                    }
                }
            }
            SettleGuardianExposure();
            if (carrying >= 0)
            {
                var passenger = residents[carrying];
                passenger.Position = Guardian;
                if (Guardian.Equals(Shelter))
                {
                    carrying = -1;
                    int evidence = Record($"Graywing sets {passenger.Name} down on high ground.", Shelter);
                    if (HasRelationships)
                    {
                        passenger.RescueEvent = evidence;
                        Relate(passenger, InteractionKind.ArrivedByRescue, RelationshipWitness.Resident, evidence, 2);
                    }
                    ShelterResident(passenger);
                }
            }
            else if (goal.Kind == GoalKind.Rescue && Guardian.Equals(goal.Target) && Stamina >= LiftEffort &&
                PassengerWeight + residents[goal.ResidentIndex].Grain <= LiftCapacity)
            {
                Stamina -= LiftEffort;
                carrying = goal.ResidentIndex;
                var passenger = residents[carrying];
                passenger.State = ResidentState.Carried;
                Record($"Graywing lifts {passenger.Name} clear of the flood.", Guardian);
            }
            else if (goal.Kind == GoalKind.Investigate && Guardian.Equals(goal.Target))
            {
                Record("Graywing reaches the signal and looks around.", Guardian);
                if (cue.HasValue && cue.Value.Equals(Guardian)) cue = null;
            }

            if (carrying < 0 && goal.Kind == GoalKind.Rescue && Guardian.Equals(goal.Target))
                Record("Graywing cannot lift the load in its current condition.", Guardian);
            if (HasRelationships && carrying < 0 && goal.Kind == GoalKind.Rescue &&
                Guardian.Distance(goal.Target) <= 1)
                OfferHelp(residents[goal.ResidentIndex]);
            if (!moved && !(goal.Kind == GoalKind.Rescue && carrying >= 0))
                RestGuardian();
            else
                treatmentBeats = 0;
        }

        private void OfferHelp(Resident resident)
        {
            if (resident.HelpOfferEvent != 0) return;
            resident.HelpOfferEvent = Record($"Graywing signals to nearby {resident.Name} that it is trying to help.",
                Guardian);
            Relate(resident, InteractionKind.OfferedHelp, RelationshipWitness.Resident, resident.HelpOfferEvent, 1);
        }

        private void Relate(Resident resident, InteractionKind kind, RelationshipWitness witness, int eventId, int amount)
        {
            bool graywing = witness == RelationshipWitness.Graywing;
            int before = graywing ? resident.GraywingFamiliarity : resident.TrustInGraywing;
            int after = Math.Min(MaxRelationship, before + amount);
            if (graywing)
            {
                resident.GraywingFamiliarity = after;
                if (after > before) resident.FamiliarityEvent = eventId;
            }
            else resident.TrustInGraywing = after;
            relationshipEvidence.Add(new RelationshipEvidence(eventId, Tick, Array.IndexOf(residents, resident),
                witness, kind, before, after));
        }

        private void SettleGuardianExposure()
        {
            int depth = Depth(Guardian);
            Wetness = depth > 0 ? Math.Min(Wetness + 1, 3) : Math.Max(Wetness - 1, 0);
            deepWaterBeats = depth >= 2 ? deepWaterBeats + 1 : 0;
            if (deepWaterBeats < 2 || Injury == 2) return;
            deepWaterBeats = 0;
            Injury++;
            Record("Deep water injures Graywing. It can lift less weight.", Guardian);
        }

        private void RestGuardian()
        {
            Stamina = Math.Min(MaxStamina, Stamina + (Depth(Guardian) == 0 ? 3 : 1));
            bool atTower = Guardian.Equals(Tower);
            bool treated = Guardian.Equals(Shelter) && bellkeeper.State == ResidentState.Safe;
            if (Injury == 0 || (!atTower && !treated))
            {
                treatmentBeats = 0;
                return;
            }
            if (++treatmentBeats < 2) return;
            treatmentBeats = 0;
            Injury--;
            int evidence = Record(treated ? "Ivo tends Graywing's injury at the abbey."
                : "Graywing recovers from an injury while resting at the tower.", Guardian);
            if (HasRelationships && treated)
            {
                abbeyCareEvent = evidence;
                Relate(bellkeeper, InteractionKind.ReceivedCare, RelationshipWitness.Graywing, evidence, 1);
            }
        }

        private bool ValidGoal(GuardianView view, GuardianGoal goal)
        {
            if (goal.Kind == GoalKind.Rest)
                return goal.Target.Equals(view.Position) || (!view.Carrying &&
                    (goal.Target.Equals(Tower) || goal.Target.Equals(Shelter)));
            if (view.Carrying)
                return goal.Kind == GoalKind.Deliver && goal.Target.Equals(Shelter);
            switch (goal.Kind)
            {
                case GoalKind.Watch:
                    return goal.Target.Equals(Tower) || (view.FloodWarning && goal.Target.Equals(NorthBank));
                case GoalKind.Investigate:
                    return (view.HeardAt.HasValue && goal.Target.Equals(view.HeardAt.Value)) ||
                        (view.DistressAt.HasValue && goal.Target.Equals(view.DistressAt.Value));
                case GoalKind.Rescue:
                    foreach (var resident in view.Nearby)
                        if (resident.Index == goal.ResidentIndex && resident.State == ResidentState.Stranded &&
                            resident.Weight <= view.LiftCapacity && resident.Position.Equals(goal.Target)) return true;
                    return false;
                default: return false;
            }
        }

        private void SettleExposure(Resident resident)
        {
            if (resident.State != ResidentState.Stranded && resident.State != ResidentState.HeadingOut) return;
            if (Depth(resident.Position) == 0) return;
            resident.Exposure++;
            if (resident.Exposure == 1)
                Record($"Floodwater reaches {resident.Name}. Graywing can lift a stranded resident.", resident.Position);
            if (resident.Exposure < ExposureLimit) return;
            resident.State = ResidentState.Missing;
            resident.Grain = 0;
            Record($"{resident.Name} is swept away. Their belongings go with them.", resident.Position);
        }

        private void ShelterResident(Resident resident)
        {
            resident.State = ResidentState.Safe;
            SafeCount++;
            Grain += resident.Grain;
            Record($"{resident.Name} reaches shelter and deposits {resident.Grain} grain.", Shelter);
            resident.Grain = 0;
        }

        private void Finish()
        {
            Ending = SafeCount == residents.Length && Grain >= GrainNeeded ? Ending.Victory
                : SafeCount >= 2 ? Ending.Evacuated : Ending.Lost;
            Record($"The watch ends: {SafeCount}/{residents.Length} sheltered, {Grain}/{GrainNeeded} grain. " +
                $"Graywing injuries: {Injury}.", Shelter);
        }

        private bool Grounded(Cell cell) => Terrain(cell) != '#' && Terrain(cell) != '~';

        private Cell? NextStep(Cell start, Cell target, Func<Cell, bool> enter) => NextStep(start, target, enter, out _);

        private Cell? NextStep(Cell start, Cell target, Func<Cell, bool> enter, out int distance)
        {
            distance = int.MaxValue;
            if (start.Equals(target)) return null;
            var first = new Cell?[Width, Height];
            var queue = new Queue<(Cell Point, int Steps)>();
            first[start.X, start.Y] = start;
            queue.Enqueue((start, 0));
            while (queue.Count > 0)
            {
                var (point, steps) = queue.Dequeue();
                foreach (var offset in Neighbors)
                {
                    var next = new Cell(point.X + offset.X, point.Y + offset.Y);
                    if (!Grounded(next) || first[next.X, next.Y].HasValue || !enter(next)) continue;
                    var initial = point.Equals(start) ? next : first[point.X, point.Y].Value;
                    if (next.Equals(target))
                    {
                        distance = steps + 1;
                        return initial;
                    }
                    first[next.X, next.Y] = initial;
                    queue.Enqueue((next, steps + 1));
                }
            }
            return null;
        }

        private int Record(string text, Cell? location)
        {
            events.Add(new VillageEvent(Tick, text, location));
            return events.Count;
        }
    }

    public sealed class VillageClock
    {
        public const double SecondsPerTick = 1.35;
        public VillageWorld World { get; }
        public bool Playing { get; private set; }
        public int Speed { get; private set; } = 1;
        private double elapsed;

        public VillageClock(VillageWorld world) { World = world; }
        public void Play() { Playing = World.Ending == Ending.InProgress; }
        public void Pause() { Playing = false; elapsed = 0; }
        public void ToggleSpeed() { Speed = Speed == 1 ? 2 : 1; }
        public bool Step() { Pause(); return World.Advance(); }

        public void Update(double seconds)
        {
            if (!Playing || seconds <= 0 || double.IsNaN(seconds)) return;
            // A suspended window must not fast-forward the world on return.
            elapsed += Math.Min(seconds, SecondsPerTick) * Speed;
            if (elapsed < SecondsPerTick) return;
            elapsed = Math.Min(elapsed - SecondsPerTick, SecondsPerTick / 2);
            World.Advance();
            if (World.Ending != Ending.InProgress) Pause();
        }
    }
}
