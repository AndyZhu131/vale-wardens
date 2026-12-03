using System;
using System.Collections.Generic;

namespace ValeWardens.Region
{
    public enum Place { Village, Farm, Forest, Den }
    public enum Priority { Balanced, Food, Fuel }
    public enum Material { Food, Wood }
    public enum OrderKind { Priority, RequestVisit, Build, Produce, Research, Care, Rank, Role, ForestPause, Cancel }
    public enum ActionKind { Wait, Rest, Travel, Lift, Screen }
    public enum EventKind
    {
        Dawn, Order, WorkChoice, Pack, Depart, Arrive, Harvest, Deliver, Injury, Recovery, Lift, Rescue,
        Assist, Follow, Screen, Shield, Dinner, Cold, Death, Finish,
        ProjectStarted, ProjectWork, ProjectFinished, Spoilage,
        TaskPosted, TaskClaimed, TaskReleased, TaskProgress, TaskDone, TaskCancelled
    }

    [Flags]
    internal enum RelationshipUse { Neither = 0, Residents = 1, Graywing = 2, Both = 3 }

    public readonly struct RegionOrder
    {
        public readonly int Beat, Value, Argument;
        public readonly OrderKind Kind;

        public RegionOrder(int beat, OrderKind kind, int value, int argument = 0)
        {
            Beat = beat;
            Kind = kind;
            Value = value;
            Argument = argument;
        }
    }

    public readonly struct RegionEvent
    {
        public readonly int Id, Beat, Evidence;
        public readonly EventKind Kind;
        public readonly string Text;

        internal RegionEvent(int id, int beat, EventKind kind, string text, int evidence)
        {
            Id = id;
            Beat = beat;
            Kind = kind;
            Text = text;
            Evidence = evidence;
        }
    }

    public sealed class Traveller
    {
        internal Place Site = Place.Village;
        public Place? Destination { get; internal set; }
        public int ArrivalBeat { get; internal set; }
        public Place? Location => Destination.HasValue ? (Place?)null : Site;
    }

    public sealed class Worker
    {
        public string Name { get; }
        public Traveller Travel { get; } = new Traveller();
        public bool Alive { get; internal set; } = true;
        public int Hunger { get; internal set; }
        public int Food { get; internal set; }
        public int Wood { get; internal set; }
        public bool PackedMeal { get; internal set; }
        public int Load => Food + Wood + (PackedMeal ? 1 : 0);
        public int Trust { get; internal set; }
        public int Familiarity => Concern / EmotionWeights.Unit;
        internal int Concern;
        public bool Carried { get; internal set; }
        public int WoundedUntil { get; internal set; }
        public int Fatigue { get; internal set; }
        public WorkRole Role { get; internal set; }
        public int? ClaimedTaskId => Task?.Id;
        public int ReservedUnits { get; internal set; }
        public int? CargoTaskId => CargoTask?.Id;
        public int CargoUnits { get; internal set; }
        internal VillageTask Task, CargoTask;
        internal int TaskClaimEvent;
        internal int ColdUntil, RescueEvidence, FamiliarityEvidence;
        internal int WorkEvidence, InjuryEvidence, LiftEvidence, LastWorked;
        internal bool Assisted;
        internal Place? WorkSite;
        internal Material Job;

        internal Worker(string name) { Name = name; }
    }

    public readonly struct LocalWorker
    {
        public readonly int Index, Load, Familiarity;
        public readonly bool Wounded, Working;

        internal LocalWorker(int index, int load, int familiarity, bool wounded, bool working)
        {
            Index = index;
            Load = load;
            Familiarity = familiarity;
            Wounded = wounded;
            Working = working;
        }
    }

    public readonly struct GuardianObservation
    {
        public readonly Place Location;
        public readonly Place? Request;
        public readonly int Stamina, FamiliarDeparture, BeatsToSupper;
        public readonly bool Carrying, SeesShortage;
        public readonly IReadOnlyList<LocalWorker> Nearby;

        internal GuardianObservation(Place location, Place? request, int stamina, bool carrying,
            bool seesShortage, IReadOnlyList<LocalWorker> nearby, int familiarDeparture, int beatsToSupper)
        {
            Location = location;
            Request = request;
            Stamina = stamina;
            Carrying = carrying;
            SeesShortage = seesShortage;
            Nearby = nearby;
            FamiliarDeparture = familiarDeparture;
            BeatsToSupper = beatsToSupper;
        }
    }

    public readonly struct GuardianAction
    {
        public readonly ActionKind Kind;
        public readonly Place Target;
        public readonly int Person;

        public GuardianAction(ActionKind kind, Place target = Place.Village, int person = -1)
        {
            Kind = kind;
            Target = target;
            Person = person;
        }
    }

    public interface IRegionGuardianPolicy
    {
        GuardianAction Choose(GuardianObservation view);
    }

    public sealed class RegionGuardianRules : IRegionGuardianPolicy
    {
        public GuardianAction Choose(GuardianObservation view)
        {
            if (view.Carrying)
                return new GuardianAction(view.Stamina >= 3 ? ActionKind.Travel : ActionKind.Rest);
            if (view.Stamina < 3) return new GuardianAction(ActionKind.Rest);
            LocalWorker? candidate = null;
            foreach (var worker in view.Nearby)
                if (worker.Wounded && worker.Load <= RegionVillage.LiftLimit &&
                    (!candidate.HasValue || worker.Familiarity > candidate.Value.Familiarity))
                    candidate = worker;
            if (candidate.HasValue)
                return new GuardianAction(ActionKind.Lift, person: candidate.Value.Index);
            if (view.Location == Place.Forest)
                foreach (var worker in view.Nearby)
                    if (worker.Working && worker.Familiarity > 0)
                        return new GuardianAction(ActionKind.Screen, person: worker.Index);
            if (view.Location != Place.Village) return new GuardianAction(ActionKind.Travel);
            if (view.Request.HasValue && view.Request != Place.Village)
                return new GuardianAction(ActionKind.Travel, view.Request.Value);
            if (view.FamiliarDeparture >= 0)
                return new GuardianAction(ActionKind.Travel, Place.Forest, view.FamiliarDeparture);
            if (view.SeesShortage) return new GuardianAction(ActionKind.Travel, Place.Forest);
            return new GuardianAction(ActionKind.Rest);
        }
    }
}
