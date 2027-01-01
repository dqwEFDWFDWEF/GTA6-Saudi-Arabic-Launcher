using System.Text;

// Builds a LAR1 string pack (used by the GTA VI Arabic runtime hook) from a
// human-readable English -> Saudi Arabic TSV and the game's English text index (en-US.tsv).
// LAR1 layout:
//   "LAR1" | u32 version=1 | u32 count | u32 flags (1 = shape RTL)
//   count * { u32 joaat hash, u32 offset, u32 len }  (strictly ascending by hash)
//   blob of NUL-terminated UTF-8 strings (offset+len points to the string bytes, followed by NUL)

if (args.Length < 3)
{
    Console.WriteLine("Usage: PackBuilder <translations.tsv> <en-US.tsv> <output.bin>");
    return 1;
}

string transPath = args[0];
string indexPath = args[1];
string outPath = args[2];

var dict = new Dictionary<string, string>(StringComparer.Ordinal);
int lineNo = 0;
foreach (var raw in File.ReadLines(transPath, Encoding.UTF8))
{
    lineNo++;
    if (raw.Length == 0 || raw.StartsWith('#') || raw.StartsWith('\uFEFF')) continue;
    int tab = raw.IndexOf('\t');
    if (tab < 1 || tab == raw.Length - 1)
    {
        Console.WriteLine($"WARN {lineNo}: missing tab: {raw}");
        continue;
    }
    string en = raw[..tab].Trim();
    string ar = raw[(tab + 1)..].Trim();
    if (!dict.TryAdd(en, ar))
        Console.WriteLine($"WARN {lineNo}: duplicate English source: {en}");
}

// hash -> (English, Arabic). If several English rows share a hash, last wins (report it).
var byHash = new Dictionary<uint, (string En, string Ar)>();
var index = new Dictionary<string, List<uint>>(StringComparer.Ordinal);

using (var sr = new StreamReader(indexPath, Encoding.UTF8))
{
    string? header = sr.ReadLine();
    string? line;
    while ((line = sr.ReadLine()) != null)
    {
        var c = line.Split('\t');
        if (c.Length < 7) continue;
        if (!uint.TryParse(c[3], System.Globalization.NumberStyles.HexNumber, null, out uint hash)) continue;
        string text = c[6];
        if (!index.TryGetValue(text, out var list)) index[text] = list = new List<uint>();
        list.Add(hash);
    }
}

int missing = 0;
foreach (var (en, ar) in dict)
{
    if (!index.TryGetValue(en, out var hashes))
    {
        Console.WriteLine($"MISS {en}");
        missing++;
        continue;
    }
    foreach (uint h in hashes)
    {
        if (byHash.TryGetValue(h, out var prev))
            Console.WriteLine($"HASH COLLISION {h:X8}: '{prev.En}' vs '{en}'");
        byHash[h] = (en, ar);
    }
}

var sorted = byHash.OrderBy(kv => kv.Key).ToList();
using var ms = new MemoryStream();
using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
{
    bw.Write(Encoding.ASCII.GetBytes("LAR1"));
    bw.Write(1u);
    bw.Write((uint)sorted.Count);
    bw.Write(1u); // flags: bit0 = shape_rtl
    // reserve full index table (count * 12 bytes)
    for (int i = 0; i < sorted.Count; i++) { bw.Write(0u); bw.Write(0u); bw.Write(0u); }

    var blob = new MemoryStream();
    long indexStart = 16;
    for (int i = 0; i < sorted.Count; i++)
    {
        uint hash = sorted[i].Key;
        byte[] utf8 = Encoding.UTF8.GetBytes(sorted[i].Value.Ar);
        if (utf8.Length > 0xFFFF) throw new Exception($"String too long for hash {hash:X8}");
        int offset = (int)blob.Length;
        blob.Write(utf8);
        blob.WriteByte(0);
        ms.Position = indexStart + (long)i * 12;
        bw.Write(hash);
        bw.Write((uint)offset);
        bw.Write((uint)utf8.Length);
    }

    // write blob after the full index table (never at 16+count*4)
    ms.Position = indexStart + (long)sorted.Count * 12;
    bw.Write(blob.ToArray());
}

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
File.WriteAllBytes(outPath, ms.ToArray());
Console.WriteLine($"OK: {dict.Count} phrases -> {sorted.Count} hash entries -> {outPath} ({ms.Length} bytes), missing={missing}");
return missing == 0 ? 0 : 2;
