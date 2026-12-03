using System;
using System.Collections.Generic;
using System.Linq;
using ValeWardens.Region;
using static Program;

internal static class SeasonConsole
{
    internal static RegionReplay Play(int seed, RegionEmotion emotion)
    {
        var world = new RegionVillage(seed, null, weights: emotion?.Weights, scenario: RegionScenario.TaskSeason);
        var orders = new List<RegionOrder>();
        Console.WriteLine("Keep all three residents alive through day 12, finish a project and heat the village on days 10 to 12.");
        Console.WriteLine("Finish with 3 food and 4 heat units. Aim for those reserves by day 4, before the first cold spell.");
        if (emotion != null) Console.WriteLine($"Optional guardian emotion weights {emotion.Weights}.");
        Help();
        Status(world);
        while (true)
        {
            if (!Console.IsInputRedirected) Console.Write("> ");
            string line = Console.ReadLine();
            if (line == null) break;
            var words = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            try
            {
                string command = words[0].ToLowerInvariant();
                switch (command)
                {
                    case "help" when words.Length == 1: Help(); break;
                    case "status" when words.Length == 1: Status(world); break;
                    case "projects" when words.Length == 1: Projects(world); break;
                    case "tasks" when words.Length == 1: Tasks(world); break;
                    case "task" when words.Length == 2: Tasks(world, Number(words[1])); break;
                    case "ledger" when words.Length == 1: Ledger(world); break;
                    case "quit" when words.Length == 1:
                        return new RegionReplay(seed, orders, emotion, world.Scenario, world.Beat);
                    case "log" when words.Length <= 2:
                        foreach (var entry in world.Events.Skip(Math.Max(0, world.Events.Count - Count(words, 20))))
                            PrintEvent(entry);
                        break;
                    case "step" when words.Length <= 2: Advance(world, Count(words, 1)); break;
                    case "day" when words.Length == 1:
                        Advance(world, RegionVillage.BeatsPerDay - world.Beat % RegionVillage.BeatsPerDay);
                        break;
                    case "priority" when words.Length == 2:
                        Post(world, orders, OrderKind.Priority, (int)Named<Priority>(words[1]));
                        break;
                    case "visit" when words.Length == 2:
                        Post(world, orders, OrderKind.RequestVisit, (int)Named<Place>(words[1]));
                        break;
                    case "build" when words.Length == 2:
                        Post(world, orders, OrderKind.Build, (int)Named<VillageProject>(words[1]));
                        break;
                    case "produce" when words.Length == 2:
                        Post(world, orders, OrderKind.Produce, (int)Named<Material>(words[1]));
                        break;
                    case "research" when words.Length == 2 && words[1].Equals("Preservation", StringComparison.OrdinalIgnoreCase):
                        Post(world, orders, OrderKind.Research, 0);
                        break;
                    case "care" when words.Length == 1:
                        Post(world, orders, OrderKind.Care, 0);
                        break;
                    case "rank" when words.Length == 3:
                        Post(world, orders, OrderKind.Rank, Number(words[1]), (int)Named<TaskRank>(words[2]));
                        break;
                    case "role" when words.Length == 3:
                        int index = world.Workers.ToList().FindIndex(w => w.Name.Equals(words[1], StringComparison.OrdinalIgnoreCase));
                        Post(world, orders, OrderKind.Role, index, (int)Named<WorkRole>(words[2]));
                        break;
                    case "pause" when words.Length == 2 && words[1].Equals("Forest", StringComparison.OrdinalIgnoreCase):
                    case "resume" when words.Length == 2 && words[1].Equals("Forest", StringComparison.OrdinalIgnoreCase):
                        Post(world, orders, OrderKind.ForestPause, command == "pause" ? 1 : 0);
                        break;
                    case "cancel" when words.Length == 2:
                        Post(world, orders, OrderKind.Cancel, Number(words[1]));
                        break;
                    default: Console.WriteLine("Unknown command or arguments. Enter help for commands."); break;
                }
            }
            catch (ArgumentException error) { Console.WriteLine(error.Message); }
        }
        return new RegionReplay(seed, orders, emotion, world.Scenario, world.Beat);
    }

    private static void Help()
    {
        Console.WriteLine("status | projects | ledger | log [COUNT] | step [BEATS] | day | quit");
        Console.WriteLine("tasks | task ID | build Granary|Hearth | produce Food|Wood | research Preservation | care");
        Console.WriteLine("priority Balanced|Food|Fuel | rank ID Low|Normal|High | cancel ID");
        Console.WriteLine("role NAME Flexible|Food|Fuel|Building|Care | pause Forest | resume Forest");
        Console.WriteLine("visit Farm|Forest|Den posts a request Graywing can choose to follow.");
        Console.WriteLine("Each accepted order advances one beat. Enter day to advance to the next supper.");
    }

