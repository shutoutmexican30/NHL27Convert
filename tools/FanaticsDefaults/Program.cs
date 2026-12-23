// FanaticsDefaults --target <game> [--apply] [--undo]
//   Every NHL club's Fanatics 26-27 kits (style 2, variant 25 home / 24 away) become its default home and away, shown under
//   the old defaults' names ("Home"/"Away", not a separate "Fanatics" slot); the old default kits are hidden (active 0,
//   isdefault 0), not deleted, so a team has no duplicate home/away (owner, 2026-12-21 and 2026-12-23).
//   Written into all five roster databases (nhl_game, initial_experience, entry_draft, expansion_draft, threes_campaign),
//   every copy each (base, update and online layers) edited from its own bytes, so they stay consistent (DB sync rule).
//   No variant is renumbered, no row added or removed, no asset moved. Backup first, every copy read back, restored on any
//   failure; the old values are saved per game so --undo puts them back exactly. Without --apply it only prints the plan.
//   Test copies only: the original game in the suite settings is refused. Close the game first.
//   The 11-16 version (KitDefaults, removed 11-26) kept the old kits visible and edited only two databases.
using System.Text.Json;
using Suite.Core;
using Suite.Core.Frostbite;
using Suite.Rosters;

string? Value(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
var targetArg = Value("--target");
if (string.IsNullOrWhiteSpace(targetArg)) { Console.Error.WriteLine("usage: FanaticsDefaults --target <game> [--apply] [--undo]"); return 2; }
string game = Path.GetFullPath(targetArg).TrimEnd(Path.DirectorySeparatorChar);
bool apply = WriteGate.Allowed(args), undo = args.Contains("--undo");
var settings = SuiteSettings.Load();
foreach (var original in new[] { settings.Nhl24GameDir, settings.Nhl24BaseDir, settings.Nhl24UpdateDir, settings.Nhl24ReadView })
    if (!string.IsNullOrWhiteSpace(original) && string.Equals(Path.GetFullPath(original).TrimEnd(Path.DirectorySeparatorChar), game, StringComparison.OrdinalIgnoreCase))
    { Console.Error.WriteLine("REFUSED: that is the original game. Use a test copy."); return 1; }
Oodle.Ensure(settings);
if (apply)
{
    if (ApplyTarget.RunningGame() is { } running) { Console.Error.WriteLine($"Close the game first ({running})."); return 1; }
    var problems = ApplyTarget.Problems(game);
    if (problems.Count > 0) { Console.Error.WriteLine("Refused: " + string.Join("; ", problems)); return 1; }
}

string undoPath = Path.Combine(SuitePaths.Ensure(Path.Combine(SuitePaths.Roaming, "data")),
    "fanatics_defaults_undo_" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(game.ToLowerInvariant())))[..10] + ".json");
var legacy = new LegacyFiles(game, settings);
string meta = Path.Combine(SuitePaths.Ensure(Path.Combine(SuitePaths.Local, "meta-cache")), "nhl_game-meta.xml");
File.WriteAllBytes(meta, legacy.Read("gamemodes/database/t3db/nhl_game-meta.xml"));

// Which databases carry the jersey table.
var dbs = new List<string>();
foreach (var name in RosterSyncRun.Databases)
{
    try
    {
        var db = T3Db.Load(legacy.Read(RosterSyncRun.LegacyName(name)), meta);
        if (db.Tables.ContainsKey("stockteamjerseys")) dbs.Add(name); else Console.WriteLine($"{name}: no stockteamjerseys table; left alone");
    }
    catch (InvalidDataException e) { Console.WriteLine($"{name}: not in this game ({e.Message}); left alone"); }
}

Dictionary<string, List<RowState>> saved;
if (undo)
{
    if (!File.Exists(undoPath)) { Console.Error.WriteLine("Nothing to undo for this game: " + undoPath); return 1; }
    saved = JsonSerializer.Deserialize<Dictionary<string, List<RowState>>>(File.ReadAllText(undoPath))!;
    foreach (var (name, rows) in saved) Console.WriteLine($"{name}: {rows.Count} row(s) to put back");
}
else
{
    saved = [];
    List<int>? reference = null;
    foreach (var name in dbs)
    {
        var db = T3Db.Load(legacy.Read(RosterSyncRun.LegacyName(name)), meta);
        var before = Plan.Make(db, out var lines);
        saved[name] = before;
        Console.WriteLine($"== {name}");
        lines.ForEach(l => Console.WriteLine("  " + l));
        var teams = before.Select(s => s.TeamId).Distinct().Order().ToList();
        if (reference is null) reference = teams;
        else if (!reference.SequenceEqual(teams))
            Console.WriteLine($"  NOTE: {name} changes teams [{string.Join(",", teams)}], nhl_game [{string.Join(",", reference)}] (each database is edited from its own rows)");
    }
    if (saved.Values.All(v => v.Count == 0)) { Console.WriteLine("Nothing to change: Fanatics kits are already the only defaults."); return 0; }
}
if (!apply) { Console.WriteLine("dry run: add --apply to write (test copy, game closed)."); return 0; }

