using System;
using System.Collections.Generic;
using System.IO;

namespace ValeWardens.Region
{
    public sealed partial class RegionVillage
    {
        public const int Days = 5, BeatsPerDay = 12, Deadline = Days * BeatsPerDay;
        public const int SeasonDays = 12, SeasonDeadline = SeasonDays * BeatsPerDay;
        public const int ReadinessDay = 4, FirstColdEnd = 6, FinalColdStart = 10;
        public const int FoodReserveTarget = 3, HeatReserveTarget = 4;
        public const int InitialFood = 2, InitialWood = 1, Capacity = 2, LiftLimit = 4, MaxStamina = 8;
        private const int RelationshipLimit = 3, BuilderIndex = 2;
        private readonly Worker[] workers = { new Worker("Mara"), new Worker("Fen"), new Worker("Ivo") };
        private readonly List<RegionEvent> events = new List<RegionEvent>();
        private readonly List<EmotionChange> emotionChanges = new List<EmotionChange>();
        private readonly List<VillageDusk> dusks = new List<VillageDusk>();
        private readonly HashSet<int> appraisedEvents = new HashSet<int>();
        private readonly IRegionGuardianPolicy policy;
        private readonly RelationshipUse use;
        private RegionOrder? pending;
        private Place? request;
        private int requestUntil, lastRequestDay, requestEvidence, screened = -1, screenEvent;
        private int familiarDeparture = -1;
        private int farmSupply, forageSupply, woodSupply;
        private bool gusts, cold;
        private int projectStartEvent, lastWorkDay, workToday;

        public RegionVillage(int seed) : this(seed, null, RelationshipUse.Both) { }

        public RegionVillage(int seed, EmotionWeights weights) : this(seed, null, RelationshipUse.Both, weights) { }

        public RegionVillage(int seed, RegionScenario scenario) : this(seed, null, RelationshipUse.Both, scenario: scenario) { }

        internal RegionVillage(int seed, IRegionGuardianPolicy policy, RelationshipUse use = RelationshipUse.Both,
            EmotionWeights? weights = null, RegionScenario scenario = RegionScenario.Watch)
        {
            EndBeat = DeadlineFor(scenario);
            Scenario = scenario;
            Seed = seed;
            this.policy = policy ?? new RegionGuardianRules();
            this.use = use;
            EmotionModel = weights;
            Guardian.Site = Place.Den;
            Workers = Array.AsReadOnly(workers);
            Events = events.AsReadOnly();
            EmotionChanges = emotionChanges.AsReadOnly();
            Dusks = dusks.AsReadOnly();
            Tasks = tasks.AsReadOnly();
        }

        public int Seed { get; }
        public RegionScenario Scenario { get; }
        public int EndBeat { get; }
        public int Beat { get; private set; }
        public int Day => Beat == 0 ? 1 : (Beat - 1) / BeatsPerDay + 1;
        public Priority Priority { get; private set; }
        public IReadOnlyList<Worker> Workers { get; }
        public IReadOnlyList<RegionEvent> Events { get; }
        public EmotionWeights? EmotionModel { get; }
        public IReadOnlyList<EmotionChange> EmotionChanges { get; }
        public Traveller Guardian { get; } = new Traveller();
        public int Stamina { get; private set; } = MaxStamina;
        public int Passenger { get; private set; } = -1;
        public int Food { get; private set; } = InitialFood;
        public int Wood { get; private set; } = InitialWood;
        public int HarvestedFood { get; private set; }
        public int HarvestedWood { get; private set; }
        public int Eaten { get; private set; }
        public int Burned { get; private set; }
        public int LostFood { get; private set; }
        public int LostWood { get; private set; }
        public int UnfedMeals { get; private set; }
        public int Injuries { get; private set; }
        public int Survivors { get; private set; } = 3;
        public IReadOnlyList<VillageDusk> Dusks { get; }
        public VillageProject? ActiveProject { get; private set; }
        public int ProjectWork { get; private set; }
        public bool GranaryBuilt { get; private set; }
        public bool HearthBuilt { get; private set; }
        public int InvestedFood { get; private set; }
        public int InvestedWood { get; private set; }
        public int SpoiledFood { get; private set; }
        public int ColdExposures { get; private set; }
        public int FinalWarmEvenings { get; private set; }
        public bool BankedHeat { get; private set; }
        public int FoodStorage => GranaryBuilt ? (PreservationLearned ? 12 : 10) : 5;
        public int HeatReserve => Wood * (HearthBuilt ? 2 : 1) + (BankedHeat ? 1 : 0);
        public bool Complete => Beat == EndBeat;
        private bool IsSeason => Scenario != RegionScenario.Watch;
        public bool Stable => Complete && (IsSeason
            ? Dusks[SeasonDays - 1].Ready && (GranaryBuilt || HearthBuilt) &&
                FinalWarmEvenings == SeasonDays - FinalColdStart + 1
            : Survivors == workers.Length && Food >= workers.Length);

