using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>What a person is here to make: a space to fill, or a product to design.</summary>
public enum StartGoalKind
{
    Space,
    Product
}

/// <summary>
/// One answer to "What are you making?": a room type or a product type, with
/// the size it usually has and the words people use for it.
///
/// The sizes are ordinary Australian room and furniture envelopes, in whole
/// millimetres, and they are a STARTING POINT the person edits on the next
/// screen — never a constraint. For a product the size is the most room it
/// may take up (the alcove, the wall, the corner), which is what the fit
/// check compares the build against.
/// </summary>
public sealed class StartGoal
{
    public string Id;
    public string Label;
    public StartGoalKind Kind;
    public int WidthMm;
    public int DepthMm;
    public int HeightMm;

    /// <summary>Words that pick this goal out of a typed sentence, lower case.</summary>
    public string[] Keywords;

    public SpacePlanningTarget Size =>
        new SpacePlanningTarget { WidthMm = WidthMm, DepthMm = DepthMm, HeightMm = HeightMm };

    public string SizeQuestion => Kind == StartGoalKind.Space
        ? "Your " + Label.ToLowerInvariant()
        : "Where will the " + Label.ToLowerInvariant() + " go?";

    public string SizeIntro => Kind == StartGoalKind.Space
        ? "The width, depth and height you have, in millimetres. Change any of them; the room is drawn on the floor."
        : "The most room it may take, in millimetres. The fit against this is checked as you build.";
}

/// <summary>
/// The chips on the start screen and their preset sizes. One table, so the
/// wording, the keywords and the numbers are edited in one place.
/// </summary>
public static class StartPresets
{
    public static readonly StartGoal[] All =
    {
        // Spaces: W × D × H of the room, floor to ceiling.
        Goal("bedroom", "Bedroom", StartGoalKind.Space, 3600, 3000, 2400, "bedroom", "bed room", "guest room", "kids room", "nursery"),
        Goal("office", "Home office", StartGoalKind.Space, 3000, 2400, 2400, "home office", "office", "study", "workspace", "work from home"),
        Goal("living", "Living room", StartGoalKind.Space, 4500, 3600, 2400, "living room", "living", "lounge", "family room", "sitting room"),
        Goal("retail", "Retail wall", StartGoalKind.Space, 4000, 600, 2700, "retail", "shop", "store", "showroom", "boutique", "retail wall"),
        Goal("workshop", "Workshop", StartGoalKind.Space, 4000, 3000, 2700, "workshop", "garage", "studio", "shed", "maker space"),
        Goal("space", "Other space", StartGoalKind.Space, 3000, 3000, 2400, "room", "space", "hallway", "corridor", "kitchen", "bathroom", "laundry"),

        // Products: the envelope the piece may fill.
        Goal("shelving", "Shelving", StartGoalKind.Product, 900, 350, 1800, "shelving", "shelves", "shelf", "bookcase", "bookshelf", "book case", "rack"),
        Goal("desk", "Desk or table", StartGoalKind.Product, 1400, 700, 750, "desk", "table", "workbench", "work bench", "counter", "bench top"),
        Goal("bed", "Bed frame", StartGoalKind.Product, 1600, 2050, 450, "bed frame", "bedframe", "bed", "daybed", "bunk"),
        Goal("wardrobe", "Wardrobe", StartGoalKind.Product, 1800, 600, 2200, "wardrobe", "closet", "cupboard", "storage", "cabinet", "dresser", "locker"),
        Goal("seating", "Seating", StartGoalKind.Product, 600, 600, 450, "seating", "chair", "bench", "stool", "seat", "sofa"),
        Goal("display", "Display fixture", StartGoalKind.Product, 1200, 450, 1800, "display", "fixture", "stand", "plinth", "gondola", "point of sale"),
        Goal("product", "Other product", StartGoalKind.Product, 1200, 600, 1200, "product", "piece", "furniture", "unit", "module", "structure"),
    };

    public static StartGoal Find(string id)
    {
        foreach (StartGoal goal in All)
            if (goal.Id == id)
                return goal;
        return null;
    }