var edits = new Dictionary<string, Func<byte[], byte[]>>(StringComparer.Ordinal);
foreach (var name in dbs.Where(saved.ContainsKey))
{
    var rows = saved[name];
    edits[RosterSyncRun.LegacyName(name)] = bytes =>
    {
        var db = T3Db.Load((byte[])bytes.Clone(), meta);
        if (undo) Plan.Restore(db, rows); else Plan.Make(db, out _);
        return db.Save();
    };
}
string backup = ApplyTarget.Backup(game, null);
Console.WriteLine("backup: " + backup);
try
{
    foreach (var line in legacy.ReplaceEach(edits)) Console.WriteLine("DB: " + line);
    var check = new LegacyFiles(game, settings);
    foreach (var name in edits.Keys.Select(k => dbs.First(d => RosterSyncRun.LegacyName(d) == k)))
    {
        int copies = 0;
        foreach (var copy in check.ReadAll(RosterSyncRun.LegacyName(name), everyToc: true))
        {
            copies++;
            var db = T3Db.Load(copy, meta);
            var t = db.Tables["stockteamjerseys"];
            foreach (var team in saved[name].Select(s => s.TeamId).Distinct())
                if (Plan.IsFanaticsDefault(db, t, team) == undo) throw new InvalidDataException($"{name}: team {team} did not read back.");
            if (undo)
                foreach (var s in saved[name])
                    if (Plan.State(db, t, s.TeamId, s.Variant) != s) throw new InvalidDataException($"{name}: team {s.TeamId} variant {s.Variant} was not put back exactly.");
        }
        Console.WriteLine($"{name}: {copies} cop{(copies == 1 ? "y" : "ies")} read back");
    }
}
catch (Exception e)
{
    ApplyTarget.RestoreFromBackup(game, backup);
    Console.Error.WriteLine("Not done, game restored from the backup: " + e.Message);
    return 1;
}
if (undo) File.Delete(undoPath); else File.WriteAllText(undoPath, JsonSerializer.Serialize(saved));
Console.WriteLine(undo ? "The old defaults are back." : $"Fanatics kits are the default home/away; the old defaults are hidden. Undo: --undo (saved in {undoPath}). Backup: {backup}");
return 0;

public sealed record RowState(int TeamId, int Variant, long IsDefault, long Active, long OrderId, long LocString);

public static class Plan
{
    const int Style = 2, FanaticsHome = 25, FanaticsAway = 24, NhlClubs = 32;

    static IEnumerable<int> TeamRows(T3Db db, T3Db.Table t, int team) =>
        Enumerable.Range(0, t.InUse).Where(r => db.GetInt(t, r, "teamid") == team && db.GetInt(t, r, "style") == Style);

    /// <summary>The kit's row; a team listed twice for the same kit (an older test install) uses its first row.</summary>
    public static int? Row(T3Db db, T3Db.Table t, int team, int variant) =>
        TeamRows(db, t, team).Where(r => db.GetInt(t, r, "variant") == variant).Select(r => (int?)r).FirstOrDefault();

    /// <summary>The team's visible default rows of one colour that are not the Fanatics kits, the primary (lowest orderid) first.</summary>
    static List<int> OldDefaults(T3Db db, T3Db.Table t, int team, bool light) => TeamRows(db, t, team)
        .Where(r => db.GetInt(t, r, "isdefault") == 1 && db.GetInt(t, r, "active") == 1 && (db.GetInt(t, r, "islightcolor") == 1) == light
            && db.GetInt(t, r, "variant") is not (FanaticsHome or FanaticsAway))
        .OrderBy(r => db.GetInt(t, r, "orderid")).ThenBy(r => r).ToList();

    public static bool IsFanaticsDefault(T3Db db, T3Db.Table t, int team) =>
        Row(db, t, team, FanaticsHome) is int h && Row(db, t, team, FanaticsAway) is int a
        && db.GetInt(t, h, "isdefault") == 1 && db.GetInt(t, a, "isdefault") == 1 && db.GetInt(t, h, "active") == 1 && db.GetInt(t, a, "active") == 1
        && OldDefaults(db, t, team, false).Count == 0 && OldDefaults(db, t, team, true).Count == 0;

