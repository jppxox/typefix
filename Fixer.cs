using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Text correction only, no window or keyboard code. Checked by --selftest.
static class Fixer
{
    // shortcut: the public server allows 20 requests/min per IP and no automated use; point the "Server" setting at your own LanguageTool for wide distribution.
    public const string PublicServer = "https://api.languagetool.org/v2/check";
    const int PublicLimit = 18;
    static readonly Queue<DateTime> sent = new Queue<DateTime>();

    // Unambiguous Polish words typed without accents: fixed at once, without the network. Grows with what LanguageTool returns.
    static readonly Dictionary<string, string> Words = (
        "moge:mogę mozesz:możesz moze:może mozna:można mozemy:możemy moga:mogą mysle:myślę myslisz:myślisz myslalem:myślałem " +
        "myslalam:myślałam wiecej:więcej bede:będę bedzie:będzie bedziesz:będziesz bedziemy:będziemy beda:będą bylem:byłem bylam:byłam " +
        "bylo:było byl:był byla:była byly:były jestes:jesteś jestesmy:jesteśmy sie:się tez:też juz:już cos:coś ktos:ktoś gdzies:gdzieś " +
        "kiedys:kiedyś jakis:jakiś jakas:jakaś jakies:jakieś dzis:dziś wlasnie:właśnie wlasciwie:właściwie poniewaz:ponieważ " +
        "rowniez:również takze:także zeby:żeby dziekuje:dziękuję dzieki:dzięki prosze:proszę czesc:cześć chce:chcę chcialbym:chciałbym " +
        "chcialem:chciałem chcialam:chciałam przyjsc:przyjść wyjsc:wyjść isc:iść pojsc:pójść zrobic:zrobić robic:robić zrobie:zrobię " +
        "pozniej:później wczesniej:wcześniej duzo:dużo duzy:duży duza:duża duze:duże zaden:żaden zadna:żadna wiadomosc:wiadomość " +
        "slychac:słychać ciagle:ciągle caly:cały cala:cała cale:całe latwe:łatwe latwo:łatwo swietnie:świetnie zle:źle ide:idę musze:muszę " +
        "widze:widzę slysze:słyszę ktory:który ktora:która ktore:które ktorzy:którzy wiec:więc miedzy:między przeciez:przecież rozne:różne " +
        "pieniadze:pieniądze godzine:godzinę wrocic:wrócić wroce:wrócę powiedziec:powiedzieć napisac:napisać naprawde:naprawdę " +
        "spoznie:spóźnię tydzien:tydzień miesiac:miesiąc"
        ).Split(' ').ToDictionary(p => p.Split(':')[0], p => p.Split(':')[1]);

    static readonly HashSet<string> SkipTypes = new HashSet<string> { "style", "locale-violation", "register", "inconsistency" };
    static readonly Regex Question = new Regex(
        @"^(czy|gdzie|dlaczego|czemu|ile|po co|co tam|co u|why|where|who|how (are|do|did|is|can|much|many)|what (is|are|do|did|time)|(do|did|are|can|could|would|will) (you|we|they|i))\b",
        RegexOptions.IgnoreCase);

    public class Result { public string Text; public int Dot = -1; public HashSet<string> Changes = new HashSet<string>(); }

    static Dictionary<string, string> Pairs(string s) { return s.Split(',').ToDictionary(p => p.Split(':')[0], p => p.Split(':')[1]); }

    // Not words in Polish, so safe before the language is known.
    static readonly Dictionary<string, string> English = Pairs("ill:I'll,cuz:because,bcuz:because,becuz:because,dont:don't,doesnt:doesn't,didnt:didn't,cant:can't,couldnt:couldn't,wouldnt:wouldn't," +
        "shouldnt:shouldn't,isnt:isn't,arent:aren't,wasnt:wasn't,werent:weren't,havent:haven't,hasnt:hasn't,hadnt:hadn't,wont:won't,ive:I've,youre:you're,youve:you've,youll:you'll,theyre:they're," +
        "theyve:they've,thats:that's,whats:what's,theres:there's,lets:let's,alot:a lot,definately:definitely,teh:the,becouse:because,ppl:people,tmrw:tomorrow");
    // Also used or meaningful in Polish, so only once LanguageTool says the text is English.
    static readonly Dictionary<string, string> Short = Pairs("i:I,im:I'm,u:you,ur:your,pls:please,plz:please,thx:thanks,ty:thank you,rn:right now,abt:about,wat:what,wut:what,tho:though,thru:through,bc:because");
    static readonly Regex Sick = new Regex(@"\b(am|is|are|was|were|be|been|being|i'm|im|he's|she's|feel|feels|felt|feeling|get|got|getting|fall|fell|look|looks|very|so|too|really|mentally|seriously|critically|terminally|an|the|and|or|of)\s+$", RegexOptions.IgnoreCase);

