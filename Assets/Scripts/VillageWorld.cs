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
    public enum GoalKind { Watch, Investigate, Rescue, Deliver }

    public sealed class Resident
    {
        public string Name { get; }
        public Cell Position { get; internal set; }
        public ResidentState State { get; internal set; }
        public int Grain { get; internal set; }
        public int Exposure { get; internal set; }
        internal readonly int Departure;
        internal readonly bool Mills;

        internal Resident(string name, Cell start, int departure, bool mills = false)
        {
            Name = name;
            Position = start;
            Departure = departure;
            Mills = mills;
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
        public SeenResident(int index, Cell position, ResidentState state)
        {
            Index = index;
            Position = position;
            State = state;
        }
    }

    public readonly struct GuardianView
    {
        public readonly Cell Position;
        public readonly Cell? HeardAt;
        public readonly IReadOnlyList<SeenResident> Nearby;
        public readonly bool Carrying, FloodWarning;

        public GuardianView(Cell position, Cell? heardAt, IReadOnlyList<SeenResident> nearby,
            bool carrying, bool floodWarning)
        {
            Position = position;
            HeardAt = heardAt;
            Nearby = nearby;
            Carrying = carrying;
            FloodWarning = floodWarning;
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
        public GuardianGoal Choose(GuardianView view)
        {
            if (view.Carrying)
                return new GuardianGoal(GoalKind.Deliver, VillageWorld.Shelter);
            foreach (var resident in view.Nearby)
                if (resident.State == ResidentState.Stranded)
                    return new GuardianGoal(GoalKind.Rescue, resident.Position, resident.Index);
            if (view.HeardAt.HasValue)
                return new GuardianGoal(GoalKind.Investigate, view.HeardAt.Value);
            return new GuardianGoal(GoalKind.Watch, view.FloodWarning ? VillageWorld.NorthBank : VillageWorld.Tower);
        }
    }

    public sealed class VillageWorld
    {
        private static readonly string[] Ground =
        {
            "#############",
            "#....T..S...#",
            "#..#........#",
            "#.V....l....#",
            "~~~~~~~B~~~~~",
            "#..M.lll....#",
            "#..l...D....#",
            "#...........#",
            "#############"
        };

        public const int Width = 13, Height = 9, Deadline = 26, GrainNeeded = 2;
        public const int WarningTick = 5, BraceDuration = 7;
        public static readonly Cell Tower = new Cell(5, 1);
        public static readonly Cell Shelter = new Cell(8, 1);
        public static readonly Cell Bridge = new Cell(7, 4);
        public static readonly Cell NorthBank = new Cell(7, 3);
        public static readonly Cell Mill = new Cell(3, 5);
        public static readonly Cell Landing = new Cell(7, 6);
        public static readonly Cell Sluice = new Cell(2, 3);
        public static readonly Cell PlankRack = new Cell(1, 3);
        private const int Sight = 2, Hearing = 9, CueDuration = 9, ExposureLimit = 5;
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
        private readonly Dictionary<int, Order> orders = new Dictionary<int, Order>();
        private Order? pending;
        private int braceUntil, cueUntil, carrying = -1;
        private Cell? cue;
        private GuardianGoal previousGoal;
        private readonly int crest;

        public int Seed { get; }
        public int Tick { get; private set; }
        public int Source { get; private set; } = 1;
        public int Stage { get; private set; } = 1;
        public int Diverted => Source - Stage;
        public bool BraceSpent { get; private set; }
        public bool BraceActive => BraceSpent && Tick < braceUntil;
        public Cell? Cue => cue;
        public bool OrderPending => pending.HasValue;
        public int Grain { get; private set; }
        public int SafeCount { get; private set; }
        public Ending Ending { get; private set; }
        public Cell Guardian { get; private set; } = Tower;
        public GoalKind GuardianIntent => previousGoal.Kind;
        public int Carrying => carrying;
        public IReadOnlyList<Resident> Residents { get; }
        public IReadOnlyList<VillageEvent> Events { get; }

        public VillageWorld(int seed, IGuardianPolicy policy = null)
        {
            Seed = seed;
            this.policy = policy ?? new GuardianRules();
            uint variation = unchecked((uint)seed * 1664525u + 1013904223u) >> 16;
            crest = 18 + (int)(variation % 3);
            residents = new[]
            {
                new Resident("Mara", Mill, 7, true),
                new Resident("Fen", Landing, 10 + (int)(variation % 2)),
                new Resident("Ivo", new Cell(10, 2), 5)
            };
            Residents = Array.AsReadOnly(residents);
            Events = events.AsReadOnly();
            previousGoal = new GuardianGoal(GoalKind.Watch, Tower);
            Record("The village wakes below the bell. High water is coming.", Tower);
        }

        public static char Terrain(Cell cell) =>
            cell.X >= 0 && cell.X < Width && cell.Y >= 0 && cell.Y < Height ? Ground[cell.Y][cell.X] : '#';

        public int Depth(Cell cell)
        {
            switch (Terrain(cell))
            {
                case '~': return Stage;
                case 'B':
                case 'D': return Math.Max(0, Stage - 2);
                case 'l':
                case 'M': return Math.Max(0, Stage - 3);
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
            foreach (var resident in residents) MoveResident(resident);
            ActGuardian();
            foreach (var resident in residents) SettleExposure(resident);
            if (Tick == Deadline || SafeCount == residents.Length) Finish();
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
                braceUntil = Tick + BraceDuration;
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
            Source = Tick < WarningTick ? 1 : Tick < 11 ? 2 : Tick < crest ? 3 : Tick < crest + 5 ? 4 : 3;
            Stage = Math.Max(0, Source - (BraceActive ? 2 : 0));
            if (Tick == WarningTick) Record("The abbey bell warns of rising water.", Tower);
            if (BraceSpent && Tick == braceUntil)
                Record("The board washes free. The relief channel slows.", Sluice);
            if (Stage != before)
            {
                Record($"Main river {before} → {Stage} (inflow {Source}, diverted {Diverted}).", Bridge);
                if ((before > 2) != (Stage > 2))
                    Record(Stage > 2 ? "Water covers the low bridge. Foot passage closes."
                        : "The bridge deck emerges. Foot passage opens.", Bridge);
            }
        }

        private void MoveResident(Resident resident)
        {
            if (resident.State == ResidentState.Safe || resident.State == ResidentState.Missing ||
                resident.State == ResidentState.Carried)
                return;

            if (Tick < resident.Departure && Depth(resident.Position) == 0)
            {
                if (resident.Mills && Stage > 0 && resident.Grain < GrainNeeded)
                {
                    resident.Grain++;
                    Record($"{resident.Name} mills and bags grain ({resident.Grain}/{GrainNeeded}).", Mill);
                }
                return;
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

            // Walk to the last dry bank while the crossing can still be inspected on foot.
            var bank = new Cell(Bridge.X, resident.Position.Y > Bridge.Y ? Bridge.Y + 1 : Bridge.Y - 1);
            Cell? approach = NextStep(resident.Position, bank, cell => Depth(cell) == 0);
            if (approach.HasValue) resident.Position = approach.Value;
            resident.State = ResidentState.Stranded;
            Record($"{resident.Name} cannot reach high ground on foot and calls for help.", resident.Position);
        }

        private GuardianView Observe()
        {
            var nearby = new List<SeenResident>(residents.Length);
            for (int index = 0; index < residents.Length; index++)
            {
                var resident = residents[index];
                if (Guardian.Distance(resident.Position) <= Sight)
                    nearby.Add(new SeenResident(index, resident.Position, resident.State));
            }
            return new GuardianView(Guardian, cue, nearby.AsReadOnly(), carrying >= 0, Tick >= WarningTick);
        }

        private void ActGuardian()
        {
            var view = Observe();
            var goal = policy.Choose(view);
            if (!ValidGoal(view, goal))
                goal = new GuardianRules().Choose(view);
            if (!goal.Equals(previousGoal))
            {
                switch (goal.Kind)
                {
                    case GoalKind.Rescue:
                        Record($"Graywing spots stranded {residents[goal.ResidentIndex].Name} and goes to help.", Guardian);
                        break;
                    case GoalKind.Investigate:
                        Record("Graywing turns to investigate the bell.", goal.Target);
                        break;
                    case GoalKind.Watch:
                        Record(goal.Target.Equals(Tower) ? "Graywing returns to the bell tower."
                            : "Graywing heads to the north bank to watch the rising river.", goal.Target);
                        break;
                }
                previousGoal = goal;
            }

            if (!Guardian.Equals(goal.Target))
            {
                var step = NextStep(Guardian, goal.Target, _ => true);
                if (step.HasValue) Guardian = step.Value;
            }
            if (carrying >= 0)
            {
                var passenger = residents[carrying];
                passenger.Position = Guardian;
                if (Guardian.Equals(Shelter))
                {
                    carrying = -1;
                    Record($"Graywing sets {passenger.Name} down on high ground.", Shelter);
                    ShelterResident(passenger);
                }
            }
            else if (goal.Kind == GoalKind.Rescue && Guardian.Equals(goal.Target))
            {
                carrying = goal.ResidentIndex;
                var passenger = residents[carrying];
                passenger.State = ResidentState.Carried;
                Record($"Graywing lifts {passenger.Name} clear of the flood.", Guardian);
            }
            else if (goal.Kind == GoalKind.Investigate && Guardian.Equals(goal.Target))
            {
                Record("Graywing reaches the signal and looks around.", Guardian);
                cue = null;
            }
        }

        private static bool ValidGoal(GuardianView view, GuardianGoal goal)
        {
            if (view.Carrying)
                return goal.Kind == GoalKind.Deliver && goal.Target.Equals(Shelter);
            switch (goal.Kind)
            {
                case GoalKind.Watch:
                    return goal.Target.Equals(Tower) || (view.FloodWarning && goal.Target.Equals(NorthBank));
                case GoalKind.Investigate:
                    return view.HeardAt.HasValue && goal.Target.Equals(view.HeardAt.Value);
                case GoalKind.Rescue:
                    foreach (var resident in view.Nearby)
                        if (resident.Index == goal.ResidentIndex && resident.State == ResidentState.Stranded &&
                            resident.Position.Equals(goal.Target)) return true;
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
            Record($"The watch ends: {SafeCount}/{residents.Length} sheltered, {Grain}/{GrainNeeded} grain.", Shelter);
        }

        private static bool Grounded(Cell cell) => Terrain(cell) != '#' && Terrain(cell) != '~';

        private static Cell? NextStep(Cell start, Cell target, Func<Cell, bool> enter)
        {
            if (start.Equals(target)) return null;
            var first = new Cell?[Width, Height];
            var queue = new Queue<Cell>();
            first[start.X, start.Y] = start;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var point = queue.Dequeue();
                foreach (var offset in Neighbors)
                {
                    var next = new Cell(point.X + offset.X, point.Y + offset.Y);
                    if (!Grounded(next) || first[next.X, next.Y].HasValue || !enter(next)) continue;
                    var initial = point.Equals(start) ? next : first[point.X, point.Y].Value;
                    if (next.Equals(target)) return initial;
                    first[next.X, next.Y] = initial;
                    queue.Enqueue(next);
                }
            }
            return null;
        }

        private void Record(string text, Cell? location) => events.Add(new VillageEvent(Tick, text, location));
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