    public static IEnumerable<StartGoal> Of(StartGoalKind kind)
    {
        foreach (StartGoal goal in All)
            if (goal.Kind == kind)
                yield return goal;
    }

    static StartGoal Goal(string id, string label, StartGoalKind kind, int w, int d, int h, params string[] keywords) =>
        new StartGoal { Id = id, Label = label, Kind = kind, WidthMm = w, DepthMm = d, HeightMm = h, Keywords = keywords };
}

/// <summary>
/// Reads a typed line such as "a 3.6 m wall in my bedroom with a wardrobe"
/// into a goal and, when it names them, sizes. This is where intention
/// enters the configurator; the rules here are deliberately plain so they
/// are predictable, and a generator can replace them later behind the same
/// signature without the screen changing.
///
/// The goal is the LONGEST keyword that occurs in the text, so "wardrobe"
/// beats "bedroom" in the sentence above: the person is making a wardrobe,
/// and the bedroom is where it goes. Numbers become millimetres by unit
/// (m, cm, mm); a bare number is metres when small, millimetres when large.
/// </summary>
public static class StartIntent
{
    public struct Reading
    {
        public StartGoal Goal;
        public int WidthMm;
        public int DepthMm;
        public int HeightMm;
        /// <summary>How many sizes the text gave, 0 to 3, in W, D, H order.</summary>
        public int SizeCount;

        public bool HasGoal => Goal != null;
    }

    static readonly Regex Number = new Regex(
        @"(\d+(?:[.,]\d+)?)\s*(millimetres?|millimeters?|centimetres?|centimeters?|metres?|meters?|mm|cm|m)?(?![a-z])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static Reading Read(string text)
    {
        var reading = new Reading();
        if (string.IsNullOrWhiteSpace(text))
            return reading;

        string lower = " " + text.ToLowerInvariant().Trim() + " ";

        // Longest keyword wins; ties go to the earlier table entry.
        int best = 0;
        foreach (StartGoal goal in StartPresets.All)
        {
            foreach (string keyword in goal.Keywords)
            {
                if (keyword.Length <= best)
                    continue;
                if (lower.Contains(" " + keyword + " ") || lower.Contains(" " + keyword + "s ") ||
                    lower.Contains(" " + keyword + ",") || lower.Contains(" " + keyword + "."))
                {
                    best = keyword.Length;
                    reading.Goal = goal;
                }
            }
        }

        var sizes = new List<int>(3);
        foreach (Match m in Number.Matches(lower))
        {
            if (sizes.Count == 3)
                break;
            string raw = m.Groups[1].Value.Replace(',', '.');
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                continue;
            string unit = m.Groups[2].Value.ToLowerInvariant();
            double mm;
            if (unit.StartsWith("mm") || unit.StartsWith("milli"))
                mm = value;
            else if (unit.StartsWith("cm") || unit.StartsWith("centi"))
                mm = value * 10.0;
            else if (unit.StartsWith("m"))
                mm = value * 1000.0;
            else if (value <= 20.0)
                mm = value * 1000.0;        // "3.6 by 2.4" reads as metres
            else if (value < 100.0)
                mm = value * 10.0;          // "60 deep" reads as centimetres
            else
                mm = value;                 // "1200" reads as millimetres
            int rounded = (int)System.Math.Round(mm);
            if (rounded >= 1 && rounded <= 50000)
                sizes.Add(rounded);
        }

        if (sizes.Count > 0) reading.WidthMm = sizes[0];
        if (sizes.Count > 1) reading.DepthMm = sizes[1];
        if (sizes.Count > 2) reading.HeightMm = sizes[2];
        reading.SizeCount = sizes.Count;
        return reading;
    }

    /// <summary>The goal's preset with whatever sizes the text supplied laid over it.</summary>
    public static SpacePlanningTarget SizeFor(Reading reading, StartGoal goal)
    {
        SpacePlanningTarget size = goal.Size;
        if (reading.SizeCount > 0) size.WidthMm = reading.WidthMm;
        if (reading.SizeCount > 1) size.DepthMm = reading.DepthMm;
        if (reading.SizeCount > 2) size.HeightMm = reading.HeightMm;
        return size;
    }
}
