using System.Globalization;
using System.Text;

// Usage:
//   FullPackBuilder <en-US.tsv> <msa_base.bin> <out_pack.bin> <out_translation_dir> [manual_overrides.tsv]
// Builds:
//   - full LAR1 pack (all hashes from en-US; Arabic from MSA base, fallback to English)
//   - clear editable TSV files split by category in out_translation_dir
// manual_overrides.tsv format (optional): hash<TAB>arabic   OR   english<TAB>arabic

if (args.Length < 4)
{
    Console.WriteLine("Usage: FullPackBuilder <en-US.tsv> <msa_base.bin> <out_pack.bin> <out_translation_dir> [manual_overrides.tsv]");
    return 1;
}

string enPath = args[0];
string msaBinPath = args[1];
string outPack = args[2];
string outDir = args[3];
string? overridesPath = args.Length > 4 ? args[4] : null;

static Dictionary<uint, string> ReadLar1(string path)
{
    byte[] data = File.ReadAllBytes(path);
    if (data.Length < 16 || Encoding.ASCII.GetString(data, 0, 4) != "LAR1")
        throw new Exception("Invalid LAR1: " + path);
    int count = (int)BitConverter.ToUInt32(data, 8);
    int blob = 16 + count * 12;
    var map = new Dictionary<uint, string>(count);
    for (int i = 0; i < count; i++)
    {
        int b = 16 + i * 12;
        uint hash = BitConverter.ToUInt32(data, b);
        int off = (int)BitConverter.ToUInt32(data, b + 4);
        int len = (int)BitConverter.ToUInt32(data, b + 8);
        map[hash] = Encoding.UTF8.GetString(data, blob + off, len);
    }
    return map;
}

static void WriteLar1(string path, List<(uint Hash, string Text)> sorted)
{
    using var ms = new MemoryStream();
    using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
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
        byte[] utf8 = Encoding.UTF8.GetBytes(sorted[i].Text);
        if (utf8.Length > 0xFFFF) utf8 = Encoding.UTF8.GetBytes(sorted[i].Text[..Math.Min(sorted[i].Text.Length, 20000)]);
        int off = (int)blob.Length;
        blob.Write(utf8);
        blob.WriteByte(0);
        ms.Position = indexStart + (long)i * 12;
        bw.Write(sorted[i].Hash);
        bw.Write((uint)off);
        bw.Write((uint)utf8.Length);
    }

    // write blob after the full index table (never at 16+count*4)
    ms.Position = indexStart + (long)sorted.Count * 12;
    bw.Write(blob.ToArray());
    bw.Flush();

    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    File.WriteAllBytes(path, ms.ToArray());
}

Console.WriteLine("Loading MSA base...");
var msa = ReadLar1(msaBinPath);
Console.WriteLine($"MSA base entries: {msa.Count}");

// Optional manual overrides: hash<TAB>arabic or english<TAB>arabic
var overrideByHash = new Dictionary<uint, string>();
var overrideByEnglish = new Dictionary<string, string>(StringComparer.Ordinal);
if (!string.IsNullOrWhiteSpace(overridesPath) && File.Exists(overridesPath))
{
    foreach (var raw in File.ReadLines(overridesPath, Encoding.UTF8))
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith('#')) continue;
        int tab = raw.IndexOf('\t');
        if (tab <= 0 || tab == raw.Length - 1) continue;
        string left = raw[..tab].Trim();
        string right = raw[(tab + 1)..].Trim();
        if (right.Length == 0) continue;
        if (uint.TryParse(left, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint h))
            overrideByHash[h] = right;
        else
            overrideByEnglish[left] = right;
    }
    Console.WriteLine($"Overrides: {overrideByHash.Count} by hash, {overrideByEnglish.Count} by english");
}