        internal static int DeadlineFor(RegionScenario scenario)
        {
            switch (scenario)
            {
                case RegionScenario.Watch: return Deadline;
                case RegionScenario.Season:
                case RegionScenario.TaskSeason: return SeasonDeadline;
                default: throw new ArgumentOutOfRangeException(nameof(scenario));
            }
        }

        public bool ColdOn(int day)
        {
            if (day < 1 || day > EndBeat / BeatsPerDay) throw new ArgumentOutOfRangeException(nameof(day));
            return Draw(day, 0, 5) == 0 || (IsSeason &&
                (day == ReadinessDay + 1 || day == FirstColdEnd || day >= FinalColdStart));
        }

        public static int TravelTime(Place origin, Place target)
        {
            if (origin == target) return 0;
            if (origin != Place.Village && target != Place.Village) return 0;
            switch (origin == Place.Village ? target : origin)
            {
                case Place.Farm:
                case Place.Den: return 2;
                case Place.Forest: return 3;
                default: return 0;
            }
        }

        public bool Queue(RegionOrder order) => Queue(order, out _);

        public bool Queue(RegionOrder order, out string rejection)
        {
            rejection = OrderRejection(order);
            if (rejection != null) return false;
            pending = order;
            return true;
        }

        private string OrderRejection(RegionOrder order)
        {
            if (Complete) return "The watch has ended.";
            if (order.Beat != Beat) return "The order must use the current decision beat.";
            if (pending.HasValue) return "An order is already queued for this beat.";
            if (order.Argument != 0 && order.Kind != OrderKind.Role && order.Kind != OrderKind.Rank)
                return "Unexpected order argument.";
            if (UsesTasks && order.Kind >= OrderKind.Build) return TaskOrderRejection(order);
            switch (order.Kind)
            {
                case OrderKind.Priority:
                    return order.Value >= 0 && order.Value <= (int)Priority.Fuel ? null : "Unknown village priority.";
                case OrderKind.RequestVisit:
                    if (order.Value <= (int)Place.Village || order.Value > (int)Place.Den) return "Choose Farm, Forest or Den.";
                    return lastRequestDay == Beat / BeatsPerDay + 1 ? "Today's visit request has already been posted." : null;
                case OrderKind.Build:
                    if (Scenario != RegionScenario.Season) return "Construction requires the village season.";
                    if (order.Value < (int)VillageProject.Granary || order.Value > (int)VillageProject.Hearth)
                        return "Unknown village project.";
                    var project = (VillageProject)order.Value;
                    if (project == VillageProject.Granary ? GranaryBuilt : HearthBuilt) return $"{project} is already built.";
                    if (ActiveProject.HasValue) return $"{ActiveProject} is already underway.";
                    var plan = ProjectPlan.For(project);
                    return Food >= plan.Food && Wood >= plan.Wood
                        ? null : $"{project} requires {plan.Food} stored food and {plan.Wood} stored wood.";
                default: return "Unknown region order.";
            }
        }

        public bool Advance()
        {
            if (Complete) return false;
            Beat++;
            if ((Beat - 1) % BeatsPerDay == 0) Dawn();
            SettleOrder();
            bool guardianBusy = MoveGuardian();
            familiarDeparture = -1;
            for (int index = 0; index < workers.Length; index++)
            {
                var worker = workers[index];
                if (!worker.Alive || worker.Carried || MoveTraveller(worker.Travel, worker.Name)) continue;
                ActWorker(index);
            }
            screened = -1;
            if (!guardianBusy) ActGuardian();
            if (Beat % BeatsPerDay == 0) Supper();
            if (UsesTasks) UpdateTasks();
            if (Complete)
                Record(EventKind.Finish, $"{(IsSeason ? "Twelve" : "Five")} days settled: " +
                    $"{Survivors} alive, {Food} food and {Wood} wood in store.");
            return true;
        }

