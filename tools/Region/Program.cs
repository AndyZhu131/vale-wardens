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
            Console.WriteLine("run [--seed N] [--priority Balanced|Food|Fuel] [--change BEAT:PRIORITY] [--visit BEAT:PLACE] [--trace] [--record FILE]");
            Console.WriteLine("    [--coach Rule|Frozen|Online] [--model FILE] [--feedback AFTER:DECISION:Follow|Rest:Encourage|Discourage]");
            Console.WriteLine("    [--save-model FILE] [--before-feedback DECISION]");
            Console.WriteLine("replay FILE [--trace]");
            return 0;
        }
        try
        {
            RegionReplay replay;
            bool trace = false;
            string recordPath = null, saveModel = null, modelPath = null;
            int? beforeFeedback = null;
            if (args[0] == "replay" && (args.Length == 2 || (args.Length == 3 && args[2] == "--trace")))
            {
                using var input = File.OpenText(args[1]);
                replay = RegionReplay.Read(input);
                trace = args.Length == 3;
            }
            else if (args[0] == "run")
            {
                int seed = 4;
                var orders = new List<RegionOrder>();
                var feedback = new List<EscortFeedback>();
                PreferenceMode? coach = null;
                for (int i = 1; i < args.Length; i++)
                {
                    string item = args[i];
                    if (item == "--trace")
                    {
                        trace = true;
                        continue;
                    }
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
                            var pieces = value.Split(':');
                            if (pieces.Length != 2) throw new ArgumentException($"Use {item} BEAT:VALUE.");
                            bool change = item == "--change";
                            orders.Add(new RegionOrder(Number(pieces[0]), change ? OrderKind.Priority : OrderKind.RequestVisit,
                                change ? (int)Named<Priority>(pieces[1]) : (int)Named<Place>(pieces[1])));
                            break;
                        case "--record": recordPath = value; break;
                        case "--coach": coach = Named<PreferenceMode>(value); break;
                        case "--model": modelPath = value; break;
                        case "--feedback":
                            var fields = value.Split(':');
                            if (fields.Length != 4) throw new ArgumentException("Use --feedback AFTER:DECISION:ACTION:VERDICT.");
                            feedback.Add(new EscortFeedback(Number(fields[0]), Number(fields[1]),
                                Named<EscortChoice>(fields[2]), Named<FeedbackVerdict>(fields[3])));
                            break;
                        case "--save-model": saveModel = value; break;
                        case "--before-feedback": beforeFeedback = Number(value); break;
                        default: throw new ArgumentException($"Unknown option {item}.");
                    }
                }
                if (!coach.HasValue && (feedback.Count > 0 || modelPath != null || saveModel != null))
                    throw new ArgumentException("Escort options require an explicit --coach mode.");
                if (beforeFeedback.HasValue && saveModel == null)
                    throw new ArgumentException("--before-feedback requires --save-model.");
                if (recordPath != null && saveModel != null &&
                    string.Equals(Path.GetFullPath(recordPath), Path.GetFullPath(saveModel), StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Use different paths for a run record and a model file.");
                var weights = PreferenceWeights.Initial;
                if (modelPath != null)
                {
                    using var model = File.OpenText(modelPath);
                    weights = PreferenceWeights.Read(model);
                }
                replay = new RegionReplay(seed, orders,
                    coach.HasValue ? new RegionCoaching(coach.Value, weights, feedback) : null);
            }
            else throw new ArgumentException("Use run or replay. See --help.");

            var world = replay.Play();
            if (saveModel != null)
            {
                var weights = world.Preference.Weights;
                if (beforeFeedback.HasValue)
                {
                    var update = world.Preference.Updates.Where(e => e.Feedback.DecisionBeat == beforeFeedback.Value).ToArray();
                    if (update.Length != 1) throw new ArgumentException("No accepted feedback on that decision.");
                    weights = update[0].Before;
                }
                using var output = new StreamWriter(new FileStream(saveModel, FileMode.CreateNew));
                weights.Write(output);
            }
            if (recordPath != null)
            {
                using var output = new StreamWriter(new FileStream(recordPath, FileMode.CreateNew));
                replay.Write(output);
            }
            Console.WriteLine($"Seed {world.Seed}, {world.Day} days, priority {world.Priority}: " +
                $"{(world.Stable ? "stable" : "strained")}, {world.Survivors}/3 alive, {world.Food} food, {world.Wood} wood, " +
                $"{world.UnfedMeals} missed meals, {world.Injuries} injuries.");
            Console.WriteLine($"{world.Events.Count(e => e.Kind == EventKind.Rescue)} rescues, " +
                $"{world.Events.Count(e => e.Kind == EventKind.Assist)} reciprocal assists, " +
                $"{world.Events.Count(e => e.Kind == EventKind.Shield)} injuries averted by shielding.");
            if (world.Preference != null)
            {
                var preference = world.Preference;
                Console.WriteLine($"Escort {preference.Mode}: {preference.Episodes.Count} settled choices, {preference.Updates.Count} accepted feedback, " +
                    $"weights (bias reserve late) {preference.Weights}.");
                if (trace)
                    foreach (var e in preference.Episodes)
                        Console.WriteLine($"Escort beat={e.Beat} {e.Action} from action #{e.ActionEvent}; " +
                            $"reserve={e.Reserve} late={e.Late} score={e.Score}.");
            }
            if (trace)
                foreach (var e in world.Events)
                    Console.WriteLine($"#{e.Id} beat={e.Beat} {e.Kind} {e.Text}{(e.Evidence == 0 ? "" : $" [evidence #{e.Evidence}]")}");
            return 0;
        }
        catch (Exception error) when (error is ArgumentException || error is IOException || error is InvalidDataException ||
            error is UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static int Number(string value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture,
        out int n) ? n : throw new ArgumentException("Expected a whole number.");

    private static T Named<T>(string value) where T : struct, Enum
    {
        foreach (var name in Enum.GetNames(typeof(T)))
            if (string.Equals(name, value, StringComparison.OrdinalIgnoreCase)) return Enum.Parse<T>(name);
        throw new ArgumentException($"Unknown {typeof(T).Name}: {value}.");
    }
}