// Read en-US.tsv
Console.WriteLine("Reading en-US.tsv...");
var rows = new List<(uint Hash, string Group, string Label, string Category, string English)>(600000);
using (var sr = new StreamReader(enPath, Encoding.UTF8))
{
    string? header = sr.ReadLine(); // skip header
    string? line;
    while ((line = sr.ReadLine()) != null)
    {
        // columns: id, group, table, hash, label, category, text, variants
        // split limited to 8
        var c = line.Split('\t');
        if (c.Length < 7) continue;
        if (!uint.TryParse(c[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash)) continue;
        string group = c.Length > 1 ? c[1] : "";
        string label = c.Length > 4 ? c[4] : "";
        string category = c.Length > 5 ? c[5] : "";
        string text = c[6];
        rows.Add((hash, group, label, category, text));
    }
}
Console.WriteLine($"Rows: {rows.Count}");

// Build English->Arabic map from MSA base (for missing-hash fallback by same text)
Console.WriteLine("Building English->Arabic fallback map...");
var enToAr = new Dictionary<string, string>(StringComparer.Ordinal);
foreach (var r in rows)
{
    if (msa.TryGetValue(r.Hash, out var ma) && !enToAr.ContainsKey(r.English))
        enToAr[r.English] = ma;
}
Console.WriteLine($"English->Arabic map: {enToAr.Count}");

// Build final map (last wins not needed; hashes are unique per row but keep deterministic)
var final = new Dictionary<uint, string>(rows.Count);
int fromMsa = 0, fromOverrideHash = 0, fromOverrideEn = 0, fromEnMap = 0, fallbackEn = 0;
foreach (var r in rows)
{
    string arabic;
    if (overrideByHash.TryGetValue(r.Hash, out var oh)) { arabic = oh; fromOverrideHash++; }
    else if (overrideByEnglish.TryGetValue(r.English, out var oe)) { arabic = oe; fromOverrideEn++; }
    else if (msa.TryGetValue(r.Hash, out var ma)) { arabic = ma; fromMsa++; }
    else if (enToAr.TryGetValue(r.English, out var ea)) { arabic = ea; fromEnMap++; }
    else { arabic = r.English; fallbackEn++; } // fallback: keep English so entry exists
    final[r.Hash] = arabic;
}

// Also include any MSA entries not present in en-US (rare) so nothing is lost
int extraFromMsa = 0;
foreach (var kv in msa)
{
    if (!final.ContainsKey(kv.Key)) { final[kv.Key] = kv.Value; extraFromMsa++; }
}

Console.WriteLine($"Final entries: {final.Count} (msa={fromMsa}, overrideHash={fromOverrideHash}, overrideEn={fromOverrideEn}, enMap={fromEnMap}, fallbackEn={fallbackEn}, extraMsaOnly={extraFromMsa})");

// Write pack
var sorted = final.Select(kv => (kv.Key, kv.Value)).OrderBy(x => x.Key).ToList();
WriteLar1(outPack, sorted);
Console.WriteLine($"Wrote pack: {outPack} ({new FileInfo(outPack).Length} bytes)");

// Write clear translation files
Directory.CreateDirectory(outDir);
Directory.CreateDirectory(Path.Combine(outDir, "dialogue"));

static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");

var ui = new StreamWriter(Path.Combine(outDir, "ui.tsv"), false, new UTF8Encoding(false));
var social = new StreamWriter(Path.Combine(outDir, "social.tsv"), false, new UTF8Encoding(false));
var speakers = new StreamWriter(Path.Combine(outDir, "speaker_names.tsv"), false, new UTF8Encoding(false));
var other = new StreamWriter(Path.Combine(outDir, "other.tsv"), false, new UTF8Encoding(false));
string headerLine = "# hash\tcategory\tgroup\tlabel\tenglish\tarabic\tsource";
ui.WriteLine(headerLine);
social.WriteLine(headerLine);
speakers.WriteLine(headerLine);
other.WriteLine(headerLine);

const int dialogueChunkSize = 50000;
var dialogueWriters = new List<StreamWriter>();
StreamWriter GetDialogueWriter(int index)
{
    int chunk = index / dialogueChunkSize;
    while (dialogueWriters.Count <= chunk)
    {
        string name = $"dialogue_{dialogueWriters.Count + 1:D2}.tsv";
        var sw = new StreamWriter(Path.Combine(outDir, "dialogue", name), false, new UTF8Encoding(false));
        sw.WriteLine(headerLine);
        dialogueWriters.Add(sw);
    }
    return dialogueWriters[chunk];
}

int dialogueIndex = 0;
int wUi = 0, wSocial = 0, wSpeak = 0, wOther = 0;
foreach (var r in rows)
{
    string arabic = final.TryGetValue(r.Hash, out var a) ? a : r.English;
    string source = overrideByHash.ContainsKey(r.Hash) ? "manual" :
                    overrideByEnglish.ContainsKey(r.English) ? "manual" :
                    msa.ContainsKey(r.Hash) ? "msa" :
                    enToAr.ContainsKey(r.English) ? "msa_by_text" : "english_fallback";
    string line = $"{r.Hash:x8}\t{r.Category}\t{r.Group}\t{r.Label}\t{Esc(r.English)}\t{Esc(arabic)}\t{source}";
    switch (r.Category)
    {
        case "ui": ui.WriteLine(line); wUi++; break;
        case "social": social.WriteLine(line); wSocial++; break;
        case "speaker_name": speakers.WriteLine(line); wSpeak++; break;
        case "dialogue": GetDialogueWriter(dialogueIndex++).WriteLine(line); break;
        default: other.WriteLine(line); wOther++; break;
    }
}

ui.Dispose(); social.Dispose(); speakers.Dispose(); other.Dispose();
foreach (var w in dialogueWriters) w.Dispose();

Console.WriteLine($"Wrote translation files: ui={wUi} social={wSocial} speakers={wSpeak} dialogue={dialogueIndex} other={wOther} dialogue_chunks={dialogueWriters.Count}");

// Write an index/readme
var readme = @"# ملفات الترجمة - GTA VI (عربي فصيح كامل)
# ==========================================

هذي كل نصوص اللعبة (579,496 سطر) مرتّبة عشان تعدّلها بسهولة.

## طريقة التعديل
- افتح أي ملف .tsv (يفتح بـ Excel أو VS Code أو Notepad).
- الأعمدة مفصولة بـ TAB وبالترتيب:
  hash	category	group	label	english	arabic	source
- عدّل عمود **arabic** فقط (العمود السادس).
- لا تغيّر عمود hash ولا ترتيب الأعمدة.
- رموز خاصة لازم تبقى مثل ما هي: ~n~ (سطر جديد) و ~INPUT_*~ (أزرار) و ~1~ ~a~ (متغيّرات) و <b>...</b>.
- بعد التعديل: افتح اللانشر واضغط ""استيراد تعديلاتي"" واختر الملف/الملفات اللي عدّلتها،
  أو شغّل أداة البناء FullPackBuilder لإعادة توليد الحزمة كاملة.

## الملفات
- ui.tsv               : نصوص الواجهة والقوائم (HUD/menus/settings)
- speaker_names.tsv    : أسماء الشخصيات
- social.tsv           : نصوص السوشال/الويب داخل اللعبة
- dialogue/dialogue_01.tsv .. dialogue_10.tsv : كل الحوارات (مقسّمة لملفات ~50 ألف سطر)
- other.tsv            : أي تصنيف آخر

## المصدر (source)
- msa      : عربي فصيح من حزمة الترجمة الأساسية
- manual   : تعديل يدوي منك (بعد الاستيراد)
- english_fallback : ما لقيناه في حزمة الأساس (يبقى إنجليزي حتى تعدّله)

## إعادة بناء الحزمة بعد التعديل
من مجلد المشروع:
  dotnet run --project Tools\FullPackBuilder -- ""C:\Users\abdul\AppData\Local\Temp\opencode\gta6\en-US.tsv"" ""C:\Users\abdul\AppData\Local\Temp\opencode\gta6\msa_base.bin"" ""Assets\ar_strings_packed.bin"" ""Translation"" ""Translation\my_overrides.tsv""

(ملف my_overrides.tsv اختياري: hash<TAB>النص العربي)
";
File.WriteAllText(Path.Combine(outDir, "README.txt"), readme, new UTF8Encoding(false));
Console.WriteLine("Done.");
return 0;
