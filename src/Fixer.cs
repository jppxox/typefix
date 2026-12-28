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
    static readonly Regex Laugh = new Regex(@"(^|\s)(x+d+|lo+l|lmf?ao|(ha|he|hi)+h?|:\S+)$", RegexOptions.IgnoreCase); // no full stop after these

    static Regex Rx(string s) { return new Regex(s, RegexOptions.IgnoreCase); }

    // Which mark ends a sentence. Word patterns only: a question that looks like a statement ("he left") still gets a full stop.
    static readonly Regex Greeting = Rx(@"^((hej|hejka|cześć|siema|siemka|elo|ej|no|a|to|dobra|ok|okej|sorry|sory|halo|witam|hey|hi|hello|yo|so|and|but|wait|bro|mordo|stary|dude),? )+(?=\S)");
    static readonly Regex Tag = Rx(@"(, (nie|prawda|co|tak|right|huh|yeah|ok|no)|\bco nie|\bnie\s?prawdaż|\b(isn't|aren't|don't|doesn't|didn't|won't|can't|wasn't) (it|you|they|he|she|we|i))$");
    static readonly Regex NotQuestion = Rx(@"^(co (do|prawda|najmniej|najwyżej|gorsza|więcej|jakiś|chwilę|roku|dzień|tydzień|miesiąc)|jak (zwykle|na|najbardziej|najszybciej|widać|widzisz|wiesz|chcesz|wolisz|zawsze|dla|coś|już|będę|będziesz|tylko|mówiłem|mówiłam)|" +
        @"kto (pierwszy|wie)|(jak|kiedy|co) \S+ .*\bto\b)(?= |$)|^(jak|kiedy|co|kto|który|która|które)\b([^,]*, to\b|(?![^,]*(\p{L}{2}sz|jesteś|jesteście|masz|macie|łeś|łaś)\b)[^,]*,)");
    static readonly Regex Question = Rx(@"^((czy|gdzie|dlaczego|czemu|ile|skąd|dokąd|którędy|po co|na co|o co|o której|od kiedy|do kiedy|z kim|dla kogo|do kogo|u kogo|w czym|co|jak|kto|kogo|komu|kiedy|jaki|jaka|jakie|jakim|jaką|jakiego|który|która|które|którego|którą)|" +
        @"(masz|macie|jesteś|jesteście|idziecie|będziecie|chcecie|możecie|robicie|wiecie|gracie|dasz|\p{L}{2,}[aieęy]sz(?<!\b(musisz|wiesz|nasz|wasz|klawisz))|\p{L}{2,}(łeś|łaś|liście|łyście))|" +
        @"(why|where|whose|whom|which (one|of|is|are|do)|who|who's|what's|whats|where's|how's|when's)|(what|how|when) (is|are|am|do|does|did|was|were|will|would|can|could|should|has|have|you|u|we)|" +
        @"what (time|about|kind|if|for|the|else|happened|color|colour|day)|how (much|many|long|old|often|far|about|come|big)|(what|how|when|huh|really|seriously)$|" +
        @"(do|don't|did|didn't|does|doesn't|are|aren't|is|isn't|was|wasn't|were|can|can't|could|couldn't|would|wouldn't|will|won't|have|haven't|has|hasn't|should|shouldn't|am|may) (you|u|we|they|i|he|she|it|this|that|there|anyone|anybody|someone|somebody|everyone)|" +
        @"(is|are|was|were|did|does|will|has) (the|my|your|his|her|our|their|these|those)|(you|u) (ok|okay|good|there|free|up|coming|sure|ready|busy|home|awake|down)|wanna|any (idea|ideas|chance|news|plans)|anyone|anybody)(?= |$)");
    static readonly Regex Shout = Rx(@"^(wow|super|brawo|gratulacje|gratuluję|sto lat|wszystkiego najlepszego|wesołych|powodzenia|co za|jak (miło|fajnie|super|dobrze)|ale (super|fajnie|jazda)|happy (birthday|new year)|merry christmas|congrats|congratulations|good luck|let's go|no way|well done|awesome|what an?)(?= |$)");

    // "Siema, co robisz", but "Siema wszystkim" and "Hi John".
    static readonly Regex Hello = Rx(@"(?<=(^|[.!?]\s+)(siema|siemka|siemano|cześć|hej|hejka|elo|dzień dobry|dobry wieczór)) (?!(ws?|wsz\p{L}*|wam|ci|tam|państwu|serdecznie|ponownie|znowu|i|oraz|a|z|ze|po|na|do|w|dla|od)(\s|$))(?=\p{L})" +
        @"|(?<=(^|[.!?]\s+)(hey|hi|hello|yo)) (?=(how|what|what's|where|when|why|who|can|could|are|is|do|did|will|would|have|i|i'm|i'll|you|we|it's|please|thanks|sorry)(\s|$))");

    // "Hello ALEX, how are you", "Siema, ziom, co robisz": the name ends where the question starts.
    const string Asks = @"(how (are|is|do|did|was|have|r|you|u|about)|how's|hows|what's|whats|what (are|is|do|did|you|u|up|about)|where (are|is|you|u|do|did)|when (are|is|do|will)|why|who (is|are)|can|could|(are|do|did|have|will|would|should) (you|u|we)|wanna|" +
        @"jak (tam|się|ci|leci|minął|u)|co (tam|u|robisz|słychać|porabiasz|dzisiaj|dziś|dzis)|czy|gdzie|kiedy|masz|idziesz|grasz|jesteś|możesz)";
    static readonly Regex NameAsk = Rx(@"(?<=(^|[.!?]\s+)(hey|hi|hello|yo|hej|hejka|siema|siemka|siemano|elo|cześć),?( (?!(how|hows|how's|what|whats|what's|where|when|why|who|can|could|are|is|do|did|have|will|would|should|i|i'm|you|it|it's|this|that|there|the|a|" +
        @"jak|co|czy|gdzie|kiedy|to|ja|ty|mam|jest|nie|chcę|bo|że)\b)[^\s,.!?]+){1,3}) (?=" + Asks + @"(\s|$))");
    static readonly Regex AfterName = Rx(@"^(hey|hi|hello|yo|hej|hejka|siema|siemka|siemano|elo|cześć)\b[^.!?]{0,40}, (?=" + Asks + @"\b)");
    // The verb comes before the person only in a question, wherever it stands: "im good how are you".
    static readonly Regex Inverted = Rx(@"\b(how|what|where|why|when|who) (are|r|do|did|does|can|will|would|should|have|were|was) (you|u|ya|we|they|he|she)\b|(?<!\b(so|neither|nor|than|as|that|which|only|not)) (do|did|can|could|will|would|have) (you|u)\b");
    static readonly Regex EndAsk = Rx(@"((how|what) about (you|u|that|it|him|her|them)|(?<!\b(me|him|her|them|us)) and you|\ba ty|\ba (u )?(ciebie|was|wy)|, (co tam|jak tam|co u ciebie|co robisz))$");

    static string Mark(string sentence)
    {
        string s = sentence.Trim();
        if (Tag.IsMatch(s) || EndAsk.IsMatch(s) || Inverted.IsMatch(s)) return "?";
        if (Shout.IsMatch(s)) return "!";
        string core = Greeting.Replace(AfterName.Replace(s, ""), "");
        if (Shout.IsMatch(core)) return "!";
        return Question.IsMatch(core) && !NotQuestion.IsMatch(core) ? "?" : ".";
    }

    // Rules that need no server, for text already known to be Polish.
    static readonly Regex ZeAfter = Rx(@"(?<=\b(wiem|wiesz|wie|wiemy|myślę|myślisz|myślałem|myślałam|mówię|mówi|mówisz|mówił|mówiła|powiedział|powiedziała|powiedz|widzę|widać|sądzę|uważam|nadzieję|szkoda|fajnie|dobrze|super|pewny|pewna|pewne|okazało się|wydaje się|mi się|dlatego|mimo|tylko|chyba|napisał|napisała|słyszałem|słyszałam|prawda|to|jest),? )z(?=e )");
    static readonly Regex Comma = Rx(@"(?<=\p{L})(?<!\b(i|a|oraz|lub|albo|nie|mimo|chyba|tylko|dlatego|zwłaszcza|tym bardziej|jako|właśnie|po to|zamiast|ale|no|bo|więc|że)) (?=(że|żeby|ponieważ|bo|ale|gdyż|aby|lecz|więc|który|która|które|którzy|którego|której) \S)|(?<=\b(nie wiem|nie wiesz|nie wie)) (?=(czy|może|co|jak|gdzie|kiedy|dlaczego|czemu|ile|kto) \p{L})");

    public class Result { public string Text; public int Dot = -1; public HashSet<string> Changes = new HashSet<string>(); }

    static Dictionary<string, string> Pairs(string s) { return s.Split(',').ToDictionary(p => p.Split(':')[0], p => p.Split(':')[1]); }

    // Not words in Polish, so safe before the language is known.
    static readonly Dictionary<string, string> English = Pairs("ill:I'll,cuz:because,bcuz:because,becuz:because,dont:don't,doesnt:doesn't,didnt:didn't,cant:can't,couldnt:couldn't,wouldnt:wouldn't," +
        "shouldnt:shouldn't,isnt:isn't,arent:aren't,wasnt:wasn't,werent:weren't,havent:haven't,hasnt:hasn't,hadnt:hadn't,wont:won't,ive:I've,youre:you're,youve:you've,youll:you'll,theyre:they're," +
        "theyve:they've,thats:that's,whats:what's,theres:there's,lets:let's,alot:a lot,definately:definitely,teh:the,becouse:because,ppl:people,tmrw:tomorrow,tyfa:thank you for asking,tysm:thank you so much,tyvm:thank you very much,wdym:what do you mean,wyd:what are you doing,wya:where are you,hbu:how about you,wbu:what about you," +
        "nvm:never mind,ofc:of course,smth:something,lemme:let me,gimme:give me,prolly:probably,ttyl:talk to you later,gtg:got to go,omw:on my way,lmk:let me know");
    static readonly Dictionary<string, string> Slang = Pairs("xd:XD,xdd:XDD,xddd:XDDD,wogole:w ogóle,wogóle:w ogóle,wogule:w ogóle,wgl:w ogóle,nwm:nie wiem,niewiem:nie wiem,niemam:nie mam,niemoge:nie mogę,niemogę:nie mogę," +
        "niechce:nie chcę,narazie:na razie,napewno:na pewno,poprostu:po prostu,odrazu:od razu,naprzyklad:na przykład,naprzykład:na przykład,conajmniej:co najmniej,spowrotem:z powrotem,wziasc:wziąć,wziąść:wziąć," +
        "jusz:już,ktury:który,ktura:która,kture:które,muj:mój,dzieki:dzięki,dzk:dzięki,cb:ciebie,tb:tobie,omg:OMG,wtf:WTF,wsystko:wszystko,wszytko:wszystko,bynajmiej:przynajmniej,przedewszystkim:przede wszystkim,wkoncu:w końcu,napewniej:najpewniej,niewiadomo:nie wiadomo,niewolno:nie wolno,niemozna:nie można,naraze:na razie");
    static readonly Dictionary<string, string> PolishShort = Pairs("np:np.,itp:itp.,itd:itd.,tzn:tzn.,tj:tj.,spk:spoko,pzdr:pozdrawiam,nmzc:nie ma za co,kc:kocham cię,jbc:jakby co,wsm:w sumie,sb:sobie,ogl:ogólnie,tera:teraz,niema:nie ma,zw:zaraz wracam");
    // Also used or meaningful in Polish, so only in text that is English.
    static readonly Dictionary<string, string> Short = Pairs("im:I'm,u:you,ur:your,pls:please,plz:please,thx:thanks,ty:thank you,rn:right now,abt:about,wat:what,wut:what,tho:though,thru:through,bc:because,r:are,idk:I don't know,idc:I don't care,ik:I know,ikr:I know right,imo:in my opinion,imho:in my honest opinion,btw:by the way,brb:be right back,tbh:to be honest,jk:just kidding,np:no problem,gm:good morning,gn:good night," +
        "ily:I love you,obv:obviously,prob:probably,cya:see you,msg:message,rly:really,srsly:seriously,sry:sorry,atm:at the moment,irl:in real life,ngl:not gonna lie,iirc:if I remember correctly,afaik:as far as I know,asap:ASAP,fyi:FYI,sth:something," +
        "hru:how are you,hmu:hit me up,sup:what's up,wsp:what's up,ppl:people,bday:birthday,fr:for real,istg:I swear to god,g2g:got to go,alr:alright,mb:my bad,yk:you know,dw:don't worry,ily2:I love you too");
    static readonly KeyValuePair<Regex, string>[] EnglishRules = new Dictionary<string, string> {
        { @"(?<=\b(he|she|it) )don't\b", "doesn't" }, { @"(?<=\b(i|you|we|they) )doesn't\b", "don't" }, { @"(?<=\b(i|you|we|they) )has\b", "have" }, { @"(?<=\b(he|she) )have\b", "has" },
        { @"\bdon't had\b", "didn't have" }, { @"(?<=\bdidn't )had\b", "have" }, { @"\bthis(?= are\b)", "these" },
        { @"(?<=\b(could|should|would|must|might) )of\b", "have" },
        { @"\byour(?= (welcome|right|wrong|the best|so|not|going|gonna|doing|too|very|a|an|really|always|just|crazy|amazing|funny|cute|late|early|coming|kidding|lying)\b)", "you're" },
        { @"\bits(?= (a|an|the|not|so|too|very|raining|snowing|going|gonna|ok|okay|just|been|good|bad|fine|like|really|my|your|all|time|always|never|cold|hot|late|early|hard|easy|over|done|working|about|because|nice|cool|weird)\b)", "it's" },
        { @"(?<=\b(and|if|that|because|think|but|when) )there(?= (going|coming|not|gonna|doing|very|so|all|both)\b)", "they're" } }
        .Select(p => new KeyValuePair<Regex, string>(Rx(p.Key), p.Value)).ToArray();

    // Text Typefix never touches: quotes, code, links, addresses, @names, #channels, :emoji:, paths and files.
    static readonly Regex Verbatim = new Regex("\"[^\"\\r\\n]*(\"|$)|\u201E[^\u201D\"\\r\\n]*([\u201D\"]|$)|\u201C[^\u201D\\r\\n]*(\u201D|$)|\u00AB[^\u00BB\\r\\n]*(\u00BB|$)|`[^`]*(`|$)" +
        @"|\b[a-z][a-z0-9+.-]*://\S*|\bwww\.\S*|\S+@\S+\.\S+|\b[a-z]:\\\S*|(?<!\S)[@#/:]\S+|(?<![\p{L}\d@])[\p{L}\d-]+(\.[\p{L}\d-]+)*\.(com|pl|net|org|io|gg|xyz|dev|app|tv|eu|uk|de|gov|edu|info|ai|me)(?![\p{L}\d])(/\S*)?" +
        @"|(?<!\S)\S+\.(exe|zip|rar|png|jpe?g|gif|txt|pdf|docx?|mp[34]|js|ts|cs|py|json|html?|css|dll|md|bat|cmd|ps1)\b", RegexOptions.IgnoreCase);

    // The user's own lists from Settings.
    static List<string> UserKeep { get { return Prefs.Keep.Split(',').Select(w => w.Trim()).Where(w => w != "").ToList(); } }
    static string UserFix(string word)
    {
        foreach (string pair in Prefs.Own.Split(','))
        {
            int i = pair.IndexOf('=');
            if (i > 0 && pair.Substring(0, i).Trim().Equals(word, StringComparison.OrdinalIgnoreCase) && pair.Substring(i + 1).Trim() != "") return pair.Substring(i + 1).Trim();
        }
        return null;
    }

    // Tells whether an edit at that place would touch protected text.
    static Func<int, int, bool> Locks(string text)
    {
        var spans = Verbatim.Matches(text).Cast<Match>().Select(m => new[] { m.Index, m.Index + m.Length }).ToList();
        foreach (string word in UserKeep)
            spans.AddRange(Regex.Matches(text, @"(?<![\p{L}\d])" + Regex.Escape(word) + @"(?![\p{L}\d])", RegexOptions.IgnoreCase).Cast<Match>().Select(m => new[] { m.Index, m.Index + m.Length }));
        return (at, length) => spans.Any(s => at < s[1] && at + length > s[0]);
    }
    static readonly Regex Sick = new Regex(@"\b(am|is|are|was|were|be|been|being|i'm|im|he's|she's|feel|feels|felt|feeling|get|got|getting|fall|fell|look|looks|very|so|too|really|mentally|seriously|critically|terminally|an|the|and|or|of)\s+$", RegexOptions.IgnoreCase);

    // minWords: add an end mark to sentences at least this long, 0 = never.
    // level: 0 = a word was finished, 1 = short pause, 2 = done typing; only then is the last word surely complete.
    // online = false keeps everything on this computer.
    public static Result Fix(string text, bool sentenceStart, int minWords, bool online, int level, HashSet<string> rejected)
    {
        var r = new Result();
        r.Text = Local(text, level == 2, rejected, r.Changes);
        if (sentenceStart && Prefs.Capitals) r.Text = Capital(r.Text, rejected, r.Changes);
        if (Prefs.Language != 1 && Harper.Available && (Prefs.Language == 2 || Speller.IsEnglish(r.Text)))
        {
            Speller.LastWasPolish = false;
            var reply = Harper.Check(r.Text);
            if (reply != null) r.Text = Apply(r.Text, reply, sentenceStart, level, rejected, r.Changes);
        }
        // The second pass finds commas and endings that only show once the accents are right.
        else for (int pass = 0; online && Prefs.Online && pass < 2 && !Busy; pass++)
        {
            var reply = Check(r.Text);
            string next = Apply(r.Text, reply, sentenceStart, level, rejected, r.Changes);
            if (Prefs.Spelling && Lang(reply).StartsWith("en")) next = Swap(next, w => Find(Short, w), level == 2, rejected, r.Changes);
            Speller.LastWasPolish = Lang(reply).StartsWith("pl");
            if (next == r.Text) break;
            r.Text = next;
        }
        if (minWords > 0) AddEnd(r, rejected, minWords);
        return r;
    }

    // True when one more request would break the public server's limit.
    public static bool Busy { get { return Prefs.Server == PublicServer && LastMinute >= PublicLimit; } }
    public static int LastMinute
    {
        get { lock (sent) { while (sent.Count > 0 && sent.Peek() < DateTime.Now.AddMinutes(-1)) sent.Dequeue(); return sent.Count; } }
    }

    static string Lang(IDictionary<string, object> reply) { return (string)((IDictionary<string, object>)reply["language"])["code"]; }

    static string Local(string text, HashSet<string> rejected, HashSet<string> changes) { return Local(text, true, rejected, changes); }

    static string Local(string text, bool last, HashSet<string> rejected, HashSet<string> changes)
    {
        text = Swap(text, UserFix, last, rejected, changes);
        if (Prefs.Spelling && Prefs.Language != 2)
        {
            bool polish = Prefs.Language == 1 || Speller.IsPolish(text);
            text = Swap(text, w => Find(Slang, w) ?? Find(Words, w) ?? (polish ? Find(PolishShort, w) ?? Speller.Polish(w) : null), last, rejected, changes);
            if (polish)
            {
                text = Once(text, ZeAfter, "ż", "z", rejected, changes);
                if (Prefs.Grammar) text = Once(text, Comma, ", ", " ", rejected, changes);
            }
        }
        if (Prefs.Spelling && Prefs.Language != 1)
        {
            text = Swap(text, w => Find(English, w), last, rejected, changes);
            if (Prefs.Language == 2 || Speller.IsEnglish(text))
            {
                text = Swap(text, w => Find(Short, w), last, rejected, changes);
                if (Prefs.Grammar) foreach (var rule in EnglishRules) text = Once(text, rule.Key, rule.Value, rule.Value, rejected, changes);
            }
            text = Once(text, LoneI, "I", "i", rejected, changes);
        }
        if (Prefs.Grammar)
        {
            text = Once(text, Hello, ", ", " ", rejected, changes);
            text = Once(text, NameAsk, ", ", " ", rejected, changes);
        }
        return text;
    }

    static readonly Regex LoneI = new Regex(@"(?<=^|[\s])i(?='(m|ll|ve|d)\b| (am|was|have|had|don't|didn't|can't|won't|will|would|think|know|want|need|like|love|just|really|got|guess|feel|hate|mean|see|said|should|could|can|do|did|hope|thought|went|wish)\b)");

    static string Once(string text, Regex where, string fix, string old, HashSet<string> rejected, HashSet<string> changes)
    {
        int shift = 0;
        var locked = Locks(text);
        return where.Replace(text, m =>
        {
            if (locked(m.Index, m.Length)) return m.Value;
            string key = (m.Index + shift) + ":" + old;
            if (rejected.Contains(key)) return m.Value;
            changes.Add(key);
            shift += fix.Length - m.Length;
            return char.IsUpper(m.Value[0]) ? char.ToUpper(fix[0]) + fix.Substring(1) : fix;
        });
    }

    public static bool IsEnglishShort(string word) { return English.ContainsKey(word) || Short.ContainsKey(word); }
    public static bool IsCommon(string word) { lock (Words) return Words.ContainsValue(word); }

    static string Find(Dictionary<string, string> words, string word)
    {
        string fix;
        lock (words) return words.TryGetValue(word, out fix) ? fix : null;
    }

    static string Swap(string text, Func<string, string> find, bool last, HashSet<string> rejected, HashSet<string> changes)
    {
        int shift = 0;
        var locked = Locks(text);
        return Regex.Replace(text, @"(?<![\p{L}\d'’@#:/._-])\p{L}+(?=$|[\s,!?;:)]|\.(?:$|\s))", m =>
        {
            int after = m.Index + m.Length;
            if (locked(m.Index, m.Length) || (!last && after == text.Length)) return m.Value;
            string fix = m.Value.Skip(1).Any(char.IsUpper) ? null : find(m.Value.ToLowerInvariant());
            if (fix == null || fix == m.Value.ToLowerInvariant() || (fix.EndsWith(".") && after < text.Length && text[after] == '.')) return m.Value;
            // "ill" after "feel", or ending the text, may really mean sick.
            if (fix == "I'll" && (m.Index + m.Length == text.TrimEnd().Length || ".,!?;:)".IndexOf(text[m.Index + m.Length]) >= 0 || Sick.IsMatch(text.Substring(0, m.Index)))) return m.Value;
            string key = (m.Index + shift) + ":" + m.Value;
            if (rejected.Contains(key)) return m.Value;
            if (char.IsUpper(m.Value[0])) fix = char.ToUpper(fix[0]) + fix.Substring(1);
            changes.Add(key);
            shift += fix.Length - m.Length;
            return fix;
        });
    }

    static string Capital(string text, HashSet<string> rejected, HashSet<string> changes)
    {
        var m = Regex.Match(text, @"^\s*(\p{Ll})[\p{L}'’]*(?=$|[\s,.!?])");
        string key = "^" + m.Groups[1].Value;
        if (!m.Success || rejected.Contains(key) || Locks(text)(m.Groups[1].Index, 1)) return text;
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

    public static string Apply(string text, IDictionary<string, object> reply, bool sentenceStart, int level, HashSet<string> rejected, HashSet<string> changes)
    {
        string lang = Lang(reply);
        if (!lang.StartsWith("pl") && !lang.StartsWith("en")) return text;
        var sb = new StringBuilder();
        int pos = 0;
        var locked = Locks(text);
        foreach (var m in ((IEnumerable)reply["matches"]).Cast<IDictionary<string, object>>().OrderBy(x => (int)x["offset"]))
        {
            int off = (int)m["offset"], len = (int)m["length"];
            if (off < pos || locked(off, len)) continue;
            var rule = (IDictionary<string, object>)m["rule"];
            string id = (string)rule["id"], old = text.Substring(off, len);
            bool capital = id == "UPPERCASE_SENTENCE_START", spelling = !capital && (string)rule["issueType"] == "misspelling";
            if (SkipTypes.Contains((string)rule["issueType"]) || (capital && (!Prefs.Capitals || (off == 0 && !sentenceStart)))) continue;
            if (!capital && !(spelling ? Prefs.Spelling : Prefs.Grammar)) continue;
            // While typing goes on, leave the word being typed alone, and grammar until there is a pause.
            if ((level < 2 && off + len >= text.Length && !capital) || (level == 0 && !spelling)) continue;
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
        if (Speller.Keep.Contains(old.ToLowerInvariant()) || old.Any(char.IsDigit) || old.Skip(1).Any(char.IsUpper)) return null;
        string plain = Plain(old);
        string accents = options.FirstOrDefault(o => Plain(o) == plain);
        if (accents != null) return accents;
        int max = old.Length >= 8 ? 2 : old.Length >= 4 && char.IsLower(old[0]) ? 1 : 0;
        return options.Where(o => Distance(plain, Plain(o)) <= max).OrderBy(o => Distance(plain, Plain(o))).ThenByDescending(o => rule.EndsWith("HARPER") ? (Speller.Swapped(plain, Plain(o)) ? 1 : 0) : o.Length).FirstOrDefault();
    }

    public static string Plain(string s)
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


    public static void AddEnd(Result r, HashSet<string> rejected, int minWords)
    {
        string body = r.Text.TrimEnd();
        string last = Regex.Split(body, @"(?<=[.!?])\s+").Last();
        if (body == "" || last.Split(' ').Length < minWords) return;
        var exact = Verbatim.Matches(body).Cast<Match>().LastOrDefault(m => m.Index + m.Length == body.Length);
        bool quote = exact != null && exact.Length > 2 && "\"\u201D\u00BB".IndexOf(body[body.Length - 1]) >= 0 && "\"\u201E\u201C\u00AB".IndexOf(exact.Value[0]) >= 0;
        if (exact != null ? !quote || exact.Length == last.Length : !char.IsLetterOrDigit(body[body.Length - 1])) return;
        if (Laugh.IsMatch(last) || rejected.Contains("." + body.Length)) return;
        r.Dot = body.Length;
        r.Changes.Add("." + body.Length);
        r.Text = body + Mark(last) + r.Text.Substring(body.Length);
    }

    // A full stop added during a pause goes away when the user carries on with the same sentence.
    public static string DropDot(string text, int dot)
    {
        if (dot < 0 || dot >= text.Length || ".?!".IndexOf(text[dot]) < 0) return text;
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
        Eq(Apply("mysle ze jutro", reply, true, 2, none, new HashSet<string>()), "myślę że jutro");
        Eq(Apply("mysle ze jutro", reply, true, 0, none, new HashSet<string>()), "myślę ze jutro");
        Eq(Apply("mysle ze jutro", reply, true, 2, new HashSet<string> { "0:mysle" }, new HashSet<string>()), "mysle że jutro");
        Eq(Choose("MORFOLOGIK_RULE_PL_PL", "Zorvex", new List<string> { "Zorvek" }), null);
        Eq(DropDot("Idę do. sklepu", 6), "Idę do sklepu");
        Eq(DropDot("Idę do domu. Potem", 11), "Idę do domu. Potem");
        Eq(End("Idę do domu "), "Idę do domu. ");
        Eq(End("Gdzie teraz jesteś"), "Gdzie teraz jesteś?");
        Eq(End("ok dobra"), "ok dobra.");
        Eq(End("ok"), "ok");
        Eq(End("co dzisiaj robisz"), "co dzisiaj robisz?");
        Eq(End("jak wrócę to zadzwonię"), "jak wrócę to zadzwonię.");
        var bad = new List<string>();
        foreach (string s in ("co robisz|Siema, co dzisiaj robisz, bo ja idę do kina|siema co robisz|hej co tam u ciebie|jak to działa|kto idzie jutro|kiedy wracamy|idziesz jutro do szkoły|masz czas|widziałeś to|jesteś w domu|ile to kosztuje|o której będziesz|" +
            "fajne to było, nie|którą wersję mam pobrać|możesz mi pomóc|co to jest|are you coming|what are you doing|where are u|you ok|how you doing|is the shop open|it's nice, isn't it|does it work|wanna play|" +
            "hey can you help me|why not|did anyone see it|when is the party|what time is it|bro what is this").Split('|')) if (End(s) != s + "?") bad.Add(End(s));
        foreach (string s in ("nie wiem co robisz|jak wrócę to zadzwonię|jak zwykle nic|jak przyjdziesz, to pogadamy|kto pierwszy, ten lepszy|idę do domu|musisz to zobaczyć|kiedyś tam byłem|zawsze tak jest|wiesz że tak jest|when i get home i will call|do your homework|have a nice day|" +
            "i know what you mean|whatever you want|nasz dom jest duży|co prawda pada").Split('|')) if (End(s) != s + ".") bad.Add(End(s));
        Eq(string.Join(" / ", bad), "");
        Eq(Local("Siema co dzisiaj robisz", none, new HashSet<string>()), "Siema, co dzisiaj robisz");
        Eq(Local("Siema wszystkim", none, new HashSet<string>()), "Siema wszystkim");
        Eq(Local("Hi John", none, new HashSet<string>()), "Hi John");
        Eq(Local("hey what are you doing", none, new HashSet<string>()), "hey, what are you doing");
        Eq(End("Siema, co dzisiaj robisz"), "Siema, co dzisiaj robisz?");
        if (Speller.Polish("przyjsc") != null) Eq(Local("nwm moze przyjde pozniej ", none, new HashSet<string>()), "nie wiem, może przyjdę później ");
        if (Speller.Polish("przyjsc") != null)
        {
            Eq(Local("nei wiem ktso to zrboic umie ", none, new HashSet<string>()), "nie wiem ktoś to zrobić umie ");
            Eq(Local("on porpaia to szysbze niehc ejstem wlasnei tetsujesz dizala teraaz jets wogole ", none, new HashSet<string>()), "on poprawia to szybsze niech jestem właśnie testujesz działa teraz jest w ogóle ");
            Eq(Local("ziom ta apka na discord jest spoko bro Kasia tez ", none, new HashSet<string>()), "ziom ta apka na discord jest spoko bro Kasia też ");
        }
        Eq(Local("teh dog dont liek me cuz it is new here ", none, new HashSet<string>()), "the dog don't liek me because it is new here ");
        foreach (string s in new[] { "napisal \"nei wiem co\" ", "\u201Emoge isc\u201D ", "zobacz https://moge.pl/isc ", "wejdz na github.com/moge ", "@moge ", "`dont` ", "plik moge.txt " })
        {
            string g = Local(s, none, new HashSet<string>());
            foreach (Match m in Verbatim.Matches(s)) if (!g.Contains(m.Value)) throw new Exception("touched " + m.Value + ": " + g);
        }
        Eq(End("zobacz https://a.pl/b"), "zobacz https://a.pl/b");
        Eq(End("powiedział \"nie wiem"), "powiedział \"nie wiem");
        Eq(End("powiedział \"nie wiem\""), "powiedział \"nie wiem\".");
        Eq(End(Local("hello big guy how are you doing today", none, new HashSet<string>())), "hello big guy, how are you doing today?");
        Eq(End(Local("Hello ALEX how are u", none, new HashSet<string>())), "Hello ALEX, how are you?");
        Eq(End(Local("im good tyfa how about you", none, new HashSet<string>())), "I'm good thank you for asking how about you?");
        Eq(End(Local("she dont know its raining", none, new HashSet<string>())), "she doesn't know it's raining.");
        Eq(End("I'm going to the store do you want anything"), "I'm going to the store do you want anything?");
        Eq(Local("your the best", none, new HashSet<string>()), "you're the best");
        Eq(Local("to jest dobre i fajne", none, new HashSet<string>()), "to jest dobre i fajne");
        Eq(End(Local("idk what u mean", none, new HashSet<string>())), "I don't know what you mean.");
        if (Speller.Polish("przyjsc") != null) Eq(End(Local("siema ziom co robisz", none, new HashSet<string>())), "siema, ziom, co robisz?");
        Eq(End("ale beka XD"), "ale beka XD");
        Eq(Local("xd to jest wogole dziwne ", none, new HashSet<string>()), "XD to jest w ogóle dziwne ");
        Eq(Local("how are u ", none, new HashSet<string>()), "how are you ");
        Eq(Local("jestem u ciebie ", none, new HashSet<string>()), "jestem u ciebie ");
        Eq(End("what a day"), "what a day!");
        Eq(End("sto lat kochana"), "sto lat kochana!");
        if (Speller.Polish("przyjsc") != null) Eq(Local("pojade tam wlaczyc swiatlo ", none, new HashSet<string>()), "pojadę tam włączyć światło ");
        if (Speller.Polish("przyjsc") != null) Eq(Local("mysle ze nie przyjde bo jestem chory ale zadzwonie ", none, new HashSet<string>()), "myślę, że nie przyjdę, bo jestem chory, ale zadzwonię ");
        Eq(Local("the base is made here ", none, new HashSet<string>()), "the base is made here ");
        Eq(Capital("ide tam", none, new HashSet<string>()), "Ide tam");
        Eq(Capital("https://a.pl", none, new HashSet<string>()), "https://a.pl");
        Eq(Local("Moge isc jutro moge", none, new HashSet<string>()), "Mogę iść jutro mogę");
        Eq(Local("moge isc ", new HashSet<string> { "0:moge" }, new HashSet<string>()), "moge iść ");
        Eq(Local("ill do it cuz i dont care", none, new HashSet<string>()), "I'll do it because I don't care");
        Eq(Local("I feel ill today", none, new HashSet<string>()), "I feel ill today");
        Eq(Swap("im here, u ok", w => Find(Short, w), true, none, new HashSet<string>()), "I'm here, you ok");
        Eq(Choose("MORFOLOGIK_RULE_EN_US", "helo", new List<string> { "held", "hello" }), "hello");
        Eq(End("Idę do domu!"), "Idę do domu!");
    }
    static string End(string s) { var r = new Result { Text = s }; AddEnd(r, new HashSet<string>(), 2); return r.Text; }
    static void Eq(string a, string b) { if (a != b) throw new Exception("got: " + a + " | want: " + b); }
}

