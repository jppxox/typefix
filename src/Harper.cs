using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

// English spelling and grammar, offline: talks to harper-ls (https://github.com/Automattic/harper) over its language server protocol.
static class Harper
{
    const string Doc = "file:///C:/typefix.txt";
    // Matters of taste, or already handled by Typefix.
    static readonly HashSet<string> Ignore = new HashSet<string> { "SentenceCapitalization", "LongSentences", "UnclosedQuotes", "AvoidCurses", "BoringWords", "SpelledNumbers", "NumberSuffixCapitalization",
        "Spaces", "EllipsisLength", "Dashes", "OxfordComma", "NoOxfordComma", "UseTitleCase", "WordPressDotcom", "ExpandTimeShorthands", "ExpandMemoryShorthands", "Cant", "LinkingVerbs", "NoFrenchSpaces", "DiscourseMarkers", "ToTwoToo", "OkToOkay", "Gonna", "Wanna" };
    static readonly object gate = new object();
    static readonly Queue<IDictionary<string, object>> inbox = new Queue<IDictionary<string, object>>();
    static Process server;
    static int id, version, failures;

    static string Exe { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "harper-ls.exe"); } }
    public static bool Available { get { return failures < 5 && File.Exists(Exe); } }

    // The answer in LanguageTool's form, so Fixer treats both alike. Null when Harper is slow or gone.
    public static IDictionary<string, object> Check(string text)
    {
        lock (gate)
        {
            try
            {
                Start();
                int v = ++version;
                Send(null, "textDocument/didChange", Map("textDocument", Map("uri", Doc, "version", v), "contentChanges", new object[] { Map("text", text) }));
                var found = Wait(m => (string)Get(m, "method") == "textDocument/publishDiagnostics" && (Get(m, "params", "version") == null || (int)Get(m, "params", "version") == v), 400);
                var matches = new List<object>();
                foreach (var d in ((IEnumerable)Get(found, "params", "diagnostics")).Cast<IDictionary<string, object>>().Take(30))
                {
                    string code = Convert.ToString(Get(d, "code"));
                    if (Ignore.Contains(code)) continue;
                    int request = Send(++id, "textDocument/codeAction", Map("textDocument", Map("uri", Doc), "range", d["range"], "context", Map("diagnostics", new object[] { d })));
                    var actions = Get(Wait(m => Get(m, "id") is int && (int)m["id"] == request, 400), "result") as IEnumerable;
                    int from = (int)Get(d, "range", "start", "character"), to = (int)Get(d, "range", "end", "character");
                    if (actions == null || to <= from || to > text.Length) continue;
                    var fixes = new List<object>();
                    foreach (var a in actions.OfType<IDictionary<string, object>>())
                    {
                        var changes = Get(a, "edit", "changes") as IDictionary<string, object>;
                        if (changes == null) continue;
                        foreach (var e in changes.Values.Cast<IEnumerable>().SelectMany(x => x.Cast<IDictionary<string, object>>()))
                            if ((int)Get(e, "range", "start", "character") == from && (int)Get(e, "range", "end", "character") == to) fixes.Add(Map("value", e["newText"]));
                    }
                    bool spelling = code == "SpellCheck" || code == "SplitWords";
                    matches.Add(Map("offset", from, "length", to - from, "replacements", fixes, "rule", Map("id", spelling ? "MORFOLOGIK_HARPER" : code, "issueType", spelling ? "misspelling" : "grammar")));
                }
                failures = 0;
                return Map("language", Map("code", "en-US"), "matches", matches);
            }
            catch (Exception) { failures++; Stop(); return null; }
        }
    }

    public static void Stop()
    {
        var p = server;
        server = null;
        if (p == null) return;
        try { p.Kill(); } catch (Exception) { } // already gone
        p.Dispose();
    }

    static void Start()
    {
        if (server != null && !server.HasExited) return;
        lock (inbox) inbox.Clear();
        var p = Process.Start(new ProcessStartInfo(Exe, "--stdio") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true });
        p.ErrorDataReceived += delegate { };
        p.BeginErrorReadLine();
        server = p;
        new Thread(() => Read(p)) { IsBackground = true }.Start();
        int request = Send(++id, "initialize", Map("processId", Process.GetCurrentProcess().Id, "rootUri", null, "capabilities", Map()));
        Wait(m => Get(m, "id") is int && (int)m["id"] == request, 3000);
        Send(null, "initialized", Map());
        Send(null, "textDocument/didOpen", Map("textDocument", Map("uri", Doc, "languageId", "plaintext", "version", ++version, "text", "Hello.")));
        Wait(m => (string)Get(m, "method") == "textDocument/publishDiagnostics", 5000); // loads the dictionary
    }

    static int Send(int? request, string method, object args)
    {
        var m = Map("jsonrpc", "2.0", "method", method, "params", args);
        if (request != null) m["id"] = request.Value;
        Write(m);
        return request ?? 0;
    }

    static void Write(object message)
    {
        byte[] body = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(message)), head = Encoding.ASCII.GetBytes("Content-Length: " + body.Length + "\r\n\r\n");
        var s = server.StandardInput.BaseStream;
        lock (s) { s.Write(head, 0, head.Length); s.Write(body, 0, body.Length); s.Flush(); }
    }

    static IDictionary<string, object> Wait(Func<IDictionary<string, object>, bool> wanted, int ms)
    {
        var clock = Stopwatch.StartNew();
        lock (inbox)
            while (true)
            {
                while (inbox.Count > 0) { var m = inbox.Dequeue(); if (wanted(m)) return m; }
                int left = ms - (int)clock.ElapsedMilliseconds;
                if (left <= 0 || !Monitor.Wait(inbox, left)) throw new TimeoutException();
            }
    }

    static void Read(Process p)
    {
        try
        {
            var s = p.StandardOutput.BaseStream;
            while (true)
            {
                int length = 0;
                for (string line = Line(s); line != ""; line = Line(s))
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line.Substring(15));
                var body = new byte[length];
                for (int n = 0; n < length;) { int got = s.Read(body, n, length - n); if (got <= 0) return; n += got; }
                var m = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(body));
                if (m.ContainsKey("method") && m.ContainsKey("id"))
                {
                    // The server asks for settings: default ones, with the chosen dialect.
                    var items = Get(m, "params", "items") as IEnumerable;
                    object result = items == null ? null : items.Cast<object>().Select(x => (object)Map("dialect", Prefs.Variant == 1 ? "British" : "American")).ToArray();
                    Write(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", m["id"] }, { "result", result } });
                }
                else lock (inbox) { inbox.Enqueue(m); Monitor.PulseAll(inbox); }
            }
        }
        catch (Exception) { } // the process ended; the next Check starts a new one
    }

    static string Line(Stream s)
    {
        var sb = new StringBuilder();
        for (int c = s.ReadByte(); c != '\n'; c = s.ReadByte()) { if (c < 0) throw new EndOfStreamException(); if (c != '\r') sb.Append((char)c); }
        return sb.ToString();
    }

    static Dictionary<string, object> Map(params object[] pairs)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
        return d;
    }

    static object Get(object from, params string[] path)
    {
        foreach (string key in path)
        {
            var d = from as IDictionary<string, object>;
            if (d == null || !d.TryGetValue(key, out from)) return null;
        }
        return from;
    }
}