        private void Dawn()
        {
            int weather = Draw(Day, 0, 5);
            gusts = weather <= 1;
            cold = ColdOn(Day);
            farmSupply = weather == 2 ? 3 : 5;
            forageSupply = 5 + Draw(Day, 1, 3);
            woodSupply = IsSeason ? 3 : 5;
            Record(EventKind.Dawn, $"Day {Day}: {(gusts ? "gusty" : "calm")} woods, {(cold ? "cold" : "mild")} evening.");
        }

        private int Draw(int first, int second, int range)
        {
            uint value = unchecked((uint)Seed + (uint)first * 0x9e3779b9u + (uint)second * 0x85ebca6bu);
            unchecked
            {
                value = (value ^ (value >> 16)) * 0x7feb352du;
                value = (value ^ (value >> 15)) * 0x846ca68bu;
            }
            return (int)((value ^ (value >> 16)) % (uint)range);
        }

        private void SettleOrder()
        {
            if (!pending.HasValue) return;
            var order = pending.Value;
            pending = null;
            if (order.Kind == OrderKind.Priority)
            {
                Priority = (Priority)order.Value;
                Record(EventKind.Order, $"The player posts {Priority} as the village priority.");
            }
            else if (order.Kind == OrderKind.RequestVisit)
            {
                request = (Place)order.Value;
                requestUntil = Beat + 5;
                lastRequestDay = Day;
                requestEvidence = Record(EventKind.Order, $"The player posts a request for Graywing to visit {request} at the village.");
            }
            else if (UsesTasks) SettleTaskOrder(order);
            else
            {
                var project = (VillageProject)order.Value;
                var plan = ProjectPlan.For(project);
                Food -= plan.Food;
                Wood -= plan.Wood;
                InvestedFood += plan.Food;
                InvestedWood += plan.Wood;
                ActiveProject = project;
                ProjectWork = 0;
                projectStartEvent = Record(EventKind.ProjectStarted,
                    $"The village commits {plan.Food} stored food and {plan.Wood} stored wood to {project}; {plan.Work} work beats needed.");
            }
        }

        private int Depart(Traveller travel, Place target, string name, int evidence = 0)
        {
            travel.Destination = target;
            travel.ArrivalBeat = Beat + TravelTime(travel.Site, target);
            return Record(EventKind.Depart, $"{name} leaves {travel.Site} for {target}, due beat {travel.ArrivalBeat}.", evidence);
        }

        private bool MoveTraveller(Traveller travel, string name)
        {
            if (!travel.Destination.HasValue) return false;
            if (Beat < travel.ArrivalBeat) return true;
            travel.Site = travel.Destination.Value;
            travel.Destination = null;
            Record(EventKind.Arrive, $"{name} arrives at {travel.Site}.");
            return true;
        }

        private bool MoveGuardian()
        {
            if (!MoveTraveller(Guardian, "Graywing")) return false;
            if (Passenger < 0 || Guardian.Location != Place.Village) return true;
            var ward = workers[Passenger];
            ward.Travel.Site = Place.Village;
            ward.Travel.Destination = null;
            ward.Carried = false;
            ward.WoundedUntil = Beat + 1;
            int before = ward.Trust;
            ward.Trust = Math.Min(RelationshipLimit, before + 2);
            ward.RescueEvidence = Record(EventKind.Rescue,
                $"Graywing brings {ward.Name} and their cargo safely home. {ward.Name}'s trust {before}->{ward.Trust}.",
                ward.LiftEvidence);
            Deposit(ward, ward.RescueEvidence);
            Passenger = -1;
            return true;
        }

