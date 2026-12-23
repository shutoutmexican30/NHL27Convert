// FanaticsFabricFix --target <game> [--words twentyfour,twentyfive] [--kit team/word ...] [--scan] [--apply]
//   Finds installed NHL kits' jersey base colour sheets and reports how much of each is drawn with the Adidas weave's dot
//   layers (shoulder-yoke holes, underarm dimple mesh; see AdidasFabric). With --apply it sets those pixels to the plain
//   body fabric on the chosen kits (default: every NHL team's Fanatics 26-27 home/away, words twentyfour/twentyfive) and
//   writes them with TextureSlots.Apply (backup, every copy, read-back; restores on failure). Only the alpha changes;
//   colour, normal, shine, logos, stamps and databases are not touched. Without --apply nothing is written.
//   --scan lists every NHL kit folder (stock Adidas kits show their yoke/underarm share for comparison).
using System.Text.RegularExpressions;
using Suite.Core;
using Suite.Core.Frostbite;

string? Value(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
var target = Value("--target");
if (string.IsNullOrWhiteSpace(target)) { Console.Error.WriteLine("usage: FanaticsFabricFix --target <game> [--words a,b] [--kit team/word] [--scan] [--apply]"); return 2; }
string game = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar);
bool apply = WriteGate.Allowed(args), scan = args.Contains("--scan");
var settings = SuiteSettings.Load();
foreach (var original in new[] { settings.Nhl24GameDir, settings.Nhl24BaseDir, settings.Nhl24UpdateDir, settings.Nhl24ReadView })
    if (apply && !string.IsNullOrWhiteSpace(original) && string.Equals(Path.GetFullPath(original).TrimEnd(Path.DirectorySeparatorChar), game, StringComparison.OrdinalIgnoreCase))
    { Console.Error.WriteLine("REFUSED: that is the original game. Use a test copy."); return 1; }
Oodle.Ensure(settings);

var words = (Value("--words") ?? "twentyfour,twentyfive").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
var kits = args.Select((a, i) => (a, i)).Where(x => x.a == "--kit" && x.i + 1 < args.Length).Select(x => args[x.i + 1].Trim('/').ToLowerInvariant()).ToHashSet();

Console.WriteLine("Reading the game's bundles...");
var index = BundleIndex.Build(game);
var sheet = new Regex(@"^content/character/skater/league/nhl/([a-z0-9]+)/adidas/([a-z0-9]+)/jersey_adidas_\1_\2_base_color$");
var found = index.ResByName.Keys.Select(n => (Name: n, M: sheet.Match(n))).Where(x => x.M.Success)
    .Select(x => (x.Name, Team: x.M.Groups[1].Value, Word: x.M.Groups[2].Value)).OrderBy(x => x.Team).ThenBy(x => x.Word).ToList();
bool Chosen((string Name, string Team, string Word) k) => kits.Count > 0 ? kits.Contains($"{k.Team}/{k.Word}") : words.Contains(k.Word);

string work = SuitePaths.Ensure(Path.Combine(SuitePaths.Local, "fanatics-fabric-fix"));
var writes = new List<TextureReplacement>();
int clean = 0;
foreach (var k in found)
{
    bool chosen = Chosen(k);
    if (!chosen && !scan) continue;
    Rgba sheetImage;
    try { var s = TextureSlots.Read(game, index, k.Name); sheetImage = Ps4Codec.DecodeSlices(s.Res, s.Stock)[0]; }
    catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException) { Console.WriteLine($"  {k.Team}/{k.Word}: unreadable ({e.Message})"); continue; }
    double share = AdidasFabric.DotShare(sheetImage);
    string tag = chosen ? (share > 0.0005 ? "FIX " : "ok  ") : "    ";
    Console.WriteLine($"{tag}{k.Team}/{k.Word}: body {AdidasFabric.Body(sheetImage)}, yoke/underarm dot fabric {share:P2}");
    if (!chosen) continue;
    if (share <= 0.0005) { clean++; continue; }
    var fixedImage = AdidasFabric.WithoutDots(sheetImage, out _);
    string png = Path.Combine(work, $"{k.Team}_{k.Word}_jersey_base_color.png");
    ImageIO.SavePng(fixedImage, png);
    writes.Add(new TextureReplacement(k.Name, png));
}
Console.WriteLine($"{writes.Count} jersey sheet(s) to fix, {clean} already clean. PNGs in {work}");
if (kits.Count > 0 && found.Count(Chosen) < kits.Count) Console.WriteLine("  some --kit folders were not found: " + string.Join(", ", kits.Where(x => !found.Any(f => $"{f.Team}/{f.Word}" == x))));
if (writes.Count == 0) return 0;
if (!apply) { Console.WriteLine("dry run: add --apply to write them (test copy first, game closed)."); return 0; }
var (ok, message, _) = TextureSlots.Apply(game, writes, Console.WriteLine);
Console.WriteLine(message);
if (!ok) return 1;
// Read back what the game now holds.
var after = BundleIndex.Build(game);
int left = 0;
foreach (var w in writes)
{
    var s = TextureSlots.Read(game, after, w.Slot);
    double share = AdidasFabric.DotShare(Ps4Codec.DecodeSlices(s.Res, s.Stock)[0]);
    if (share > 0.0005) { left++; Console.WriteLine($"  STILL DOTTED {w.Slot}: {share:P2}"); }
}
Console.WriteLine(left == 0 ? "All fixed sheets read back without dot fabric." : $"{left} sheet(s) still show dot fabric.");
return left == 0 ? 0 : 1;
