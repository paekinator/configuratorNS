using System.Collections.Generic;

/// <summary>
/// Headless checks for the start screen's presets and intent reading: every
/// preset is a valid space target with a unique id, and the plain-language
/// parser lands on the goal and sizes a person would expect.
/// </summary>
public static class StartIntentSelfTest
{
    public static int RunAll(out List<string> failures)
    {
        var list = new List<string>();
        failures = list;
        int total = 0;
        void Check(bool ok, string label)
        {
            total++;
            if (!ok)
                list.Add("StartIntent: " + label);
        }

        var ids = new HashSet<string>();
        foreach (StartGoal goal in StartPresets.All)
        {
            Check(ids.Add(goal.Id), $"preset id {goal.Id} is unique");
            Check(goal.Size.IsValid, $"preset {goal.Id} is a valid space size");
            Check(goal.Keywords != null && goal.Keywords.Length > 0, $"preset {goal.Id} has keywords");
            Check(!string.IsNullOrEmpty(goal.SizeQuestion) && !string.IsNullOrEmpty(goal.SizeIntro),
                $"preset {goal.Id} asks its size question");
        }
        Check(StartPresets.Find("bedroom") != null && StartPresets.Find("nope") == null, "presets are found by id");

        StartIntent.Reading wall = StartIntent.Read("A 3.6 m wall in my bedroom with a wardrobe and shelves");
        Check(wall.Goal != null && wall.Goal.Id == "wardrobe", "the longest keyword wins: a wardrobe for the bedroom");
        Check(wall.SizeCount == 1 && wall.WidthMm == 3600, "3.6 m reads as 3600 mm");

        StartIntent.Reading room = StartIntent.Read("fit out my home office, about 3 by 2.4 metres");
        Check(room.Goal != null && room.Goal.Id == "office", "home office is a space goal");
        Check(room.SizeCount == 2 && room.WidthMm == 3000 && room.DepthMm == 2400, "bare small numbers read as metres");
        SpacePlanningTarget merged = StartIntent.SizeFor(room, room.Goal);
        Check(merged.WidthMm == 3000 && merged.DepthMm == 2400 && merged.HeightMm == room.Goal.HeightMm,
            "typed sizes lay over the preset, the rest stays");

        StartIntent.Reading mm = StartIntent.Read("shelving 1200 x 350 x 1800");
        Check(mm.Goal != null && mm.Goal.Id == "shelving" && mm.SizeCount == 3 &&
              mm.WidthMm == 1200 && mm.DepthMm == 350 && mm.HeightMm == 1800,
            "three bare large numbers read as millimetres in W, D, H order");

        StartIntent.Reading cm = StartIntent.Read("a bench 60 cm deep");
        Check(cm.Goal != null && cm.Goal.Id == "seating" && cm.WidthMm == 600, "60 cm reads as 600 mm");

        StartIntent.Reading none = StartIntent.Read("something wonderful");
        Check(!none.HasGoal && none.SizeCount == 0, "an unknown sentence reads as no goal");
        Check(!StartIntent.Read("").HasGoal, "an empty line reads as no goal");

        StartIntent.Reading plural = StartIntent.Read("two desks for the studio");
        Check(plural.Goal != null && plural.Goal.Id == "workshop", "studio outranks desk by length, plurals match");

        return total;
    }
}