        private void ActWorker(int index)
        {
            var worker = workers[index];
            if (Beat < worker.WoundedUntil || Beat < worker.ColdUntil) return;
            if (worker.Travel.Site == Place.Village)
            {
                Deposit(worker, worker.WorkEvidence);
                if (TryAssist(index))
                {
                    if (UsesTasks) ReleaseTask(worker, "stopped to help Graywing", events.Count);
                    return;
                }
                if (UsesTasks && worker.Fatigue >= ResidentFatigueLimit)
                {
                    int rest = Record(EventKind.Recovery, $"{worker.Name} rests at the village after a tiring shift.");
                    ReleaseTask(worker, "resting after exertion", rest);
                    worker.Fatigue -= 2;
                    return;
                }
                int untilSupper = Day * BeatsPerDay - Beat;
                if (UsesTasks && TryVillageTask(index, untilSupper)) return;
                if (untilSupper <= 2) return;
                if (Scenario == RegionScenario.Season && index == BuilderIndex && TryBuild(worker, untilSupper)) return;
                int foodTarget = workers.Length;
                if (Priority == Priority.Food)
                    foodTarget += IsSeason ? FoodStorage : 3;
                bool needsFood = Food < foodTarget;
                bool needWood = Priority == Priority.Fuel && (IsSeason
                    ? HeatReserve < HeatReserveTarget && (Food >= Survivors || (HeatReserve < 2 && index != 0))
                    : Wood == 0);
                bool takeFood = !needWood && (needsFood || index == 0);
                Place workSite = takeFood && index != 1 ? Place.Farm : Place.Forest;
                if (UsesTasks && !RoutineWork(worker, ref takeFood, ref workSite)) return;
                int trip = TravelTime(Place.Village, workSite);
                if (IsSeason && cold && untilSupper < 2 * trip + 2 &&
                    (takeFood ? Food >= Survivors : HeatReserve >= 2))
                    return;
                worker.WorkSite = workSite;
                worker.Job = takeFood ? Material.Food : Material.Wood;
                worker.WorkEvidence = Record(EventKind.WorkChoice,
                    $"{worker.Name} chooses {worker.Job} at {worker.WorkSite}; saw store food {Food}, wood {Wood}, priority {Priority}.");
                DepartForWork(index, untilSupper, trip);
                return;
            }

            if (UsesTasks && ActFieldTask(index)) return;
            if (worker.Travel.Site != worker.WorkSite || worker.Load >= Capacity ||
                Available(worker.Travel.Site, worker.Job) <= 0 ||
                (UsesTasks && (worker.Fatigue >= ResidentFatigueLimit || (ForestPaused && worker.Travel.Site == Place.Forest))))
            {
                Depart(worker.Travel, Place.Village, worker.Name, worker.WorkEvidence);
                return;
            }

            Harvest(index);
        }

        private void DepartForWork(int index, int untilSupper, int trip)
        {
            var worker = workers[index];
            if (TakesRation(untilSupper, trip))
            {
                Food--;
                worker.PackedMeal = true;
                Record(EventKind.Pack, $"{worker.Name} takes 1 food from the store for the trip.", worker.WorkEvidence);
            }
            if (worker.WorkSite == Place.Forest && Guardian.Location == Place.Village &&
                worker.Familiarity > 0 && familiarDeparture < 0)
                familiarDeparture = index;
            Depart(worker.Travel, worker.WorkSite.Value, worker.Name, worker.WorkEvidence);
        }

        private void Harvest(int index)
        {
            var worker = workers[index];
            if (worker.Job == Material.Wood)
            {
                woodSupply--;
                worker.Wood++;
                HarvestedWood++;
            }
            else
            {
                if (worker.Travel.Site == Place.Farm) farmSupply--;
                else forageSupply--;
                worker.Food++;
                HarvestedFood++;
            }
            worker.LastWorked = Beat;
            if (UsesTasks) worker.Fatigue++;
            int work = Record(EventKind.Harvest, $"{worker.Name} collects 1 {worker.Job} at {worker.Travel.Site}.",
                worker.WorkEvidence);
            if (UsesTasks && worker.Task != null) LoadTaskCargo(worker);
            if (worker.Travel.Site == Place.Forest && Draw(Beat, index + 2, gusts ? 4 : 12) == 0)
                ForestHazard(index, work);
        }

