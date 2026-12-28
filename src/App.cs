using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// Settings, kept in HKCU\Software\Typefix.
static class Prefs
{
    const string Path = @"Software\Typefix", RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultSkip = "WindowsTerminal, cmd, powershell, pwsh, conhost, OpenConsole, mintty, putty, Code, Cursor, devenv, idea64, pycharm64, rider64, " +
        "webstorm64, sublime_text, notepad++, KeePass, KeePassXC, 1Password, Bitwarden, mstsc";
    static readonly Dictionary<string, object> cache = new Dictionary<string, object>(); // read on every key press

    static T Get<T>(string name, T fallback)
    {
        lock (cache)
        {
            object v;
            if (!cache.TryGetValue(name, out v))
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Path)) v = k == null ? null : k.GetValue(name);
                cache[name] = v = v is T ? v : fallback;
            }
            return (T)v;
        }
    }
    public static void Set(string name, object value)
    {
        lock (cache) cache[name] = value;
        using (var k = Registry.CurrentUser.CreateSubKey(Path)) k.SetValue(name, value);
    }

    public static bool Consent { get { return Get("Consent", 0) == 1; } }
    public static int Language { get { return Get("Language", 0); } }        // 0 auto, 1 Polish, 2 English
    public static int Variant { get { return Get("Variant", 0); } }          // 0 US, 1 UK
    public static int Delay { get { return Math.Max(100, Get("Delay", 250)); } }
    public static bool Spelling { get { return Get("Spelling", 1) == 1; } }
    public static bool Grammar { get { return Get("Grammar", 1) == 1; } }
    public static bool Capitals { get { return Get("Capitals", 1) == 1; } }
    public static bool EndMark { get { return Get("EndMark", 1) == 1; } }
    public static bool HoldEnter { get { return Get("HoldEnter", 1) == 1; } }
    public static bool Notify { get { return Get("Notify", 1) == 1; } }
    public static Keys Shortcut { get { return (Keys)Get("Shortcut", (int)(Keys.Control | Keys.Alt | Keys.P)); } }
    public static bool Online { get { return Get("Online", 1) == 1; } }
    public static string Keep { get { return Get("Keep", ""); } }          // words never changed
    public static string Own { get { return Get("Own", ""); } }            // typed=fixed pairs
    public static string Skip { get { return Get("Skip", DefaultSkip); } }
    public static string Server { get { string s = Get("Server", Fixer.PublicServer); return ValidServer(s) ? s : Fixer.PublicServer; } }

    // Typed text never travels unencrypted, except to this computer.
    public static bool ValidServer(string s)
    {
        Uri u;
        return Uri.TryCreate(s, UriKind.Absolute, out u) && (u.Scheme == "https" || (u.Scheme == "http" && u.IsLoopback));
    }

    public static bool Autostart
    {
        get { using (var k = Registry.CurrentUser.OpenSubKey(RunPath)) return k != null && k.GetValue("Typefix") != null; }
        set
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunPath))
                if (value) k.SetValue("Typefix", "\"" + Application.ExecutablePath + "\" --tray"); else k.DeleteValue("Typefix", false);
        }
    }

    public static string ShortcutText { get { return Describe(Shortcut); } }
    public static string Describe(Keys k)
    {
        return ((k & Keys.Control) != 0 ? "Ctrl+" : "") + ((k & Keys.Alt) != 0 ? "Alt+" : "") + ((k & Keys.Shift) != 0 ? "Shift+" : "") + (k & Keys.KeyCode);
    }
}

class App : ApplicationContext
{
    enum Stage { Words, Online, End } // built-in words at once, LanguageTool after a short pause, full stop after a longer one

