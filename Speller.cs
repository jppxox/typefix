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
    static readonly HashSet<string> EnglishWords = new HashSet<string>("below bone bore core date debate fame final game gas glad gold gun hold lake like line low made make male man mine minute mode more none note range rate rope rose row scale scene since slow snow some store sun tail tone wine zone dude pore lore fore".Split(' '));
    // What the last online check said; decides short texts.
    public static bool LastWasPolish = CultureInfo.CurrentUICulture.Name.StartsWith("pl");

    static IChecker Create(string language)
    {
        try { var f = (IFactory)new Factory(); return f.IsSupported(language) ? f.CreateSpellChecker(language) : null; }
        catch (Exception) { return null; } // no dictionary: LanguageTool still does the work
    }

    static bool Valid(IChecker c, string word) { object error; return c.Check(word).Next(out error) != 0; }

    // The word itself when it is Polish, its accented form when only accents are missing, null when it is not Polish.
    public static string Polish(string word)
    {
        word = word.ToLowerInvariant();
        if (polish == null) return null;
        lock (cache)
        {
            string found;
            if (cache.TryGetValue(word, out found)) return found;
            if (Valid(polish, word)) found = word;
            else if (EnglishWords.Contains(word) || (english != null && Valid(english, word))) found = null;
            else
            {
                string plain = Fixer.Plain(word);
                var list = polish.Suggest(word);
                var one = new string[1];
                while (found == null && list.Next(1, one, IntPtr.Zero) == 0)
                    if (Fixer.Plain(one[0]) == plain && one[0] == one[0].ToLowerInvariant()) found = one[0];
            }
            return cache[word] = found;
        }
    }

    public static bool IsPolish(string text)
    {
        var words = Regex.Matches(text, @"\p{L}{2,}").Cast<Match>().Select(m => m.Value).ToList();
        int yes = words.Count(w => Polish(w) != null);
        return words.Count < 3 ? yes == words.Count && LastWasPolish || yes == words.Count && words.Any(w => Fixer.Plain(w) != w.ToLowerInvariant()) : yes * 3 >= words.Count * 2;
    }

    public static bool IsEnglish(string text)
    {
        var words = Regex.Matches(text, @"\p{L}{2,}").Cast<Match>().Select(m => m.Value).ToList();
        return polish != null && words.Count > 0 && words.All(w => w.All(c => c < 128)) && words.Count(w => Polish(w) != null) * 2 <= words.Count && !(words.Count == 1 && Polish(words[0]) != null);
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
