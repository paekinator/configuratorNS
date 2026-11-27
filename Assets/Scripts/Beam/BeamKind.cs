public enum BeamKind
{
    Unknown = 0,
    V = 1,
    H = 2,
    TwistH = 3,
    /// <summary>
    /// Load Bearing Bar (L*): places exactly like an H beam (peg into a
    /// free hole, same span scale) but is not a frame member — it never
    /// forms or splits panel bays and may sit inside a panelled opening.
    /// </summary>
    LoadBearing = 4
}

public enum TwistEndAllowed
{
    Unassigned = 0,
    VOnly = 1,
    HOnly = 2
}