    private static int Count(string[] words, int fallback)
    {
        int count = words.Length == 2 ? Number(words[1]) : fallback;
        if (count < 1) throw new ArgumentException("Choose a positive count.");
        return count;
    }

    private static void Post(RegionVillage world, List<RegionOrder> orders, OrderKind kind, int value, int argument = 0)
    {
        var order = new RegionOrder(world.Beat, kind, value, argument);
        if (!world.Queue(order, out string rejection))
        {
            Console.WriteLine(rejection);
            return;
        }
        orders.Add(order);
        Advance(world, 1);
    }

    private static void Advance(RegionVillage world, int count)
    {
        if (world.Complete)
        {
            Console.WriteLine("The season has ended. Enter ledger or log to review the outcome.");
            return;
        }
        int start = world.Events.Count, dusks = world.Dusks.Count;
        for (int i = 0; i < count && world.Advance(); i++) { }
        for (int i = start; i < world.Events.Count; i++)
        {
            var e = world.Events[i];
            switch (e.Kind)
            {
                case EventKind.Order:
                case EventKind.Injury:
                case EventKind.Rescue:
                case EventKind.Assist:
                case EventKind.Shield:
                case EventKind.Death:
                case EventKind.ProjectStarted:
                case EventKind.ProjectWork:
                case EventKind.ProjectFinished:
                case EventKind.TaskPosted:
                case EventKind.TaskDone:
                case EventKind.TaskCancelled:
                case EventKind.Spoilage: PrintEvent(e); break;
            }
        }
        for (int i = dusks; i < world.Dusks.Count; i++) PrintDusk(world.Dusks[i]);
        Status(world);
    }

    internal static void Status(RegionVillage world)
    {
        int decisionDay = Math.Min(world.Beat / RegionVillage.BeatsPerDay + 1, RegionVillage.SeasonDays);
        Console.WriteLine($"Seed {world.Seed} | beat {world.Beat}/{world.EndBeat} | day {decisionDay} | {world.Priority} priority");
        Console.WriteLine($"Store {world.Food} food ({world.FoodStorage} protected overnight), {world.Wood} wood " +
            $"({world.HeatReserve} heat units). {world.Survivors}/3 alive, {world.UnfedMeals} missed meals, " +
            $"{world.ColdExposures} cold exposures, {world.Injuries} injuries.");
        if (!world.Complete)
        {
            Console.WriteLine("Evening forecast " + string.Join(", ",
                Enumerable.Range(decisionDay, Math.Min(3, RegionVillage.SeasonDays - decisionDay + 1))
                    .Select(day => $"day {day} {(world.ColdOn(day) ? "cold" : "mild")}")));
        }
        foreach (var p in world.Workers)
        {
            string position = p.Alive ? Location(p.Travel) : "deceased";
            string health = !p.Alive ? "" : (p.Carried ? ", carried by Graywing" : "") +
                (p.WoundedUntil > world.Beat ? $", wounded until beat {p.WoundedUntil}" : "") +
                (p.ColdUntil > world.Beat ? $", cold until beat {p.ColdUntil}" : "");
            Console.WriteLine($"{p.Name} at {position}{health}, carrying {p.Food} food and {p.Wood} wood" +
                $"{(p.PackedMeal ? " plus a road meal" : "")}, {p.Hunger} consecutive missed meals." +
                (world.UsesTasks ? $" Role {p.Role}, fatigue {p.Fatigue}/{RegionVillage.ResidentFatigueLimit}." +
                    (p.ClaimedTaskId.HasValue ? $" Task {p.ClaimedTaskId}." : "") +
                    (p.CargoTaskId.HasValue ? $" {p.CargoUnits} gathered for task {p.CargoTaskId}." : "") : ""));
        }
        Console.WriteLine($"Graywing at {Location(world.Guardian)}, {world.Stamina}/{RegionVillage.MaxStamina} stamina.");
        Console.WriteLine($"Granary {ProjectStatus(world, VillageProject.Granary)} | Hearth {ProjectStatus(world, VillageProject.Hearth)}");
        if (world.UsesTasks)
            Console.WriteLine($"Forest work {(world.ForestPaused ? "paused" : "open")} | " +
                $"{world.Tasks.Count(t => t.State != TaskState.Done && t.State != TaskState.Cancelled)} open tasks. Enter tasks for details.");
        if (world.Complete)
        {
            Console.WriteLine($"{world.FinalWarmEvenings}/{RegionVillage.SeasonDays - RegionVillage.FinalColdStart + 1} final cold evenings heated.");
            Console.WriteLine($"Reserve target is {RegionVillage.FoodReserveTarget} food and {RegionVillage.HeatReserveTarget} heat units.");
            Console.WriteLine(world.Stable ? "Season goal met." : "Season goal unmet.");
        }
    }

