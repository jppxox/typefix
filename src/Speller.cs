using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.RegularExpressions;

// The Polish spell checker built into Windows: offline and quick enough to run after every word.
static class Speller
{
    static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
    static readonly IChecker polish = Create("pl-PL"), english = Create("en-US");
    // Everyday English words that turn into Polish ones once accents are added. Used when Windows has no English dictionary.
    static readonly HashSet<string> EnglishWords = new HashSet<string>("below bone bore core date debate fame final game gas glad gold gun hold lake like line low made make male man mine minute mode more none note range rate rope rose row scale scene since slow snow some store sun tail tone wine zone dude pore lore fore able all alone angry apart arm army ask been being blame boat book bottom brake broke can claim coach cool create dear delete detail die door dress egg fail feet floor foot four goal keep later learn lie listen local loud main mean meat meet mood narrow noise old once outside own pain peace plane plate pool poor pretty pull rain raise random rich round send sense shake silly sky sleep smile smoke speak speed stage state still stone storm street table task taste teach took touch track tree usual wait water wise worry worst".Split(' '));
    // What the last online check said; decides short texts.
    public static bool LastWasPolish = CultureInfo.CurrentUICulture.Name.StartsWith("pl");

    static IChecker Create(string language)
    {
        try { var f = (IFactory)new Factory(); return f.IsSupported(language) ? f.CreateSpellChecker(language) : null; }
        catch (Exception) { return null; } // no dictionary: LanguageTool still does the work
    }

    static bool Valid(IChecker c, string word) { object error; return c.Check(word).Next(out error) != 0; }

    // Slang the dictionary does not know and would "repair" into something else.
    public static readonly HashSet<string> Keep = new HashSet<string>(("siema siemka siemano ziom ziomek ziomy ziomek bro bruh nara narka elo apka apki apkę apce insta fejs fb yt tt dc luzik essa rel sus cringe xd xdd lol lmao " +
        "discord youtube tiktok twitch messenger whatsapp google steam fortnite minecraft roblox github spotify netflix chatgpt claude plis jj git gitara mid npc skibidi rizz gg wp ez lag fps").Split(' '));

    // The word itself when it is Polish, the repaired one when accents are missing or letters are swapped, null when it is not Polish.
    public static string Polish(string word)
    {
        word = word.ToLowerInvariant();
        if (polish == null) return null;
        lock (cache)
        {
            string found;
            if (cache.TryGetValue(word, out found)) return found;
            if (Valid(polish, word) || Keep.Contains(word) || (word.Length > 2 && Valid(polish, char.ToUpper(word[0]) + word.Substring(1)))) found = word;
            else if (EnglishWords.Contains(word) || Fixer.IsEnglishShort(word) || (english != null && Valid(english, word))) found = null;
            else found = Repair(word);
            return cache[word] = found;
        }
    }

    static string Repair(string word)
    {
        var options = new List<string>();
        var list = polish.Suggest(word);
        var one = new string[1];
        while (list.Next(1, one, IntPtr.Zero) == 0)
            if (one[0].IndexOf(' ') < 0 && one[0] == one[0].ToLowerInvariant()) options.Add(one[0]);
        string plain = Fixer.Plain(word);
        return Best(options.Where(o => Fixer.Plain(o) == plain))            // przyjsc
            ?? Best(options.Where(o => Swapped(plain, Fixer.Plain(o))))     // nei
            ?? (word.Length < 5 ? null : Best(options.Where(o => OneOff(plain, Fixer.Plain(o))))); // teraaz, porpaia
    }

    static string Best(IEnumerable<string> options) { return options.OrderByDescending(Fixer.IsCommon).FirstOrDefault(); }

    // Two neighbouring letters the wrong way round.
    public static bool Swapped(string a, string b)
    {
        if (a.Length != b.Length || a.Length < 3) return false;
        int i = 0;
        while (i < a.Length && a[i] == b[i]) i++;
        return i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i] && string.CompareOrdinal(a, i + 2, b, i + 2, a.Length) == 0;
    }

    // One letter missing or doubled, with at most one swap besides. A different letter is left to LanguageTool, which sees the sentence.
    static bool OneOff(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) != 1 || a[0] != b[0] || Fixer.Distance(a, b) > (a.Length < 7 ? 1 : 2)) return false;
        string longer = a.Length > b.Length ? a : b, rest = longer;
        foreach (char c in a.Length > b.Length ? b : a) { int i = rest.IndexOf(c); if (i < 0) return false; rest = rest.Remove(i, 1); }
        return b.Length > a.Length || longer.Count(c => c == rest[0]) > 1;
    }

    // Clear signs of English, although the Polish dictionary lists some of them.
    static readonly HashSet<string> Clear = new HashSet<string>(("the and is are were you your yours this that these those with have has had what when where why how who which they them their there he she it its his him our we us not because from for about into " +
        "just like really very can will would could should did does best good bad day today tomorrow yesterday time thing think know want need get got make people friend thanks thank please yes yeah hello hey hi been being going said nice cool help home work").Split(' '));

    // Which language the text is in. Misspelt words say nothing, so they do not count.
    static void Count(string text, out int yes, out int no)
    {
        yes = no = 0;
        foreach (Match m in Regex.Matches(text, @"\p{L}+['’]\p{L}+|\p{L}{2,}"))
        {
            if (m.Value.IndexOfAny(new[] { '\'', '’' }) > 0) { no += 2; continue; } // don't, it's
            string found = Polish(m.Value);
            if (found == null || Clear.Contains(m.Value.ToLowerInvariant())) no++;
            else if (!Keep.Contains(found) && Fixer.Plain(found) == Fixer.Plain(m.Value)) yes++;
        }
    }

    public static bool IsPolish(string text)
    {
        int yes, no;
        Count(text, out yes, out no);
        if (yes + no >= 3) return yes >= no * 2;
        return no == 0 && (LastWasPolish || text.Any(c => c > 127));
    }

    public static bool IsEnglish(string text)
    {
        int yes, no;
        Count(text, out yes, out no);
        return polish != null && no > 0 && no >= yes && text.All(c => c < 128);
    }

    [ComImport, Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")] class Factory { }
    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFactory
    {
        void Languages(out IntPtr list);
        [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string language);
        IChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string language);
    }
    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IChecker
    {
        [return: MarshalAs(UnmanagedType.LPWStr)] string Language();
        IErrors Check([MarshalAs(UnmanagedType.LPWStr)] string text);
        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
    }
    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IErrors { [PreserveSig] int Next([MarshalAs(UnmanagedType.IUnknown)] out object error); }
}
