using System;
using System.Collections.Generic;
using System.Linq;

namespace ValeWardens.Region
{
    public enum VillageTaskKind { Granary, Hearth, Food, Wood, Preservation, Care }
    public enum TaskState { Pending, Claimed, InProgress, Blocked, Done, Cancelled }
    public enum TaskRank { Low, Normal, High }
    public enum WorkRole { Flexible, Food, Fuel, Building, Care }

    public sealed class VillageTask
    {
        public int Id { get; }
        public VillageTaskKind Kind { get; }
        public int Target { get; }
        public TaskRank Rank { get; internal set; } = TaskRank.Normal;
        public TaskState State { get; internal set; }
        public string Reason { get; internal set; }
        public int Progress { get; internal set; }
        public int InTransit { get; internal set; }
        public int Capacity => IsProduction ? 2 : 1;
        public bool MaterialsCommitted { get; internal set; }
        internal int PostedEvent, LastWorkDay, WorkToday;
        internal bool IsProduction => Kind == VillageTaskKind.Food || Kind == VillageTaskKind.Wood;
        internal bool IsBuild => Kind == VillageTaskKind.Granary || Kind == VillageTaskKind.Hearth;
        internal bool Closed => State == TaskState.Done || State == TaskState.Cancelled;

        internal VillageTask(int id, VillageTaskKind kind, int target)
        {
            Id = id;
            Kind = kind;
            Target = target;
        }
    }

    public sealed partial class RegionVillage
    {
        private const int OpenTaskLimit = 6;
        public const int ResidentFatigueLimit = 4;
        private readonly List<VillageTask> tasks = new List<VillageTask>();
        public bool UsesTasks => Scenario == RegionScenario.TaskSeason;
        public bool ForestPaused { get; private set; }
        public bool PreservationLearned { get; private set; }
        public IReadOnlyList<VillageTask> Tasks { get; }

        private VillageTask FindTask(int id) => id > 0 && id <= tasks.Count ? tasks[id - 1] : null;

        private string TaskOrderRejection(RegionOrder order)
        {
            VillageTaskKind kind;
            switch (order.Kind)
            {
                case OrderKind.Build:
                    if (order.Value < 0 || order.Value > (int)VillageProject.Hearth) return "Unknown village project.";
                    kind = (VillageTaskKind)order.Value;
                    if (kind == VillageTaskKind.Granary ? GranaryBuilt : HearthBuilt) return $"{kind} is already built.";
                    break;
                case OrderKind.Produce:
                    if (order.Value < 0 || order.Value > (int)Material.Wood) return "Choose Food or Wood.";
                    kind = order.Value == (int)Material.Food ? VillageTaskKind.Food : VillageTaskKind.Wood;
                    break;
                case OrderKind.Research:
                    if (order.Value != 0) return "Choose Preservation.";
                    if (PreservationLearned) return "Preservation is already learned.";
                    kind = VillageTaskKind.Preservation;
                    break;
                case OrderKind.Care:
                    if (order.Value != 0) return "Care is offered to any eligible patient in the village.";
                    kind = VillageTaskKind.Care;
                    break;
                case OrderKind.Rank:
                    if (order.Argument < 0 || order.Argument > (int)TaskRank.High) return "Choose Low, Normal or High.";
                    goto case OrderKind.Cancel;
                case OrderKind.Cancel:
                    var task = FindTask(order.Value);
                    return task == null || task.Closed ? "Choose an open task ID." : null;
                case OrderKind.Role:
                    if (order.Value < 0 || order.Value >= workers.Length || order.Argument < 0 ||
                        order.Argument > (int)WorkRole.Care) return "Choose a resident and a work-role preference.";
                    return workers[order.Value].Alive ? null : "That resident has died.";
                case OrderKind.ForestPause:
                    if (order.Value != 0 && order.Value != 1) return "Choose pause or resume.";
                    return ForestPaused == (order.Value == 1) ? "Forest work already has that setting." : null;
                default: return "Unknown task order.";
            }
            if (tasks.Any(t => !t.Closed && t.Kind == kind)) return $"A {kind} task is already on the board.";
            return tasks.Count(t => !t.Closed) >= OpenTaskLimit ? "The task board is full." : null;
        }