        private bool TryBuild(Worker worker, int untilSupper)
        {
            if (!ActiveProject.HasValue || untilSupper < 6 || Food < Survivors ||
                (lastWorkDay == Day && workToday >= 2)) return false;
            if (lastWorkDay != Day)
            {
                lastWorkDay = Day;
                workToday = 0;
            }
            workToday++;
            var project = ActiveProject.Value;
            var plan = ProjectPlan.For(project);
            ProjectWork++;
            int work = Record(EventKind.ProjectWork,
                $"{worker.Name} works on {project} at Village ({ProjectWork}/{plan.Work}) instead of taking a supply trip.", projectStartEvent);
            if (ProjectWork == plan.Work)
            {
                if (project == VillageProject.Granary) GranaryBuilt = true;
                else HearthBuilt = true;
                ActiveProject = null;
                ProjectWork = 0;
                string effect = project == VillageProject.Granary
                    ? $"It protects up to {FoodStorage} stored food at supper."
                    : "Each wood now provides two heat units, with surplus banked for the next evening.";
                Record(EventKind.ProjectFinished, $"{project} is ready. {effect}", work);
            }
            return true;
        }

        private int Available(Place site, Material material) => site == Place.Farm ? farmSupply :
            material == Material.Wood ? woodSupply : forageSupply;

        private void ForestHazard(int index, int work)
        {
            var worker = workers[index];
            if (screened == index && Guardian.Location == Place.Forest && Stamina > 0)
            {
                Stamina--;
                int before = worker.Trust;
                worker.Trust = Math.Min(RelationshipLimit, before + 1);
                Record(EventKind.Shield, $"Graywing spends 1 stamina deflecting a falling limb beside {worker.Name}. " +
                    $"{worker.Name}'s trust {before}->{worker.Trust}.", screenEvent);
                return;
            }
            Injuries++;
            worker.WoundedUntil = Beat + 6;
            worker.InjuryEvidence = Record(EventKind.Injury, $"{worker.Name} is hurt by a falling limb at the forest.", work);
            if (UsesTasks) ReleaseTask(worker, "injured at the forest", worker.InjuryEvidence);
            if (Guardian.Location == Place.Forest)
                SetConcern(index, EmotionExperience.WitnessedInjury, worker.InjuryEvidence,
                    ConcernAfter(worker, EmotionExperience.WitnessedInjury));
        }

        private bool TryAssist(int index)
        {
            var worker = workers[index];
            if ((use & RelationshipUse.Residents) == 0 || worker.Assisted || worker.Trust < 2 ||
                worker.RescueEvidence == 0 || Guardian.Location != Place.Village || Passenger >= 0 ||
                Stamina > MaxStamina - 2)
                return false;
            worker.Assisted = true;
            Stamina += 2;
            int after = ConcernAfter(worker, EmotionExperience.ReceivedAid);
            string detail = EmotionModel.HasValue ? "" :
                $" Graywing's familiarity with {worker.Name} {worker.Familiarity}->{after / EmotionWeights.Unit}.";
            int aid = Record(EventKind.Assist, $"{worker.Name} stops work to help Graywing recover 2 stamina." + detail,
                worker.RescueEvidence);
            SetConcern(index, EmotionExperience.ReceivedAid, aid, after);
            return true;
        }

        private int ConcernAfter(Worker worker, EmotionExperience experience) => EmotionModel.HasValue
            ? EmotionModel.Value.Observe(worker.Concern, experience)
            : EmotionWeights.Clamp(worker.Concern + (experience == EmotionExperience.ReceivedAid ? EmotionWeights.Unit : 0));

        private EmotionChange SetConcern(int person, EmotionExperience experience, int sourceEvent, int after,
            CareAppraisal? appraisal = null)
        {
            var worker = workers[person];
            int previousFamiliarity = worker.Familiarity;
            var change = new EmotionChange(Beat, sourceEvent, person, experience, worker.Concern, after, appraisal);
            worker.Concern = after;
            if (worker.Familiarity != previousFamiliarity) worker.FamiliarityEvidence = sourceEvent;
            emotionChanges.Add(change);
            return change;
        }

        public EmotionChange ApplyEmotionFeedback(EmotionFeedback feedback)
        {
            if (!EmotionModel.HasValue) throw new InvalidOperationException("Emotion appraisals require a model watch.");
            if (!feedback.IsValid || feedback.AfterBeat != Beat)
                throw new InvalidDataException("Emotion appraisal must follow the specified settled beat.");
            if (appraisedEvents.Contains(feedback.SourceEvent))
                throw new InvalidDataException("This experience already has an appraisal.");
            if (appraisedEvents.Count == RegionEmotion.FeedbackBudget)
                throw new InvalidDataException("Emotion appraisal budget exhausted.");
            foreach (var observed in emotionChanges)
            {
                if (observed.SourceEvent != feedback.SourceEvent) continue;
                int after = EmotionModel.Value.Appraise(workers[observed.Person].Concern, feedback.Appraisal);
                appraisedEvents.Add(feedback.SourceEvent);
                return SetConcern(observed.Person, observed.Experience, feedback.SourceEvent, after, feedback.Appraisal);
            }
            throw new InvalidDataException("Graywing did not personally experience that settled event.");
        }