    private static string Location(Traveller traveller) => traveller.Destination.HasValue
        ? $"the road to {traveller.Destination} (arrives beat {traveller.ArrivalBeat})"
        : traveller.Location.ToString();

    private static void Projects(RegionVillage world)
    {
        foreach (VillageProject project in Enum.GetValues(typeof(VillageProject)))
        {
            var plan = ProjectPlan.For(project);
            string effect = project == VillageProject.Granary ? "Protects 10 food at supper instead of 5."
                : "Each wood supplies two heat units. Mild evenings need one and cold evenings need two.";
            Console.WriteLine($"{project} | {ProjectStatus(world, project)} | " +
                $"{plan.Food} food, {plan.Wood} wood, {plan.Work} work beats. {effect}");
        }
        Console.WriteLine("Ivo works at the village on eligible mornings, up to two beats a day when supper food is in store.");
        Console.WriteLine("Only one paid construction can be underway. Committed supplies are consumed at the first shift.");
        Console.WriteLine("Preservation requires Granary, one wood and two Ivo shifts. It protects two more food overnight.");
    }

    internal static void Tasks(RegionVillage world, int? id = null)
    {
        var selected = world.Tasks.Where(t => !id.HasValue || t.Id == id.Value).ToArray();
        if (selected.Length == 0)
        {
            Console.WriteLine(id.HasValue ? $"No task {id}." : "No village tasks posted.");
            return;
        }
        foreach (var task in selected)
        {
            var owners = world.Workers.Where(p => p.ClaimedTaskId == task.Id)
                .Select(p => p.Name + (p.ReservedUnits > 0 ? $" ({p.ReservedUnits} reserved)" : ""));
            string progress = task.State == TaskState.InProgress ? "In progress" : task.State.ToString();
            Console.WriteLine($"Task {task.Id} {task.Kind} | {progress} | {task.Rank} | {task.Progress}/{task.Target}" +
                $" | owners {string.Join(", ", owners.DefaultIfEmpty("none"))} ({task.Capacity} slots)" +
                (task.InTransit > 0 ? $" | {task.InTransit} in packs" : "") +
                (task.MaterialsCommitted ? " | materials spent" : "") +
                (task.Reason != null ? $" | {task.Reason}" : ""));
        }
    }

    private static string ProjectStatus(RegionVillage world, VillageProject project)
    {
        if (world.ActiveProject == project)
            return $"underway, {world.ProjectWork}/{ProjectPlan.For(project).Work} work beats";
        bool built = project == VillageProject.Granary ? world.GranaryBuilt : world.HearthBuilt;
        return built ? "built" : "unbuilt";
    }

    internal static void Ledger(RegionVillage world)
    {
        if (world.Dusks.Count == 0) Console.WriteLine("No suppers have settled.");
        foreach (var dusk in world.Dusks) PrintDusk(dusk);
        if (world.Dusks.Count >= RegionVillage.FirstColdEnd)
        {
            var first = world.Dusks.Skip(RegionVillage.ReadinessDay).Take(RegionVillage.FirstColdEnd - RegionVillage.ReadinessDay);
            Console.WriteLine($"First cold spell | {first.Sum(d => d.MissedMeals)} missed meals, {first.Sum(d => d.ColdExposures)} cold exposures.");
        }
        if (world.Complete)
        {
            var last = world.Dusks.Skip(RegionVillage.FinalColdStart - 1);
            Console.WriteLine($"Final cold spell | {last.Sum(d => d.MissedMeals)} missed meals, {last.Sum(d => d.ColdExposures)} cold exposures.");
        }
        foreach (var e in world.Events.Where(e => e.Kind == EventKind.ProjectStarted || e.Kind == EventKind.ProjectFinished))
            PrintEvent(e);
        Console.WriteLine($"Harvested {world.HarvestedFood} food and {world.HarvestedWood} wood. " +
            $"Used {world.Eaten} meals and {world.Burned} fuel. Invested {world.InvestedFood} food and {world.InvestedWood} wood. " +
            $"{world.SpoiledFood} food spoiled. Lost packs held {world.LostFood} food and {world.LostWood} wood.");
    }

    private static void PrintDusk(VillageDusk dusk)
    {
        Console.WriteLine($"Day {dusk.Day} supper | {dusk.Survivors}/3 alive | {dusk.Food} food, {dusk.Wood} wood, " +
            $"{dusk.HeatReserve} heat units | {(dusk.Cold ? "cold evening" : "mild evening")}, " +
            $"{(dusk.Heated ? "hearth warm" : "hearth cold")} | {dusk.MissedMeals} missed meals, {dusk.ColdExposures} exposures" +
            (dusk.Day == RegionVillage.ReadinessDay ? $" | first reserve target {(dusk.Ready ? "met" : "unmet")}" : ""));
    }
}