        private void SettleTaskOrder(RegionOrder order)
        {
            switch (order.Kind)
            {
                case OrderKind.Role:
                    var worker = workers[order.Value];
                    worker.Role = (WorkRole)order.Argument;
                    Record(EventKind.Order, $"The village asks {worker.Name} to favor {worker.Role} work.");
                    return;
                case OrderKind.ForestPause:
                    ForestPaused = order.Value == 1;
                    int forestPolicyEvent = Record(EventKind.Order, $"The village {(ForestPaused ? "pauses" : "resumes")} forest work.");
                    if (ForestPaused)
                        foreach (var resident in workers)
                            if (resident.WorkSite == Place.Forest)
                            {
                                if (resident.Task == null) resident.WorkEvidence = forestPolicyEvent;
                                ReleaseTask(resident, "forest work paused", forestPolicyEvent);
                                resident.WorkSite = null;
                            }
                    return;
                case OrderKind.Rank:
                    var ranked = FindTask(order.Value);
                    ranked.Rank = (TaskRank)order.Argument;
                    Record(EventKind.Order, $"Task {ranked.Id} ({ranked.Kind}) is now {ranked.Rank} priority.", ranked.PostedEvent);
                    return;
                case OrderKind.Cancel:
                    var cancelled = FindTask(order.Value);
                    cancelled.State = TaskState.Cancelled;
                    cancelled.Reason = "Cancelled by the player.";
                    int cancellation = Record(EventKind.TaskCancelled,
                        $"The village cancels task {cancelled.Id} ({cancelled.Kind}).", cancelled.PostedEvent);
                    foreach (var owner in workers)
                        if (owner.Task == cancelled) ReleaseTask(owner, "task cancelled", cancellation);
                    if (cancelled.IsBuild && cancelled.MaterialsCommitted)
                    {
                        ActiveProject = null;
                        ProjectWork = 0;
                    }
                    return;
            }
            VillageTaskKind kind = order.Kind switch
            {
                OrderKind.Build => (VillageTaskKind)order.Value,
                OrderKind.Produce => order.Value == (int)Material.Food ? VillageTaskKind.Food : VillageTaskKind.Wood,
                OrderKind.Research => VillageTaskKind.Preservation,
                _ => VillageTaskKind.Care
            };
            int target = kind switch
            {
                VillageTaskKind.Food => 4,
                VillageTaskKind.Wood => 3,
                VillageTaskKind.Preservation => 2,
                VillageTaskKind.Care => 1,
                _ => ProjectPlan.For((VillageProject)kind).Work
            };
            var posted = new VillageTask(tasks.Count + 1, kind, target);
            tasks.Add(posted);
            posted.PostedEvent = Record(EventKind.TaskPosted, $"The village posts task {posted.Id} ({kind}), target {target}.");
        }

        private static WorkRole RoleFor(VillageTask task) => task.Kind switch
        {
            VillageTaskKind.Food => WorkRole.Food,
            VillageTaskKind.Wood => WorkRole.Fuel,
            VillageTaskKind.Care => WorkRole.Care,
            _ => WorkRole.Building
        };

        private int Preference(Worker worker, VillageTask task)
        {
            WorkRole role = RoleFor(task);
            int preference = worker.Role == role ? 2 : 0;
            if ((Priority == Priority.Food && role == WorkRole.Food) ||
                (Priority == Priority.Fuel && role == WorkRole.Fuel)) preference++;
            return preference;
        }

        private bool TryVillageTask(int index, int untilSupper)
        {
            var worker = workers[index];
            var task = worker.Task;
            if (task != null)
            {
                string failure = Eligibility(task, index, untilSupper);
                if (failure != null)
                {
                    ReleaseTask(worker, failure);
                    task = null;
                }
            }
            if (task == null)
            {
                foreach (var candidate in tasks)
                {
                    if (candidate.Closed || Eligibility(candidate, index, untilSupper) != null) continue;
                    if (task == null || candidate.Rank > task.Rank ||
                        (candidate.Rank == task.Rank && Preference(worker, candidate) > Preference(worker, task)))
                        task = candidate;
                }
                if (task == null) return false;
                worker.Task = task;
                task.State = TaskState.Claimed;
                worker.TaskClaimEvent = Record(EventKind.TaskClaimed,
                    $"{worker.Name} claims task {task.Id} ({task.Kind}, {task.Rank}); role {worker.Role}, village priority {Priority}.",
                    task.PostedEvent);
            }

            if (!task.IsProduction)
            {
                WorkAtVillage(task, index);
                return true;
            }
            worker.WorkSite = ProductionSite(task, index);
            worker.Job = task.Kind == VillageTaskKind.Food ? Material.Food : Material.Wood;
            int trip = TravelTime(Place.Village, worker.WorkSite.Value);
            int capacity = Capacity - (TakesRation(untilSupper, trip) ? 1 : 0);
            worker.ReservedUnits = Math.Min(capacity, UnreservedUnits(task));
            worker.WorkEvidence = worker.TaskClaimEvent;
            DepartForWork(index, untilSupper, trip);
            return true;
        }

