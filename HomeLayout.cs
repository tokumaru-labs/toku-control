namespace TokuControl;

// Keep stable IDs independent of localized titles, column counts and old window coordinates.
public sealed class HomeLayout
{
    internal static readonly string[] Primary = ["devices", "audio", "clock", "system", "launcher", "crt"];
    internal static readonly string[] Defaults = [.. Primary, "monitors", "network", "processes", "gpu", "sensors", "globe", "pipes", "terminal"];

    public List<string> Main { get; set; } = [.. Defaults];
    public List<string> Hidden { get; set; } = [];

    internal void Normalize()
    {
        Main = (Main ?? []).Intersect(Defaults).Union(Defaults).ToList();
        Hidden = (Hidden ?? []).Intersect(Primary).ToList();
    }

    // Land in the target's slot in either direction. Unselected cards keep their
    // relative order, so switching a monitor off and on never loses the card.
    internal bool Move(string id, string target)
    {
        int index = Main.IndexOf(target);
        if (id == target || index < 0 || !Main.Remove(id)) return false;
        Main.Insert(index, id);
        return true;
    }
}
