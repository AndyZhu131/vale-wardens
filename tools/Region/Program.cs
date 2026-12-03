using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ValeWardens.Region;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] == "--help")
        {
            Console.WriteLine("play [--seed N] [--record FILE] [--emotion [--model FILE]]");
            Console.WriteLine("run [--seed N] [--priority Balanced|Food|Fuel] [--change BEAT:PRIORITY] [--visit BEAT:PLACE]");
            Console.WriteLine("    [--season|--tasks] [--build BEAT:Granary|Hearth] [--until BEAT] [--trace] [--record FILE]");
            Console.WriteLine("    [--emotion [--model FILE] [--feedback AFTER:EVENT:MoreConcern|LessConcern]]");
            Console.WriteLine("replay FILE [--trace]");
            return 0;
        }
        try
        {
            RegionReplay replay;
            bool trace = false;
            string recordPath = null, modelPath = null;
            if (args[0] == "replay" && (args.Length == 2 || (args.Length == 3 && args[2] == "--trace")))
            {
                using var input = File.OpenText(args[1]);
                replay = RegionReplay.Read(input);
                trace = args.Length == 3;
            }
            else if (args[0] == "run" || args[0] == "play")
            {
                bool interactive = args[0] == "play";
                bool season = interactive;
                bool taskSeason = interactive;
                int seed = 4;
                int? through = null;
                var orders = new List<RegionOrder>();
                var feedback = new List<EmotionFeedback>();
                bool useEmotion = false;
                for (int i = 1; i < args.Length; i++)
                {
                    string item = args[i];
                    if (interactive && item != "--seed" && item != "--record" && item != "--emotion" && item != "--model")
                        throw new ArgumentException($"Use {item} with run, or enter commands after starting play.");
                    if (item == "--season" || item == "--tasks")
                    {
                        season = true;
                        if (item == "--tasks") taskSeason = true;
                        continue;
                    }
                    if (item == "--trace")
                    {
                        trace = true;
                        continue;
                    }
                    if (item == "--emotion")
                    {
                        useEmotion = true;
                        continue;
                    }
                    if (item == "--coach" || item == "--save-model" || item == "--before-feedback")
                        throw new ArgumentException("Escort action coaching is archival. See docs/region-preference.md.");
                    if (i + 1 == args.Length) throw new ArgumentException($"Missing value for {item}.");
                    string value = args[++i];
                    switch (item)
                    {
                        case "--seed": seed = Number(value); break;
                        case "--priority":
                            orders.Add(new RegionOrder(0, OrderKind.Priority, (int)Named<Priority>(value)));
                            break;
                        case "--change":
                        case "--visit":
                        case "--build":
                            var pieces = value.Split(':');
                            if (pieces.Length != 2) throw new ArgumentException($"Use {item} BEAT:VALUE.");
                            orders.Add(item switch
                            {
                                "--change" => new RegionOrder(Number(pieces[0]), OrderKind.Priority, (int)Named<Priority>(pieces[1])),
                                "--visit" => new RegionOrder(Number(pieces[0]), OrderKind.RequestVisit, (int)Named<Place>(pieces[1])),
                                _ => new RegionOrder(Number(pieces[0]), OrderKind.Build, (int)Named<VillageProject>(pieces[1]))
                            });
                            break;
                        case "--until": through = Number(value); break;
                        case "--record": recordPath = value; break;
                        case "--model":
                            if (modelPath != null) throw new ArgumentException("Choose one emotion model file.");
                            modelPath = value;
                            break;
                        case "--feedback":
                            var fields = value.Split(':');
                            if (fields.Length != 3) throw new ArgumentException("Use --feedback AFTER:EVENT:APPRAISAL.");
                            feedback.Add(new EmotionFeedback(Number(fields[0]), Number(fields[1]), Named<CareAppraisal>(fields[2])));
                            break;
                        default: throw new ArgumentException($"Unknown option {item}.");
                    }
                }
                if (!useEmotion && (feedback.Count > 0 || modelPath != null))
                    throw new ArgumentException("Model files and emotion appraisals require --emotion.");
                var weights = EmotionWeights.Candidate;
                if (modelPath != null)
                {
                    using var model = File.OpenText(modelPath);
                    weights = EmotionWeights.Read(model);
                }
                if (!season && (through.HasValue || orders.Any(order => order.Kind == OrderKind.Build)))
                    throw new ArgumentException("--build and --until require --season or --tasks.");
                var emotion = useEmotion ? new RegionEmotion(weights, feedback) : null;
                if (interactive)
                {
                    if (recordPath != null && File.Exists(recordPath))
                        throw new IOException("Choose a new recording path.");
                    replay = SeasonConsole.Play(seed, emotion);
                    Save(recordPath, replay);
                    return 0;
                }
                replay = new RegionReplay(seed, orders, emotion,
                    taskSeason ? RegionScenario.TaskSeason : season ? RegionScenario.Season : RegionScenario.Watch, through);
            }
            else throw new ArgumentException("Use play, run or replay. See --help.");

            var world = replay.Play();
            Save(recordPath, replay);
            if (world.Scenario != RegionScenario.Watch)
            {
                SeasonConsole.Status(world);
                SeasonConsole.Ledger(world);
                if (world.UsesTasks) SeasonConsole.Tasks(world);
            }
            else
            {
                Console.WriteLine($"Seed {world.Seed}, {world.Day} days, priority {world.Priority}: " +
                    $"{(world.Stable ? "stable" : "strained")}, {world.Survivors}/3 alive, {world.Food} food, {world.Wood} wood, " +
                    $"{world.UnfedMeals} missed meals, {world.Injuries} injuries.");
            }
            Console.WriteLine($"{world.Events.Count(e => e.Kind == EventKind.Rescue)} rescues, " +
                $"{world.Events.Count(e => e.Kind == EventKind.Assist)} reciprocal assists, " +
                $"{world.Events.Count(e => e.Kind == EventKind.Shield)} injuries averted by shielding.");
            if (world.EmotionModel.HasValue)
            {
                Console.WriteLine($"Guardian emotion v1 weights (retention aid injury appraisal) {world.EmotionModel.Value}; " +
                    $"{world.EmotionChanges.Count(c => c.Appraisal.HasValue)} accepted appraisals.");
                if (trace)
                    foreach (var e in world.EmotionChanges)
                        Console.WriteLine($"Concern beat={e.Beat} {world.Workers[e.Person].Name} {e.Before}->{e.After} " +
                            $"from {e.Experience} #{e.SourceEvent}{(e.Appraisal.HasValue ? $" ({e.Appraisal})" : "")}.");
            }
            if (trace)
                foreach (var e in world.Events)
                    PrintEvent(e);
            return 0;
        }
        catch (Exception error) when (error is ArgumentException || error is IOException || error is InvalidDataException ||
            error is UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static void Save(string path, RegionReplay replay)
    {
        if (path == null) return;
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew));
        replay.Write(output);
    }

    internal static void PrintEvent(RegionEvent e) =>
        Console.WriteLine($"#{e.Id} beat={e.Beat} {e.Kind} {e.Text}{(e.Evidence == 0 ? "" : $" [evidence #{e.Evidence}]")}");

    internal static int Number(string value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture,
        out int n) ? n : throw new ArgumentException("Expected a whole number.");

    internal static T Named<T>(string value) where T : struct, Enum
    {
        foreach (var name in Enum.GetNames(typeof(T)))
            if (string.Equals(name, value, StringComparison.OrdinalIgnoreCase)) return Enum.Parse<T>(name);
        throw new ArgumentException($"Unknown {typeof(T).Name}: {value}.");
    }
}