    const int EndMs = 700, MaxText = 600, EnterMs = 700; // Enter waits for the fix, EnterMs at most
    static readonly IntPtr Mine = (IntPtr)0x54595046, Replayed = (IntPtr)0x54595047;
    // These report their text loosely, so a mismatch with the typed keys is not a reason to stop.
    static readonly HashSet<string> Chats = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "Discord", "DiscordPTB", "DiscordCanary", "Vesktop", "Slack", "Telegram", "Messenger", "WhatsApp", "WhatsApp.Root", "Signal", "ms-teams" };

    // Returns the text on screen that matches what was typed, or null when it must not be sent or changed.
    delegate string Inspector(IntPtr win, string typed, out bool start, out bool end, out string note);
    static Inspector inspect = Inspect; // all four replaced in tests
    static Func<int, string, bool> replace = ReplaceOnScreen;
    static Func<int, string> tail = ScreenTail;
    static Func<INPUT[], uint> send = k => SendInput((uint)k.Length, k, Marshal.SizeOf(typeof(INPUT)));

    readonly StringBuilder buf = new StringBuilder();
    readonly NotifyIcon tray = new NotifyIcon { Text = "Typefix" };
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer(), enterTimer = new System.Windows.Forms.Timer { Interval = EnterMs };
    readonly HookProc keyProc, mouseProc; // fields, so the GC keeps the delegates Windows calls
    readonly MainWindow ui;
    readonly HotKey hotKey;
    HashSet<string> rejected = new HashSet<string>();
    IntPtr window;
    Stage next;
    int version, session, misses, dot = -1;
    static int chatGap = 120, chatSettle = 130, chatPace = 15; // ms: editors like Discord's need a quiet moment before a fix, a rest after it, then the held keys one at a time
    bool chat;
    readonly List<KBD> waiting = new List<KBD>();
    bool enabled, started, busy, sending, deadKey, replaying, enterHeld, clean;
    DateTime retryAt;

    App()
    {
        ui = new MainWindow(() => enabled, Agree, Toggle, Quit, SetShortcut);
        tray.ContextMenu = new ContextMenu(new[] {
            new MenuItem("Open", delegate { Open(); }),
            new MenuItem("Turn on / off", delegate { Toggle(); }),
            new MenuItem("Quit", delegate { Quit(); }) });
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Open(); };
        tray.Icon = ui.Icon;
        timer.Tick += delegate { Correct(); };
        enterTimer.Tick += delegate { ReleaseEnter(); };
        keyProc = OnKey; mouseProc = OnMouse;
        hotKey = new HotKey(Toggle);
    }

    void Start()
    {
        IntPtr module = GetModuleHandle(null);
        if (SetWindowsHookEx(13, keyProc, module, 0) == IntPtr.Zero || SetWindowsHookEx(14, mouseProc, module, 0) == IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception();
        enabled = started = true;
        Task.Run(() => { if (Harper.Available) Harper.Check("Hello."); }); // ready before the first word
        if (hotKey.Register(Prefs.Shortcut)) Notify(true);
        else Toast.Pop("Shortcut is taken", Prefs.ShortcutText + " belongs to another app", true);
    }

    void Agree() { Prefs.Set("Consent", 1); Start(); }
    void Open() { ui.Show(); if (ui.WindowState == FormWindowState.Minimized) ui.WindowState = FormWindowState.Normal; ui.Activate(); }
    void Quit() { ReleaseEnter(); tray.Visible = false; Harper.Stop(); ExitThread(); }

    void Notify(bool on)
    {
        if (Prefs.Notify) Toast.Pop(on ? "Typefix is on" : "Typefix is off", Prefs.ShortcutText + (on ? " turns it off" : " turns it on"), on);
    }

    bool SetShortcut(Keys k)
    {
        if (hotKey.Register(k)) { Prefs.Set("Shortcut", (int)k); return true; }
        hotKey.Register(Prefs.Shortcut);
        return false;
    }

    void Toggle()
    {
        if (!started) return; // nothing runs before consent
        ReleaseEnter();
        enabled = !enabled;
        Clear();
        ui.ShowState();
        Notify(enabled);
    }

    void Status(string s)
    {
        ui.Status = s;
        tray.Text = ("Typefix: " + s).Substring(0, Math.Min(63, s.Length + 9));
    }

    void Clear()
    {
        buf.Clear(); version++; session++; dot = -1; clean = false; timer.Stop();
        rejected = new HashSet<string>();
    }

    IntPtr OnMouse(int code, IntPtr msg, IntPtr data)
    {
        int m = (int)msg;
        if (code >= 0 && (m == 0x201 || m == 0x204 || m == 0x207)) { ReleaseEnter(); Clear(); }
        return CallNextHookEx(IntPtr.Zero, code, msg, data);
    }

    IntPtr OnKey(int code, IntPtr msg, IntPtr data)
    {
        if (code >= 0 && enabled)
        {
            var k = (KBD)Marshal.PtrToStructure(data, typeof(KBD));
            // Presses and releases are both held and replayed in order; a lone Ctrl press would leave Ctrl stuck.
            if (k.extra != Mine && k.extra != Replayed && (sending || replaying || enterHeld))
            {
                bool repeat = enterHeld && k.vk == 13 && waiting.All(w => w.vk == 13); // Enter kept down
                if (!repeat) waiting.Add(k);
                return (IntPtr)1;
            }
            if (k.extra != Mine && ((int)msg == 0x100 || (int)msg == 0x104) && Key(k)) return (IntPtr)1;
        }
        return CallNextHookEx(IntPtr.Zero, code, msg, data);
    }

    static bool Down(int vk) { return GetAsyncKeyState(vk) < 0; }

    // A held Enter must always reach the app.
    void ReleaseEnter()
    {
        if (!enterHeld || sending) return; // Correct releases it after the fix
        enterHeld = false; enterTimer.Stop();
        send(new[] { Press(13, 0, 0), Press(13, 0, 2) });
        Clear();
        Replay();
    }

    bool HoldEnter()
    {
        string typed = buf.ToString();
        if (!Prefs.HoldEnter || !Regex.IsMatch(typed, @"\p{L}{2}") || "/!".IndexOf(typed.TrimStart().PadRight(1)[0]) >= 0) return false; // a command
        if ("@#:/".IndexOf(typed.Substring(typed.LastIndexOf(' ') + 1).PadRight(1)[0]) >= 0) return false; // Enter picks a suggestion
        enterHeld = true;
        enterTimer.Start();
        Schedule(clean ? Stage.End : Stage.Online, 1);
        return true;
    }

    // true = swallow the key
    bool Key(KBD k)
    {
        int vk = (int)k.vk;
        if (vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0x14 || (vk >= 0xA0 && vk <= 0xA5)) return false;
        IntPtr fg = GetForegroundWindow();
        if (fg != window) { Clear(); window = fg; chat = IsChat(fg); }
        bool ctrl = Down(0x11), alt = Down(0x12), altGr = Down(0xA5) && ctrl;
        if (vk == 13 && !Down(0x10) && !ctrl && !alt && HoldEnter()) return true;
        if (((ctrl || alt) && !altGr) || Down(0x5B) || Down(0x5C)) { Clear(); return false; }
        if (vk == 8)
        {
            if (buf.Length == 0) return false;
            buf.Length--; Touch(false); return false;
        }
        string s;
        if (vk == 0xE7) s = ((char)k.scan).ToString();
        else
        {
            var state = new byte[256];
            if (Down(0x10)) state[0x10] = 0x80;
            if (altGr) state[0x11] = state[0x12] = 0x80;
            if ((GetKeyState(0x14) & 1) != 0) state[0x14] = 1;
            var chars = new StringBuilder(8);
            uint pid;
            // Flag 4 leaves the keyboard state alone; without it, accents typed with dead keys break.
            int n = ToUnicodeEx(k.vk, k.scan, state, chars, 8, 4, GetKeyboardLayout(GetWindowThreadProcessId(fg, out pid)));
            if (n < 0) { Clear(); deadKey = true; return false; }
            s = n == 1 ? chars.ToString(0, 1) : "";
        }
        if (deadKey || s == "" || char.IsControl(s[0]) || char.IsSurrogate(s[0])) { deadKey = false; Clear(); return false; }
        if (buf.Length >= MaxText) Clear();
        buf.Append(s);
        Touch(!char.IsLetterOrDigit(s[0]));
        return false;
    }

    void Touch(bool wordEnded)
    {
        version++; clean = false;
        Schedule(wordEnded ? Stage.Words : Stage.Online, wordEnded ? (chat ? chatGap : 1) : Prefs.Delay);
    }

    static bool IsChat(IntPtr win)
    {
        uint pid;
        GetWindowThreadProcessId(win, out pid);
        try { using (var p = Process.GetProcessById((int)pid)) return Chats.Contains(p.ProcessName); }
        catch (ArgumentException) { return false; }
    }

    void Schedule(Stage stage, int ms) { next = stage; timer.Stop(); timer.Interval = Math.Max(1, ms); timer.Start(); }

    static bool HasWord(string s) { return Regex.IsMatch(s, @"\p{L}{3}|\p{L}\s+\p{L}"); }

    async void Correct()
    {
        if (busy || replaying) return; // the timer keeps ticking and tries again
        timer.Stop();
        string typed = buf.ToString();
        if (!HasWord(typed) && !enterHeld) return;
        int v = version, ses = session, oldDot = dot;
        var skip = rejected;
        IntPtr win = window;
        bool forEnter = enterHeld;
        Stage stage = next == Stage.Online && clean ? Stage.End : next;
        bool online = stage == Stage.Online && DateTime.Now >= retryAt && !Fixer.Busy;
        int minWords = !Prefs.EndMark ? 0 : forEnter ? 1 : stage == Stage.End ? 2 : 0;
        bool polish = false;
        string note = null, screen = null;
        var clock = Stopwatch.StartNew();
        busy = true;
        try
        {
            var r = await Task.Run(() =>
            {
                bool start, end;
                screen = inspect(win, typed, out start, out end, out note);
                if (screen == null) return null;
                polish = Speller.IsPolish(screen);
                return Fixer.Fix(Fixer.DropDot(screen, oldDot), start, end ? minWords : 0, online, forEnter || stage == Stage.End ? 2 : stage == Stage.Online ? 1 : 0, skip);
            });
            if (ses != session || GetForegroundWindow() != win) return;
            if (r == null) { Status(note); return; }
            if (dot >= 0) dot += r.Text.Length - screen.Length; // only spaces can follow it, so its distance from the end holds
            string now = buf.ToString(), more = "";
            if (v != version)
            {
                // The user typed on meanwhile: keep the fix and put the new letters behind it.
                if (chat || screen != typed || !now.StartsWith(typed, StringComparison.Ordinal)) return;
                more = now.Substring(typed.Length);
            }
            else now = screen;
            if (Down(0x10) || Down(0x11) || Down(0x12)) { if (!forEnter && v == version) Schedule(stage, 30); return; }
            string target = more == "" ? r.Text : Fixer.DropDot(r.Text + more, r.Dot >= 0 ? r.Dot : dot);
            if (target != now)
            {
                bool done = await Replace(now, target);
                if (ses != session) return;
                if (!done)
                {
                    // The app has not caught up with the keys yet.
                    if (++misses < 4 && !forEnter) Schedule(stage, 80);
                    return;
                }
            }
            misses = 0;
            buf.Clear().Append(target);
            if (more == "" && r.Dot >= 0) dot = r.Dot;
            else if (dot < 0 || dot >= target.Length || ".?!".IndexOf(target[dot]) < 0 || target.Substring(dot + 1).Trim() != "") dot = -1;
            rejected.UnionWith(r.Changes);
            if (target != now) Status("fixed in " + clock.ElapsedMilliseconds + " ms");
            else if (stage == Stage.Online && !online && polish && Prefs.Online) Status("server limit, only built-in words for now");
            if (v != version) return; // Touch has already scheduled the next step
            if (waiting.Count > 0) return; // these keys schedule it
            if (stage == Stage.Words) Schedule(Stage.Online, Prefs.Delay);
            else
            {
                clean = true;
                if (stage == Stage.Online && Prefs.EndMark && !forEnter) Schedule(Stage.End, Math.Max(1, EndMs - Prefs.Delay));
            }
        }
        catch (WebException ex)
        {
            var reply = ex.Response as HttpWebResponse;
            retryAt = DateTime.Now.AddSeconds(10);
            Status(reply != null && (int)reply.StatusCode == 429 ? "server limit, only built-in words for now" : "no connection to the server");
            if (v == version && !forEnter) Schedule(Stage.End, 1); // offline fixes still apply
        }
        catch (Exception ex) { Status("error " + ex.GetType().Name); }
        finally
        {
            busy = false;
            if (forEnter) ReleaseEnter();
            Replay();
        }
    }

    static string Inspect(IntPtr win, string typed, out bool start, out bool end, out string note)
    {
        start = end = true;
        note = null;
        uint pid;
        GetWindowThreadProcessId(win, out pid);
        bool chat;
        using (var p = Process.GetProcessById((int)pid))
        {
            note = "skipping " + p.ProcessName;
            if (p.Id == Process.GetCurrentProcess().Id || Prefs.Skip.Split(',').Any(x => x.Trim().Equals(p.ProcessName, StringComparison.OrdinalIgnoreCase))) return null;
            chat = Chats.Contains(p.ProcessName);
        }
        AutomationElement el;
        try
        {
            note = "skipping a password, address or search field";
            el = AutomationElement.FocusedElement;
            if (el == null || el.Current.IsPassword) return null;
            if (Regex.IsMatch(el.Current.Name ?? "", "address and search bar|pasek adresu|^(search|szukaj|wyszukaj)", RegexOptions.IgnoreCase)) return null;
        }
        catch (Exception) { note = "cannot tell if this is a password field"; return null; }
        try
        {
            object o;
            if (!el.TryGetCurrentPattern(TextPattern.Pattern, out o)) return typed;
            var sel = ((TextPattern)o).GetSelection();
            if (sel.Length == 0) return typed;
            var before = sel[0].Clone();
            before.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -(typed.Length + 8));
            string b = Clean(before.GetText(-1)), screen = Match(b, Clean(typed));
            note = "the text on screen differs from what you typed";
            if (screen == null) return chat ? typed : null; // chat apps report their text loosely
            b = b.Substring(0, b.Length - screen.Length);
            if (b != "" && char.IsLetterOrDigit(b[b.Length - 1])) { note = "started in the middle of a word"; return null; }
            string t = b.TrimEnd(' ');
            start = t == "" || ".!?\r\n\uFFFC".IndexOf(t[t.Length - 1]) >= 0;
            var after = sel[0].Clone();
            after.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 2);
            string a = Clean(after.GetText(-1)).TrimStart(' ');
            end = a == "" || a[0] == '\r' || a[0] == '\n' || a[0] == '\uFFFC';
            return screen == Clean(typed) ? typed : screen;
        }
        catch (Exception) { return typed; } // the app does not expose its text; trust the keys
    }

    static string Clean(string s) { return s.Replace('\u00A0', ' ').Replace("\uFEFF", "").Replace("\u200B", ""); }

    // Windows and some apps correct words themselves, so take their version when it is close to what was typed.
    static string Match(string before, string typed)
    {
        if (before.EndsWith(typed, StringComparison.Ordinal)) return typed;
        string best = null;
        int least = typed.Length / 5 + 1;
        for (int n = Math.Max(1, typed.Length - 4); n <= Math.Min(before.Length, typed.Length + 4); n++)
        {
            string s = before.Substring(before.Length - n);
            int d = Fixer.Distance(s, typed);
            if (d < least && s.IndexOfAny(new[] { '\r', '\n', '\uFFFC' }) < 0) { least = d; best = s; }
        }
        return best;
    }

    // A key pressed while the fix is being typed would land in the middle of it, so OnKey holds it back until Replay.
    // Editors like Discord's apply input late and scramble what comes too early, so every step waits until it shows on screen.
    async Task<bool> Replace(string old, string now)
    {
        int same = 0;
        while (same < old.Length && same < now.Length && old[same] == now[same]) same++;
        string kept = old.Substring(0, same), text = now.Substring(same);
        sending = true;
        try
        {
            if (!await Shows(old, null)) return false;
            string before = chat ? tail(old.Length + 8) : null;
            if (same < old.Length)
            {
                if (!replace(old.Length - same, "")) return false;
                await Shows(kept, old);
                if (chat && !await Trim(before, old.Substring(same))) return false;
            }
            if (text != "" && !replace(0, text)) return false;
            await Shows(now, null);
            if (chat) await Task.Delay(chatSettle);
            return true;
        }
        finally { sending = false; }
    }

    // Discord sometimes drops a backspace: compare with the screen and delete what is left.
    async Task<bool> Trim(string before, string removed)
    {
        if (before == null) return true;
        string want = before.Substring(0, before.Length - Clean(removed).Length);
        for (int i = 0; i < 4; i++)
        {
            await Task.Delay(40);
            string s = tail(want.Length + removed.Length);
            if (s == null || s.EndsWith(want, StringComparison.Ordinal) && (want != "" || s.Trim() == "" || "\r\n\uFFFC".IndexOf(s[s.Length - 1]) >= 0)) return true;
            int left = 1;
            while (left < removed.Length && !s.EndsWith(want + removed.Substring(0, left), StringComparison.Ordinal)) left++;
            if (left == removed.Length) return false;
            replace(left, "");
        }
        return false;
    }

    static Task<bool> Shows(string text, string gone)
    {
        return Task.Run(() =>
        {
            var clock = Stopwatch.StartNew();
            do
            {
                string s = tail(Math.Max(text.Length, gone == null ? 0 : gone.Length) + 8);
                if (s == null) return true; // the app does not expose its text
                if (s.EndsWith(Clean(text), StringComparison.Ordinal) && (gone == null || !s.EndsWith(Clean(gone), StringComparison.Ordinal))) return true;
                Thread.Sleep(4);
            } while (clock.ElapsedMilliseconds < 200);
            return false;
        });
    }

    // Text just before the caret, null when unknown.
    static string ScreenTail(int length)
    {
        try
        {
            object o;
            if (!AutomationElement.FocusedElement.TryGetCurrentPattern(TextPattern.Pattern, out o)) return null;
            var sel = ((TextPattern)o).GetSelection();
            if (sel.Length == 0) return null;
            sel[0].MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -length);
            return Clean(sel[0].GetText(-1));
        }
        catch (Exception) { return null; }
    }

    async void Replay()
    {
        if (replaying) return;
        replaying = true; // keys pressed now queue up behind the held ones
        try
        {
            while (waiting.Count > 0)
            {
                var k = waiting[0];
                waiting.RemoveAt(0);
                var key = Press(k.vk == 0xE7 ? (ushort)0 : (ushort)k.vk, (ushort)k.scan, (k.vk == 0xE7 ? 4u : k.flags & 1) | (k.flags & 0x80) >> 6); // 0x80: released
                key.u.ki.extra = Replayed;
                send(new[] { key });
                if (chat && (k.flags & 0x80) == 0) await Task.Delay(chatPace);
            }
        }
        finally { replaying = false; }
    }

    static bool ReplaceOnScreen(int remove, string text)
    {
        var gui = new GUI { size = Marshal.SizeOf(typeof(GUI)) };
        if (GetGUIThreadInfo(0, ref gui) && gui.focus != IntPtr.Zero)
        {
            var name = new StringBuilder(64);
            GetClassName(gui.focus, name, 64);
            // Windows text boxes take the change in one step; Notepad garbles fast simulated typing.
            if (Regex.IsMatch(name.ToString(), "^(Edit|RichEdit.*|RICHEDIT.*)$"))
            {
                int from, to;
                SendMessage(gui.focus, 0xB0, out from, out to);
                if (from != to || from < remove) return false;
                SendMessage(gui.focus, 0xB1, (IntPtr)(to - remove), (IntPtr)to);
                SendMessage(gui.focus, 0xC2, (IntPtr)1, text);
                return true;
            }
        }
        var keys = new List<INPUT>();
        for (int i = 0; i < remove; i++) { keys.Add(Press(8, 0x0E, 0)); keys.Add(Press(8, 0x0E, 2)); }
        foreach (char c in text) { keys.Add(Press(0, c, 4)); keys.Add(Press(0, c, 6)); }
        return keys.Count == 0 || send(keys.ToArray()) == keys.Count;
    }

    static INPUT Press(ushort vk, ushort scan, uint flags)
    {
        return new INPUT { type = 1, u = new UNION { ki = new KEYIN { vk = vk, scan = scan, flags = flags, extra = Mine } } };
    }

    static void SelfTest()
    {
        Fixer.SelfTest();
        if (Harper.Available)
        {
            var r = Fixer.Fix("i cant beleive she definately liked it", true, 2, false, 2, new HashSet<string>());
            Harper.Stop();
            if (r.Text != "I can't believe she definitely liked it.") throw new Exception("Harper: " + r.Text);
        }
        if (Match("Hej. mysle ze nie mogę", "mysle ze nie moge") != "mysle ze nie mogę") throw new Exception("Match: close text");
        if (Match("cos zupelnie innego", "mysle ze nie moge") != null) throw new Exception("Match: other text");
        if (Prefs.ValidServer("http://example.com/v2/check") || !Prefs.ValidServer("http://localhost:8081/v2/check")) throw new Exception("ValidServer");
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--selftest")) { SelfTest(); return 0; }
        bool first;
        using (new Mutex(true, "Typefix-single-instance", out first))
        {
            if (!first) return 0;
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            var app = new App();
            app.tray.Visible = true;
            if (Prefs.Consent) app.Start();
            app.ui.ShowState();
            if (!Prefs.Consent || !args.Contains("--tray")) app.Open();
            Application.Run(app);
        }
        return 0;
    }

    class HotKey : NativeWindow
    {
        readonly Action pressed;
        public HotKey(Action pressed) { this.pressed = pressed; CreateHandle(new CreateParams()); }
        public bool Register(Keys k)
        {
            UnregisterHotKey(Handle, 1);
            uint mods = 0x4000u | ((k & Keys.Alt) != 0 ? 1u : 0) | ((k & Keys.Control) != 0 ? 2u : 0) | ((k & Keys.Shift) != 0 ? 4u : 0);
            return RegisterHotKey(Handle, 1, mods, (uint)(k & Keys.KeyCode));
        }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x312) pressed(); base.WndProc(ref m); }
    }

    delegate IntPtr HookProc(int code, IntPtr msg, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] struct KBD { public uint vk, scan, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYIN { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEIN { public int x, y; public uint data, flags, time; public IntPtr extra; } // sets the size of the union
    [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEIN mi; [FieldOffset(0)] public KEYIN ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
    [StructLayout(LayoutKind.Sequential)] struct GUI { public int size, flags; public IntPtr active, focus, capture, menuOwner, moveSize, caret; public int left, top, right, bottom; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUI info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, int msg, out int from, out int to);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, int msg, IntPtr from, IntPtr to);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, int msg, IntPtr undo, string text);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, IntPtr data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder buffer, int size, uint flags, IntPtr layout);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
}