        private int UnreservedUnits(VillageTask task) =>
            task.Target - task.Progress - task.InTransit - workers.Sum(w => w.Task == task ? w.ReservedUnits : 0);

        private Place ProductionSite(VillageTask task, int index) =>
            task.Kind == VillageTaskKind.Wood || (index == 1 && !ForestPaused) ? Place.Forest : Place.Farm;

        private bool TakesRation(int untilSupper, int trip) => Food > 0 && untilSupper <= 2 * trip + 3;

        private string Eligibility(VillageTask task, int index, int untilSupper)
        {
            var worker = workers[index];
            if (!worker.Alive) return "No living resident can take that shift.";
            if (worker.Carried) return "Resident is being carried.";
            if (Beat < worker.WoundedUntil) return "Resident is recovering from an injury.";
            if (Beat < worker.ColdUntil) return "Resident is recovering from cold exposure.";
            if (worker.Travel.Location != Place.Village) return "Awaiting a resident at the village.";
            if (worker.Fatigue >= ResidentFatigueLimit) return "Resident needs to rest after exertion.";
            if (worker.Task != task && workers.Count(w => w.Task == task) >= task.Capacity) return "All work slots are reserved.";
            if (task.Kind == VillageTaskKind.Care)
                return worker.Hunger >= 2 ? "Resident needs food first." :
                    FindPatient(worker) == null ? "No patient needing care is present at the village." : null;
            if (task.IsProduction)
            {
                var site = ProductionSite(task, index);
                if (site == Place.Forest && ForestPaused) return "Forest work is paused.";
                if (task.Kind == VillageTaskKind.Wood && worker.Hunger >= 2 && Food < Survivors)
                    return "Resident needs food before a fuel trip.";
                if (task.Kind == VillageTaskKind.Wood && index == 0 && Food < Survivors)
                    return "Mara prioritizes the missing village meal.";
                if (task.Kind == VillageTaskKind.Food && Food >= Survivors && HeatReserve < (cold ? 2 : 1) &&
                    (worker.Role == WorkRole.Fuel || (index == 1 && !ForestPaused)))
                    return "Resident prioritizes fuel for tonight.";
                int trip = TravelTime(Place.Village, site);
                int minimum = 2 * trip + 4;
                if (Beat + minimum > EndBeat) return "Too late to deliver before the season ends.";
                if (untilSupper <= 2 || (cold && untilSupper < minimum))
                    return "Too late for this trip before supper and the cold.";
                if (UnreservedUnits(task) <= 0) return "Remaining units are reserved or on the road.";
                var material = task.Kind == VillageTaskKind.Food ? Material.Food : Material.Wood;
                return Available(site, material) == 0 ? $"Today's {site} supply is exhausted." : null;
            }

            if (index != BuilderIndex) return "Requires Ivo's construction or research ability.";
            if (task.Kind == VillageTaskKind.Preservation && !GranaryBuilt) return "Requires a completed Granary.";
            if (task.IsBuild && ActiveProject.HasValue && ActiveProject != (VillageProject)task.Kind)
                return $"Construction slot is occupied by {ActiveProject}.";
            if (worker.Hunger >= 2 || Food < Survivors) return "Resident needs food and a village supper reserve.";
            if (!task.MaterialsCommitted)
            {
                int foodCost = task.IsBuild ? ProjectPlan.For((VillageProject)task.Kind).Food : 0;
                int woodCost = task.IsBuild ? ProjectPlan.For((VillageProject)task.Kind).Wood : 1;
                if (Food < foodCost + Survivors || Wood < woodCost)
                    return $"Needs {foodCost} food and {woodCost} wood in store after setting aside supper food.";
            }
            if (untilSupper < 6 || (task.LastWorkDay == Day && task.WorkToday >= 2))
                return "Waiting for the next eligible morning shift.";
            return null;
        }