    // online = false uses only the built-in words, so it is instant.
    public static Result Fix(string text, bool sentenceStart, bool addEnd, bool online, HashSet<string> rejected)
    {
        var r = new Result();
        r.Text = Local(text, rejected, r.Changes);
        if (sentenceStart && Prefs.Capitals) r.Text = Capital(r.Text, rejected, r.Changes);
        // The second pass finds commas and endings that only show once the accents are right.
        for (int pass = 0; online && pass < 2 && !Busy; pass++)
        {
            var reply = Check(r.Text);
            string next = Apply(r.Text, reply, sentenceStart, rejected, r.Changes);
            if (Prefs.Spelling && Lang(reply).StartsWith("en")) next = Swap(next, Short, rejected, r.Changes);
            if (next == r.Text) break;
            r.Text = next;
        }
        if (addEnd) AddEnd(r, rejected);
        return r;
    }

    // True when one more request would break the public server's limit.
    public static bool Busy
    {
        get
        {
            lock (sent)
            {
                while (sent.Count > 0 && sent.Peek() < DateTime.Now.AddMinutes(-1)) sent.Dequeue();
                return Prefs.Server == PublicServer && sent.Count >= PublicLimit;
            }
        }
    }

    static string Lang(IDictionary<string, object> reply) { return (string)((IDictionary<string, object>)reply["language"])["code"]; }

    static string Local(string text, HashSet<string> rejected, HashSet<string> changes)
    {
        if (!Prefs.Spelling) return text;
        if (Prefs.Language != 2) lock (Words) text = Swap(text, Words, rejected, changes);
        if (Prefs.Language != 1) text = Swap(text, English, rejected, changes);
        return text;
    }

    static string Swap(string text, Dictionary<string, string> words, HashSet<string> rejected, HashSet<string> changes)
    {
        int shift = 0;
        return Regex.Replace(text, @"(?<![\p{L}\d'’@#:/._-])\p{L}+(?=$|[\s,!?;:)]|\.(?:$|\s))", m =>
        {
            string fix;
            if (!words.TryGetValue(m.Value.ToLowerInvariant(), out fix) || m.Value.Skip(1).Any(char.IsUpper)) return m.Value;
            // "ill" after "feel", or ending the text, may really mean sick.
            if (fix == "I'll" && (m.Index + m.Length == text.TrimEnd().Length || ".,!?;:)".IndexOf(text[m.Index + m.Length]) >= 0 || Sick.IsMatch(text.Substring(0, m.Index)))) return m.Value;
            string key = (m.Index + shift) + ":" + m.Value;
            if (rejected.Contains(key)) return m.Value;
            if (char.IsUpper(m.Value[0])) fix = char.ToUpper(fix[0]) + fix.Substring(1);
            if (fix == m.Value) return fix;
            changes.Add(key);
            shift += fix.Length - m.Length;
            return fix;
        });
    }

    static string Capital(string text, HashSet<string> rejected, HashSet<string> changes)
    {
        var m = Regex.Match(text, @"^\s*(\p{Ll})\p{L}*(?=$|[\s,.!?])");
        string key = "^" + m.Groups[1].Value;
        if (!m.Success || rejected.Contains(key)) return text;
        changes.Add(key);
        int i = m.Groups[1].Index;
        return text.Substring(0, i) + char.ToUpper(text[i]) + text.Substring(i + 1);
    }

    class Web : WebClient
    {
        protected override WebRequest GetWebRequest(Uri address)
        {
            var q = (HttpWebRequest)base.GetWebRequest(address);
            q.Timeout = 4000;
            q.ServicePoint.Expect100Continue = false; // saves a round trip
            q.ServicePoint.UseNagleAlgorithm = false;
            q.ServicePoint.MaxIdleTime = 600000;
            return q;
        }
    }