    public static RowState State(T3Db db, T3Db.Table t, int team, int variant)
    {
        int r = Row(db, t, team, variant) ?? throw new InvalidDataException($"team {team} has no variant {variant}");
        return new RowState(team, variant, db.GetInt(t, r, "isdefault"), db.GetInt(t, r, "active"), db.GetInt(t, r, "orderid"), db.GetInt(t, r, "locstring"));
    }

    /// <summary>Applies the change to one database; returns the touched rows' previous values. <paramref name="lines"/> says what changed per team.</summary>
    public static List<RowState> Make(T3Db db, out List<string> lines)
    {
        var t = db.Tables["stockteamjerseys"];
        var before = new List<RowState>();
        lines = [];
        // The usual Home / Away name labels: the most common label of the clubs' visible non-Fanatics default kits.
        long? UsualLabel(bool light)
        {
            var labels = Enumerable.Range(0, NhlClubs).SelectMany(team => OldDefaults(db, t, team, light)).Select(r => db.GetInt(t, r, "locstring")).ToList();
            return labels.Count == 0 ? null : labels.GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key;
        }
        long? usualHome = UsualLabel(false), usualAway = UsualLabel(true);
        for (int team = 0; team < NhlClubs; team++)
        {
            if (Row(db, t, team, FanaticsHome) is not int home || Row(db, t, team, FanaticsAway) is not int away) { lines.Add($"team {team}: no Fanatics 25/24 rows; skipped"); continue; }
            if (IsFanaticsDefault(db, t, team))
            {
                // Already the defaults (an earlier swap): only the name label may still be the Fanatics kit's own. It takes
                // the usual Home/Away label (else the team's original variant 0/1 row's), so the slot reads Home/Away.
                var relabel = new List<(int Fan, long Label)>();
                foreach (var (fan, v, usual) in new[] { (home, 0, usualHome), (away, 1, usualAway) })
                {
                    long? label = usual ?? (Row(db, t, team, v) is int orig ? db.GetInt(t, orig, "locstring") : null);
                    if (label is long l && l != db.GetInt(t, fan, "locstring")) relabel.Add((fan, l));
                }
                if (relabel.Count == 0) continue;
                foreach (var (fan, label) in relabel) { before.Add(State(db, t, team, (int)db.GetInt(t, fan, "variant"))); db.SetInt(t, fan, "locstring", label); }
                lines.Add($"team {team}: Fanatics already default; name label(s) set to " + string.Join("/", relabel.Select(x => x.Label)));
                continue;
            }
            if (db.GetInt(t, home, "islightcolor") != 0 || db.GetInt(t, away, "islightcolor") != 1)
            { lines.Add($"team {team}: Fanatics home/away colour flags are not dark/light; skipped (check by hand)"); continue; }
            var oldHomes = OldDefaults(db, t, team, light: false);
            var oldAways = OldDefaults(db, t, team, light: true);
            if (oldHomes.Count == 0 || oldAways.Count == 0) { lines.Add($"team {team}: no visible default {(oldHomes.Count == 0 ? "home" : "away")} to take over; skipped"); continue; }
            foreach (int row in new[] { home, away }.Concat(oldHomes).Concat(oldAways))
                before.Add(State(db, t, team, (int)db.GetInt(t, row, "variant")));
            // The Fanatics kits take the old primary pair's place in the list and its name label.
            foreach (var (fan, old) in new[] { (home, oldHomes[0]), (away, oldAways[0]) })
            {
                long order = db.GetInt(t, old, "orderid"), label = db.GetInt(t, old, "locstring");
                db.SetInt(t, fan, "isdefault", 1); db.SetInt(t, fan, "active", 1);
                db.SetInt(t, fan, "orderid", order); db.SetInt(t, fan, "locstring", label);
            }
            foreach (int row in oldHomes.Concat(oldAways)) { db.SetInt(t, row, "isdefault", 0); db.SetInt(t, row, "active", 0); }
            lines.Add($"team {team}: Fanatics 25/24 default (labels {db.GetInt(t, home, "locstring")}/{db.GetInt(t, away, "locstring")}); hidden old default(s) "
                + string.Join(",", oldHomes.Concat(oldAways).Select(r => db.GetInt(t, r, "variant"))));
        }
        return before;
    }

    public static void Restore(T3Db db, IEnumerable<RowState> before)
    {
        var t = db.Tables["stockteamjerseys"];
        foreach (var s in before)
        {
            int r = Row(db, t, s.TeamId, s.Variant) ?? throw new InvalidDataException($"team {s.TeamId} has no variant {s.Variant}");
            db.SetInt(t, r, "isdefault", s.IsDefault); db.SetInt(t, r, "active", s.Active);
            db.SetInt(t, r, "orderid", s.OrderId); db.SetInt(t, r, "locstring", s.LocString);
        }
    }
}