        private Worker FindPatient(Worker caregiver) =>
            Array.Find(workers, w => w != caregiver && w.Alive && !w.Carried && w.Travel.Location == Place.Village &&
                Math.Max(w.WoundedUntil, w.ColdUntil) > Beat + 1);

        private bool RoutineWork(Worker worker, ref bool takeFood, ref Place site)
        {
            if (Food >= Survivors && HeatReserve >= (cold ? 2 : 1))
            {
                if (worker.Role == WorkRole.Food)
                {
                    takeFood = true;
                    site = worker == workers[1] ? Place.Forest : Place.Farm;
                }
                else if (worker.Role == WorkRole.Fuel)
                {
                    takeFood = false;
                    site = Place.Forest;
                }
            }
            if (!ForestPaused || site != Place.Forest) return true;
            if (!takeFood) return false;
            site = Place.Farm;
            return true;
        }

        private bool ActFieldTask(int index)
        {
            var worker = workers[index];
            var task = worker.Task;
            if (task == null) return false;
            var site = worker.Travel.Site;
            int untilSupper = Day * BeatsPerDay - Beat;
            if (worker.ReservedUnits > 0 && worker.Load < Capacity && worker.Fatigue < ResidentFatigueLimit &&
                Available(site, worker.Job) > 0 &&
                (!cold || untilSupper > TravelTime(site, Place.Village)))
            {
                Harvest(index);
                return true;
            }
            int departure = Depart(worker.Travel, Place.Village, worker.Name, worker.WorkEvidence);
            if (worker.ReservedUnits > 0)
                ReleaseTask(worker, worker.Fatigue >= ResidentFatigueLimit ? "too tired to gather" :
                    Available(site, worker.Job) == 0 ? "local supply exhausted" :
                    "returning within the available time or carrying capacity", departure);
            return true;
        }

        private void LoadTaskCargo(Worker worker)
        {
            var task = worker.Task;
            worker.ReservedUnits--;
            worker.CargoTask = task;
            worker.CargoUnits++;
            task.InTransit++;
            task.State = TaskState.InProgress;
        }

        private void SettleTaskCargo(Worker worker, int units, int cause, bool delivered)
        {
            if (units == 0) return;
            var task = worker.CargoTask;
            worker.CargoUnits -= units;
            if (worker.CargoUnits == 0) worker.CargoTask = null;
            task.InTransit -= units;
            if (!task.Closed)
            {
                if (delivered)
                {
                    task.Progress += units;
                    int progress = Record(EventKind.TaskProgress,
                        $"Task {task.Id} ({task.Kind}) receives {units} at the store ({task.Progress}/{task.Target}).", cause);
                    if (task.Progress == task.Target) FinishTask(task, progress);
                }
                else Record(EventKind.TaskProgress, $"Task {task.Id} ({task.Kind}) loses {units} from a pack.", cause);
            }
            if (worker.Task == task && worker.CargoUnits == 0 && (delivered || worker.ReservedUnits == 0))
                ReleaseTask(worker, delivered ? "delivery settled" : "no task cargo or reserved work remains", cause);
        }