    static IDictionary<string, object> Check(string text)
    {
        lock (sent) sent.Enqueue(DateTime.Now);
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        string english = Prefs.Variant == 1 ? "en-GB" : "en-US";
        string lang = Prefs.Language == 1 ? "language=pl-PL" : Prefs.Language == 2 ? "language=" + english : "language=auto&preferredLanguages=pl,en&preferredVariants=" + english;
        using (var web = new Web { Encoding = Encoding.UTF8, Proxy = WebRequest.DefaultWebProxy })
        {
            web.Headers[HttpRequestHeader.ContentType] = "application/x-www-form-urlencoded";
            return (IDictionary<string, object>)new JavaScriptSerializer().DeserializeObject(web.UploadString(Prefs.Server, lang + "&text=" + Uri.EscapeDataString(text)));
        }
    }

    public static string Apply(string text, IDictionary<string, object> reply, bool sentenceStart, HashSet<string> rejected, HashSet<string> changes)
    {
        string lang = Lang(reply);
        if (!lang.StartsWith("pl") && !lang.StartsWith("en")) return text;
        var sb = new StringBuilder();
        int pos = 0;
        foreach (var m in ((IEnumerable)reply["matches"]).Cast<IDictionary<string, object>>().OrderBy(x => (int)x["offset"]))
        {
            int off = (int)m["offset"], len = (int)m["length"];
            if (off < pos) continue;
            var rule = (IDictionary<string, object>)m["rule"];
            string id = (string)rule["id"], old = text.Substring(off, len);
            bool capital = id == "UPPERCASE_SENTENCE_START", spelling = !capital && (string)rule["issueType"] == "misspelling";
            if (SkipTypes.Contains((string)rule["issueType"]) || (capital && (!Prefs.Capitals || (off == 0 && !sentenceStart)))) continue;
            if (!capital && !(spelling ? Prefs.Spelling : Prefs.Grammar)) continue;
            var options = ((IEnumerable)m["replacements"]).Cast<IDictionary<string, object>>().Select(x => (string)x["value"]).ToList();
            string fix = Choose(id, old, options);
            if (fix == null || fix == old) continue;
            sb.Append(text, pos, off - pos);
            // LanguageTool also capitalises a misspelt first word.
            if (off == 0 && char.IsLower(old[0]) && !(sentenceStart && Prefs.Capitals)) fix = char.ToLower(fix[0]) + fix.Substring(1);
            // The user undid this fix, so leave it alone.
            string key = sb.Length + ":" + old;
            if (rejected.Contains(key)) fix = old; else changes.Add(key);
            if (spelling && lang.StartsWith("pl") && fix != old && old.Length > 3 && old.All(char.IsLetter) && Plain(fix) == Plain(old))
                lock (Words) Words[old.ToLowerInvariant()] = fix.ToLowerInvariant();
            sb.Append(fix);
            pos = off + len;
        }
        return sb.Append(text, pos, text.Length - pos).ToString();
    }

    static string Choose(string rule, string old, List<string> options)
    {
        // "myślę ze jutro": LanguageTool suggests "z", but the missing accent in "że" is far more likely.
        if (rule == "ZE_Z_SPOL" && old.StartsWith("ze ", StringComparison.OrdinalIgnoreCase)) return (old[0] == 'Z' ? "Ż" : "ż") + old.Substring(1);
        if (!rule.StartsWith("MORFOLOGIK") && !rule.StartsWith("HUNSPELL")) return options.FirstOrDefault();
        if (old.Equals("czesc", StringComparison.OrdinalIgnoreCase)) return old[0] == 'C' ? "Cześć" : "cześć";
        // Names, acronyms and nicknames stay as typed.
        if (old.Any(char.IsDigit) || old.Skip(1).Any(char.IsUpper)) return null;
        string plain = Plain(old);
        string accents = options.FirstOrDefault(o => Plain(o) == plain);
        if (accents != null) return accents;
        int max = old.Length >= 8 ? 2 : old.Length >= 4 && char.IsLower(old[0]) ? 1 : 0;
        return options.Where(o => Distance(plain, Plain(o)) <= max).OrderBy(o => Distance(plain, Plain(o))).ThenByDescending(o => o.Length).FirstOrDefault();
    }

