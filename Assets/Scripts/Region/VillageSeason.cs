using System;

namespace ValeWardens.Region
{
    public enum RegionScenario { Watch, Season, TaskSeason }
    public enum VillageProject { Granary, Hearth }

    public readonly struct ProjectPlan
    {
        public readonly int Food, Wood, Work;

        private ProjectPlan(int food, int wood, int work)
        {
            Food = food;
            Wood = wood;
            Work = work;
        }

        public static ProjectPlan For(VillageProject project)
        {
            switch (project)
            {
                case VillageProject.Granary:
                case VillageProject.Hearth: return new ProjectPlan(2, 4, 4);
                default: throw new ArgumentOutOfRangeException(nameof(project));
            }
        }
    }

    public readonly struct VillageDusk
    {
        public readonly int Day, Food, Wood, Survivors, MissedMeals, ColdExposures, HeatReserve;
        public readonly bool Cold, Heated;

        internal VillageDusk(int day, int food, int wood, int survivors, int missedMeals, int coldExposures,
            int heatReserve, bool cold, bool heated)
        {
            Day = day;
            Food = food;
            Wood = wood;
            Survivors = survivors;
            MissedMeals = missedMeals;
            ColdExposures = coldExposures;
            HeatReserve = heatReserve;
            Cold = cold;
            Heated = heated;
        }

        public bool Ready => Survivors == 3 && Food >= RegionVillage.FoodReserveTarget && HeatReserve >= RegionVillage.HeatReserveTarget;
    }
}