        private void WorkAtVillage(VillageTask task, int index)
        {
            var worker = workers[index];
            worker.Fatigue++;
            if (task.Kind == VillageTaskKind.Care)
            {
                var patient = FindPatient(worker);
                patient.WoundedUntil = Math.Min(patient.WoundedUntil, Beat + 1);
                patient.ColdUntil = Math.Min(patient.ColdUntil, Beat + 1);
                task.Progress++;
                int care = Record(EventKind.TaskProgress, $"{worker.Name} tends {patient.Name} at the village; recovery now by beat {Beat + 1}.",
                    worker.TaskClaimEvent);
                FinishTask(task, care);
                return;
            }
            if (!task.MaterialsCommitted)
            {
                var plan = task.IsBuild ? ProjectPlan.For((VillageProject)task.Kind) : default;
                int wood = task.IsBuild ? plan.Wood : 1;
                Food -= plan.Food;
                Wood -= wood;
                InvestedFood += plan.Food;
                InvestedWood += wood;
                task.MaterialsCommitted = true;
                if (task.IsBuild) ActiveProject = (VillageProject)task.Kind;
                Record(task.IsBuild ? EventKind.ProjectStarted : EventKind.TaskProgress,
                    $"The village commits {plan.Food} food and {wood} wood to task {task.Id} ({task.Kind}).", worker.TaskClaimEvent);
            }
            if (task.LastWorkDay != Day)
            {
                task.LastWorkDay = Day;
                task.WorkToday = 0;
            }
            task.WorkToday++;
            task.Progress++;
            task.State = TaskState.InProgress;
            if (task.IsBuild) ProjectWork = task.Progress;
            int work = Record(task.IsBuild ? EventKind.ProjectWork : EventKind.TaskProgress,
                $"{worker.Name} works at the village on task {task.Id} ({task.Kind}), {task.Progress}/{task.Target}.", worker.TaskClaimEvent);
            if (task.Progress == task.Target) FinishTask(task, work);
        }

        private void FinishTask(VillageTask task, int cause)
        {
            task.State = TaskState.Done;
            task.Reason = null;
            if (task.IsBuild)
            {
                if (task.Kind == VillageTaskKind.Granary) GranaryBuilt = true;
                else HearthBuilt = true;
                ActiveProject = null;
                ProjectWork = 0;
                cause = Record(EventKind.ProjectFinished, $"{task.Kind} is ready.", cause);
            }
            if (task.Kind == VillageTaskKind.Preservation) PreservationLearned = true;
            int done = Record(EventKind.TaskDone, $"Task {task.Id} ({task.Kind}) is done.", cause);
            foreach (var worker in workers)
                if (worker.Task == task) ReleaseTask(worker, "task finished", done);
        }

        private void ReleaseTask(Worker worker, string reason, int cause = 0)
        {
            var task = worker.Task;
            if (task == null) return;
            if (task.IsProduction) worker.WorkSite = null;
            int release = Record(EventKind.TaskReleased, $"{worker.Name} releases task {task.Id} ({task.Kind}): {reason.TrimEnd('.')}.",
                cause != 0 ? cause : worker.TaskClaimEvent);
            if (task.IsProduction) worker.WorkEvidence = release;
            worker.Task = null;
            worker.ReservedUnits = 0;
        }

        private void UpdateTasks()
        {
            int untilSupper = Day * BeatsPerDay - Beat;
            foreach (var worker in workers)
            {
                var task = worker.Task;
                if (task == null) continue;
                if (Complete) ReleaseTask(worker, "season ended");
                else if (!task.IsProduction)
                {
                    string failure = Eligibility(task, Array.IndexOf(workers, worker), untilSupper);
                    if (failure != null) ReleaseTask(worker, failure);
                }
            }
            foreach (var task in tasks)
            {
                if (task.Closed) continue;
                var owner = Array.Find(workers, w => w.Task == task);
                if (Complete || (owner == null && task.InTransit == 0))
                {
                    task.Reason = Complete ? "The season ended before completion." : BlockedReason(task, untilSupper);
                    task.State = task.Reason == null ? TaskState.Pending : TaskState.Blocked;
                }
                else
                {
                    task.Reason = ForestPaused && task.Kind == VillageTaskKind.Wood
                        ? "Forest work is paused. Packed wood can still arrive." : null;
                    task.State = task.Progress > 0 || task.InTransit > 0 ? TaskState.InProgress : TaskState.Claimed;
                }
            }
        }

        private string BlockedReason(VillageTask task, int untilSupper)
        {
            if (task.Kind == VillageTaskKind.Wood && ForestPaused) return "Forest work is paused.";
            if (task.Kind == VillageTaskKind.Preservation && !GranaryBuilt) return "Requires a completed Granary.";
            if (!task.IsProduction && task.Kind != VillageTaskKind.Care) return Eligibility(task, BuilderIndex, untilSupper);
            string reason = "Awaiting a resident at the village.";
            for (int i = 0; i < workers.Length; i++)
            {
                string failure = Eligibility(task, i, untilSupper);
                if (failure == null) return null;
                if (workers[i].Alive && workers[i].Travel.Location == Place.Village) reason = failure;
            }
            return reason;
        }
    }
}