    static string Plain(string s)
    {
        return new string(s.ToLowerInvariant().Replace('ł', 'l').Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }

    public static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
            for (int j = 0; j <= b.Length; j++)
            {
                if (i == 0 || j == 0) { d[i, j] = i + j; continue; }
                d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }


    public static void AddEnd(Result r, HashSet<string> rejected)
    {
        string body = r.Text.TrimEnd();
        string last = Regex.Split(body, @"(?<=[.!?])\s+").Last();
        if (last.Split(' ').Length < 2 || !char.IsLetterOrDigit(body[body.Length - 1])) return;
        if (Regex.IsMatch(last, @"(\S+@\S+|https?:\S+|www\.\S+)$") || rejected.Contains("." + body.Length)) return;
        r.Dot = body.Length;
        r.Changes.Add("." + body.Length);
        r.Text = body + (Question.IsMatch(last) ? "?" : ".") + r.Text.Substring(body.Length);
    }

    // A full stop added during a pause goes away when the user carries on with the same sentence.
    public static string DropDot(string text, int dot)
    {
        if (dot < 0 || dot >= text.Length || ".?".IndexOf(text[dot]) < 0) return text;
        string rest = text.Substring(dot + 1).TrimStart();
        return rest == "" || char.IsUpper(rest[0]) ? text : text.Remove(dot, 1);
    }

    public static void SelfTest()
    {
        var none = new HashSet<string>();
        var reply = (IDictionary<string, object>)new JavaScriptSerializer().DeserializeObject(
            "{\"language\":{\"code\":\"pl-PL\"},\"matches\":[" +
            "{\"offset\":0,\"length\":5,\"replacements\":[{\"value\":\"mysli\"},{\"value\":\"myślę\"}],\"rule\":{\"id\":\"MORFOLOGIK_RULE_PL_PL\",\"issueType\":\"misspelling\"}}," +
            "{\"offset\":6,\"length\":8,\"replacements\":[{\"value\":\"z jutro\"}],\"rule\":{\"id\":\"ZE_Z_SPOL\",\"issueType\":\"misspelling\"}}]}");
        Eq(Apply("mysle ze jutro", reply, true, none, new HashSet<string>()), "myślę że jutro");
        Eq(Apply("mysle ze jutro", reply, true, new HashSet<string> { "0:mysle" }, new HashSet<string>()), "mysle że jutro");
        Eq(Choose("MORFOLOGIK_RULE_PL_PL", "Piechx", new List<string> { "Piecho" }), null);
        Eq(DropDot("Idę do. sklepu", 6), "Idę do sklepu");
        Eq(DropDot("Idę do domu. Potem", 11), "Idę do domu. Potem");
        Eq(End("Idę do domu "), "Idę do domu. ");
        Eq(End("Gdzie teraz jesteś"), "Gdzie teraz jesteś?");
        Eq(End("ok dobra"), "ok dobra.");
        Eq(End("ok"), "ok");
        Eq(Capital("ide tam", none, new HashSet<string>()), "Ide tam");
        Eq(Capital("https://a.pl", none, new HashSet<string>()), "https://a.pl");
        Eq(Local("Moge isc jutro moge", none, new HashSet<string>()), "Mogę iść jutro mogę");
        Eq(Local("moge isc ", new HashSet<string> { "0:moge" }, new HashSet<string>()), "moge iść ");
        Eq(Local("ill do it cuz i dont care", none, new HashSet<string>()), "I'll do it because i don't care");
        Eq(Local("I feel ill today", none, new HashSet<string>()), "I feel ill today");
        Eq(Swap("im here, u ok", Short, none, new HashSet<string>()), "I'm here, you ok");
        Eq(Choose("MORFOLOGIK_RULE_EN_US", "helo", new List<string> { "held", "hello" }), "hello");
        Eq(End("Idę do domu!"), "Idę do domu!");
    }
    static string End(string s) { var r = new Result { Text = s }; AddEnd(r, new HashSet<string>()); return r.Text; }
    static void Eq(string a, string b) { if (a != b) throw new Exception("got: " + a + " | want: " + b); }
}