        private void ActGuardian()
        {
            Place site = Guardian.Location.Value;
            var nearby = new List<LocalWorker>();
            for (int i = 0; i < workers.Length; i++)
            {
                var worker = workers[i];
                if (!worker.Alive || worker.Carried || worker.Travel.Location != site) continue;
                nearby.Add(new LocalWorker(i, 2 + worker.Load,
                    (use & RelationshipUse.Graywing) != 0 ? worker.Familiarity : 0,
                    Beat < worker.WoundedUntil, worker.LastWorked == Beat && Beat >= worker.WoundedUntil));
            }
            Place? cue = site == Place.Village && Beat < requestUntil ? request : null;
            var observation = new GuardianObservation(site, cue, Stamina, Passenger >= 0,
                site == Place.Village && Food < workers.Length, nearby.AsReadOnly(),
                (use & RelationshipUse.Graywing) != 0 ? familiarDeparture : -1, Day * BeatsPerDay - Beat);
            var action = policy.Choose(observation);
            switch (action.Kind)
            {
                case ActionKind.Wait: return;
                case ActionKind.Rest:
                    Stamina = Math.Min(MaxStamina, Stamina + (site == Place.Forest ? 1 : 2));
                    return;
                case ActionKind.Travel:
                    int cost = Passenger >= 0 ? 3 : 2;
                    if (TravelTime(site, action.Target) == 0 || Stamina < cost ||
                        (Passenger >= 0 && action.Target != Place.Village) ||
                        (action.Person != -1 && (action.Target != Place.Forest || action.Person < 0 ||
                            action.Person != observation.FamiliarDeparture || site != Place.Village || Passenger >= 0))) break;
                    int escort = 0;
                    if (action.Person >= 0)
                    {
                        var companion = workers[action.Person];
                        escort = Record(EventKind.Follow,
                            $"Graywing sees {companion.Name} set out for the forest and chooses to go too.",
                            companion.FamiliarityEvidence);
                    }
                    Stamina -= cost;
                    Depart(Guardian, action.Target, "Graywing",
                        escort != 0 ? escort : cue == action.Target ? requestEvidence : 0);
                    if (Passenger >= 0)
                    {
                        var ward = workers[Passenger].Travel;
                        ward.Destination = Guardian.Destination;
                        ward.ArrivalBeat = Guardian.ArrivalBeat;
                    }
                    if (cue == action.Target) request = null;
                    return;
                case ActionKind.Lift:
                    if (Passenger >= 0 || Stamina < 1 || !FindLocal(nearby, action.Person, out var candidate) ||
                        !candidate.Wounded || candidate.Load > LiftLimit) break;
                    Stamina--;
                    Passenger = action.Person;
                    var patient = workers[Passenger];
                    patient.Carried = true;
                    patient.LiftEvidence = Record(EventKind.Lift, $"Graywing lifts wounded {patient.Name} at {site}.",
                        patient.InjuryEvidence);
                    return;
                case ActionKind.Screen:
                    if (site != Place.Forest || Stamina < 1 || Passenger >= 0 ||
                        !FindLocal(nearby, action.Person, out var watched) || !watched.Working) break;
                    screened = action.Person;
                    var warded = workers[screened];
                    screenEvent = Record(EventKind.Screen, $"Graywing stays to shield {warded.Name}'s next forest work.",
                        watched.Familiarity > 0 ? warded.FamiliarityEvidence : 0);
                    return;
            }
            Record(EventKind.Recovery, "Graywing's proposed action is unavailable; it stays and rests.");
            Stamina = Math.Min(MaxStamina, Stamina + (site == Place.Forest ? 1 : 2));
        }

        private static bool FindLocal(List<LocalWorker> nearby, int person, out LocalWorker worker)
        {
            foreach (var seen in nearby)
                if (seen.Index == person)
                {
                    worker = seen;
                    return true;
                }
            worker = default;
            return false;
        }

        private void Deposit(Worker worker, int evidence)
        {
            if (worker.Load == 0) return;
            int carriedFood = worker.Food + (worker.PackedMeal ? 1 : 0);
            Food += carriedFood;
            Wood += worker.Wood;
            int delivery = Record(EventKind.Deliver, $"{worker.Name} delivers {carriedFood} food and {worker.Wood} wood, including any unused ration.", evidence);
            if (UsesTasks) SettleTaskCargo(worker, worker.CargoUnits, delivery, delivered: true);
            worker.Food = worker.Wood = 0;
            worker.PackedMeal = false;
        }

        private void Supper()
        {
            int heatNeeded = IsSeason && cold ? 2 : 1;
            bool heated = HeatReserve >= heatNeeded;
            if (heated)
            {
                int heatPerWood = HearthBuilt ? 2 : 1;
                int toSupply = heatNeeded - (BankedHeat ? 1 : 0);
                int used = (toSupply + heatPerWood - 1) / heatPerWood;
                Wood -= used;
                Burned += used;
                BankedHeat = used * heatPerWood > toSupply;
            }
            int missedBefore = UnfedMeals, exposedBefore = ColdExposures;
            foreach (var worker in workers)
            {
                if (!worker.Alive) continue;
                bool home = worker.Travel.Location == Place.Village;
                if (UsesTasks && home) worker.Fatigue = 0;
                if (home && Food > 0)
                {
                    Food--;
                    Eaten++;
                    worker.Hunger = 0;
                }
                else if (worker.PackedMeal || worker.Food > 0)
                {
                    if (worker.PackedMeal) worker.PackedMeal = false;
                    else
                    {
                        worker.Food--;
                        if (UsesTasks && worker.CargoTask?.Kind == VillageTaskKind.Food)
                        {
                            int meal = Record(EventKind.Dinner, $"{worker.Name} eats 1 gathered food from their pack.");
                            SettleTaskCargo(worker, 1, meal, delivered: false);
                        }
                    }
                    Eaten++;
                    worker.Hunger = 0;
                }
                else
                {
                    UnfedMeals++;
                    worker.Hunger++;
                    Record(EventKind.Dinner, $"{worker.Name} misses supper ({worker.Hunger}/3 consecutive).");
                    if (worker.Hunger == 3) Die(worker);
                }
                if (worker.Alive && cold && (!home || !heated))
                {
                    worker.ColdUntil = Beat + 3;
                    ColdExposures++;
                    int exposure = Record(EventKind.Cold, $"{worker.Name} loses the first two beats of work to cold exposure.");
                    if (UsesTasks) ReleaseTask(worker, "cold exposure", exposure);
                }
            }
            if (IsSeason)
            {
                if (Day >= FinalColdStart && heated) FinalWarmEvenings++;
                if (Food > FoodStorage)
                {
                    int spoiled = Food - FoodStorage;
                    SpoiledFood += spoiled;
                    Food -= spoiled;
                    Record(EventKind.Spoilage, $"{spoiled} unprotected stored food spoils overnight.");
                }
                dusks.Add(new VillageDusk(Day, Food, Wood, Survivors, UnfedMeals - missedBefore,
                    ColdExposures - exposedBefore, HeatReserve, cold, heated));
            }
            Record(EventKind.Dinner, $"Day {Day} ends: {Food} food and {Wood} wood stored, {(heated ? "hearth lit" : "hearth cold")}.");
        }

        private void Die(Worker worker)
        {
            worker.Alive = false;
            Survivors--;
            LostFood += worker.Food + (worker.PackedMeal ? 1 : 0);
            LostWood += worker.Wood;
            worker.Food = worker.Wood = 0;
            worker.PackedMeal = false;
            if (worker.Carried)
            {
                worker.Carried = false;
                Passenger = -1;
            }
            int death = Record(EventKind.Death, $"{worker.Name} dies of hunger; any remaining pack is lost.");
            if (UsesTasks)
            {
                ReleaseTask(worker, "died of hunger", death);
                SettleTaskCargo(worker, worker.CargoUnits, death, delivered: false);
            }
        }

        private int Record(EventKind kind, string text, int evidence = 0)
        {
            int id = events.Count + 1;
            events.Add(new RegionEvent(id, Beat, kind, text, evidence));
            return id;
        }
    }
}
