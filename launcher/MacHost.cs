using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Neptune;

// AppKit owns the window and the dialogs. A WKWebView hosts the same bundled page as WebView2 and WebKitGTK.
// There is no binding library: the Objective-C runtime is called as the C it is (objc_msgSend), which Native
// AOT compiles as written. The window keeps macOS's own title bar (the traffic lights, dragging, full
// screen), made transparent over the page's colour, so the page draws no window buttons here.
sealed class MacHost(bool test, string? saveDirectory) : IDesktopHost
{
    readonly string pagePath = Path.Combine(AppPaths.Resources, "ui", App.Page);
    readonly int uiThread = Environment.CurrentManagedThreadId;
    // the callbacks AppKit and WebKit hold as plain function pointers: kept, or the collector frees them
    readonly List<Delegate> callbacks = [];
    App controller = null!;
    IntPtr handler;    // our one Objective-C object: every delegate and the page's message channel
    IntPtr window;
    IntPtr view;
    string? panelFilter;   // the open panel's file name or "*.ext", while one is up
    bool handlingMessage;
    bool closed;

    public int Run()
    {
        controller = new App(this, test, saveDirectory);
        try
        {
            NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
            NativeLibrary.Load("/System/Library/Frameworks/WebKit.framework/WebKit");
        }
        catch (DllNotFoundException error)
        {
            throw new InvalidOperationException("AppKit and WebKit are needed to launch the macOS build.", error);
        }

        var pool = New("NSAutoreleasePool");
        var app = Send(Cls("NSApplication"), Sel("sharedApplication"));
        Send(app, Sel("setActivationPolicy:"), 0);   // a regular app: a Dock icon and a menu bar, also when not started from a bundle
        // the page is dark only: the title bar, the menus and the file dialogs follow it
        Send(app, Sel("setAppearance:"), Send(Cls("NSAppearance"), Sel("appearanceNamed:"), Str("NSAppearanceNameDarkAqua")));
        handler = Send(Send(HandlerClass(), Sel("alloc")), Sel("init"));
        Send(app, Sel("setDelegate:"), handler);
        Send(app, Sel("setMainMenu:"), MainMenu(app));
        // not started from the .app (a build run from Terminal), or an app built where no icon could be made:
        // the Dock shows a generic program without this
        if (!AppPaths.MacBundle || !File.Exists(Path.Combine(AppPaths.Resources, "neptune.icns")))
        {
            var icon = Send(Send(Cls("NSImage"), Sel("alloc")), Sel("initWithContentsOfFile:"), Str(Path.Combine(AppPaths.Resources, "neptune.ico")));
            if (icon != IntPtr.Zero) Send(app, Sel("setApplicationIconImage:"), icon);
        }

        // titled, closable, miniaturizable, resizable; a buffered backing store
        window = SendRect(Send(Cls("NSWindow"), Sel("alloc")), Sel("initWithContentRect:styleMask:backing:defer:"),
            new CGRect(0, 0, 1280, 820), 1 | 2 | 4 | 8, 2, 0);
        Send(window, Sel("setReleasedWhenClosed:"), 0);
        Send(window, Sel("setTitle:"), Str(App.Title + (test ? " (test profile)" : "")));
        // macOS's own title bar over the page's colour, without its text: the page has its wordmark right below
        Send(window, Sel("setTitlebarAppearsTransparent:"), 1);
        Send(window, Sel("setTitleVisibility:"), 1);   // NSWindowTitleHidden
        Send(window, Sel("setBackgroundColor:"), SendColor(Cls("NSColor"), Sel("colorWithSRGBRed:green:blue:alpha:"), 17 / 255.0, 17 / 255.0, 21 / 255.0, 1));
        SendSize(window, Sel("setContentMinSize:"), new CGSize(960, 600));
        Send(window, Sel("setDelegate:"), handler);

        var config = New("WKWebViewConfiguration");
        // nothing of the page is kept between starts: its state is the launcher's settings file
        Send(config, Sel("setWebsiteDataStore:"), Send(Cls("WKWebsiteDataStore"), Sel("nonPersistentDataStore")));
        var content = Send(config, Sel("userContentController"));
        Send(content, Sel("addScriptMessageHandler:name:"), handler, Str("vism"));
        // no context menu (Reload, Back): as in the other two hosts
        var quiet = Send(Send(Cls("WKUserScript"), Sel("alloc")), Sel("initWithSource:injectionTime:forMainFrameOnly:"),
            Str("document.addEventListener('contextmenu', (e) => e.preventDefault());"), 0, 1);
        Send(content, Sel("addUserScript:"), quiet);
        view = SendRectObject(Send(Cls("WKWebView"), Sel("alloc")), Sel("initWithFrame:configuration:"), new CGRect(0, 0, 1280, 820), config);
        if (view == IntPtr.Zero) throw new InvalidOperationException("Could not create the WebKit view.");
        // no white flash before the page draws: the window's colour shows through until then
        if (SendBool(view, Sel("respondsToSelector:"), Sel("_setDrawsBackground:")) != 0 || SendBool(view, Sel("respondsToSelector:"), Sel("setDrawsBackground:")) != 0)
            Send(view, Sel("setValue:forKey:"), Send(Cls("NSNumber"), Sel("numberWithBool:"), 0), Str("drawsBackground"));
        Send(view, Sel("setNavigationDelegate:"), handler);
        Send(window, Sel("setContentView:"), view);

        Send(window, Sel("center"));
        Send(window, Sel("setFrameAutosaveName:"), Str("ProjectNeptune" + (test ? "-test" : "")));   // where it was left last time
        Send(window, Sel("makeKeyAndOrderFront:"), IntPtr.Zero);
        Send(app, Sel("activateIgnoringOtherApps:"), 1);
        LoadPage();
        Send(pool, Sel("drain"));
        Send(app, Sel("run"));   // until the window closes: the app then ends (terminate:)
        return 0;
    }

    void LoadPage()
    {
        var page = FileUrl(pagePath, false);
        // the page's scripts, styles, fonts and icon are files beside it: the ui folder, and nothing else, is readable
        Send(view, Sel("loadFileURL:allowingReadAccessToURL:"), page, FileUrl(Path.GetDirectoryName(pagePath)!, true));
    }

    // ---- our Objective-C class: one object is the app's, the window's, the view's and the panels' delegate ----
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Imp1(IntPtr self, IntPtr sel, IntPtr a);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Imp2(IntPtr self, IntPtr sel, IntPtr a, IntPtr b);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Imp3(IntPtr self, IntPtr sel, IntPtr a, IntPtr b, IntPtr c);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte Ask1(IntPtr self, IntPtr sel, IntPtr a);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte Ask2(IntPtr self, IntPtr sel, IntPtr a, IntPtr b);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void PolicyBlock(IntPtr block, nint policy);

    IntPtr HandlerClass()
    {
        var cls = objc_allocateClassPair(Cls("NSObject"), "NeptuneHost", 0);
        if (cls == IntPtr.Zero) throw new InvalidOperationException("Could not register the launcher's Objective-C class.");
        // BOOL is a signed char on Intel and a bool on Apple silicon
        var yesNo = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "B" : "c";
        void Add<T>(string selector, T imp, string types) where T : Delegate
        {
            callbacks.Add(imp);
            class_addMethod(cls, Sel(selector), Marshal.GetFunctionPointerForDelegate(imp), types);
        }
        Add<Imp2>("userContentController:didReceiveScriptMessage:", Receive, "v@:@@");
        Add<Imp3>("webView:decidePolicyForNavigationAction:decisionHandler:", DecidePolicy, "v@:@@@?");
        Add<Imp3>("webView:didFailProvisionalNavigation:withError:", LoadFailed, "v@:@@@");
        Add<Imp1>("webViewWebContentProcessDidTerminate:", (_, _, _) => { if (!closed) LoadPage(); }, "v@:@");
        Add<Imp1>("windowWillClose:", (_, _, _) => { closed = true; Send(Send(Cls("NSApplication"), Sel("sharedApplication")), Sel("terminate:"), IntPtr.Zero); }, "v@:@");
        Add<Ask1>("applicationShouldTerminateAfterLastWindowClosed:", (_, _, _) => 1, yesNo + "@:@");
        Add<Ask2>("panel:shouldEnableURL:", PanelEnables, yesNo + "@:@@");
        Add<Imp1>("deliver:", Deliver, "v@:@");
        foreach (var protocol in new[] { "WKScriptMessageHandler", "WKNavigationDelegate", "NSWindowDelegate", "NSApplicationDelegate", "NSOpenSavePanelDelegate" })
            if (objc_getProtocol(protocol) is var p && p != IntPtr.Zero) class_addProtocol(cls, p);
        objc_registerClassPair(cls);
        return cls;
    }

    // the page's messages: JSON text (home.js)
    void Receive(IntPtr self, IntPtr sel, IntPtr contentController, IntPtr message)
    {
        if (closed || handlingMessage) return;
        try
        {
            var body = Send(message, Sel("body"));
            if (body == IntPtr.Zero || SendBool(body, Sel("isKindOfClass:"), Cls("NSString")) == 0) return;
            if (Text(body) is not string json) return;
            handlingMessage = true;
            controller.OnMessage(json);
        }
        catch (Exception error) { Console.Error.WriteLine(App.Title + ": " + error.Message); }
        finally { handlingMessage = false; }
    }

    // the view shows the bundled page and goes nowhere else
    void DecidePolicy(IntPtr self, IntPtr sel, IntPtr webView, IntPtr action, IntPtr decision)
    {
        var allow = false;
        try
        {
            var url = Send(Send(action, Sel("request")), Sel("URL"));
            allow = url != IntPtr.Zero && SendBool(url, Sel("isFileURL")) != 0 && SamePath(Text(Send(url, Sel("path"))), pagePath);
        }
        catch { }
        // a block's function is the pointer after its isa, flags and reserved words
        Marshal.GetDelegateForFunctionPointer<PolicyBlock>(Marshal.ReadIntPtr(decision, 16))(decision, allow ? 1 : 0);
    }

    // one file by either of its names (a linked folder, /tmp and /private/tmp)
    static bool SamePath(string? a, string b)
    {
        static string Real(string path) => Text(Send(Str(path), Sel("stringByResolvingSymlinksInPath"))) ?? path;
        return a != null && (a == b || Real(a) == Real(b));
    }

    void LoadFailed(IntPtr self, IntPtr sel, IntPtr webView, IntPtr navigation, IntPtr error) =>
        Console.Error.WriteLine(App.Title + ": could not load the bundled interface.");

    public void Post(string json)
    {
        if (closed || view == IntPtr.Zero) return;
        var script = $"window.vismReceive?.({json});";
        if (Environment.CurrentManagedThreadId == uiThread)
        {
            Send(view, Sel("evaluateJavaScript:completionHandler:"), Str(script), IntPtr.Zero);
            return;
        }
        // from a worker thread (the game's output, a job's): the main thread evaluates it. Made and released
        // here, not autoreleased: a pool thread has no pool that ever drains.
        var text = SendText(Send(Cls("NSString"), Sel("alloc")), Sel("initWithUTF8String:"), script);
        if (text == IntPtr.Zero) return;
        Send(handler, Sel("performSelectorOnMainThread:withObject:waitUntilDone:"), Sel("deliver:"), text, 0);
        Send(text, Sel("release"));
    }

    void Deliver(IntPtr self, IntPtr sel, IntPtr script)
    {
        if (!closed) Send(view, Sel("evaluateJavaScript:completionHandler:"), script, IntPtr.Zero);
    }

    // ---- dialogs ----
    public string? ChooseExport(string filename) => Panel("Share this save as a zip", save: true,
        directory: Environment.GetFolderPath(Environment.SpecialFolder.Desktop), filename: filename).FirstOrDefault();

    public string[] ChooseImports() => Panel("Import GTA VI saves", multi: true, pattern: "*.zip");

    public string? ChooseSaveFolder(string? current) => Panel("Select the VIctory saves folder", folders: true, hidden: true,
        directory: current ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).FirstOrDefault();

    public string? PickFolder(string title) => Panel(title, folders: true).FirstOrDefault();

    public string? PickFile(string title, string pattern, string patternName) => Panel(title, pattern: pattern).FirstOrDefault();

    public void RevealExport(string path)
    {
        try { Process.Start("/usr/bin/open", ["-R", path]); } catch { }
    }

    // the title bar is macOS's own: these are the page's buttons of the other two hosts, kept for the interface
    public bool CustomFrame => false;
    public void Window(string cmd)
    {
        if (window == IntPtr.Zero) return;
        switch (cmd)
        {
            case "min": Send(window, Sel("miniaturize:"), IntPtr.Zero); break;
            case "max": Send(window, Sel("zoom:"), IntPtr.Zero); break;
            case "close": Send(window, Sel("performClose:"), IntPtr.Zero); break;
        }
    }

    // an open or save panel, app-modal as the other hosts' dialogs are; what was chosen, or nothing
    string[] Panel(string title, bool save = false, bool folders = false, bool multi = false, bool hidden = false,
        string? directory = null, string? filename = null, string? pattern = null)
    {
        var panel = Send(Cls(save ? "NSSavePanel" : "NSOpenPanel"), Sel(save ? "savePanel" : "openPanel"));
        Send(panel, Sel("setTitle:"), Str(title));
        Send(panel, Sel("setMessage:"), Str(title));   // open panels show no title: the message line says what is asked
        if (directory != null && Directory.Exists(directory)) Send(panel, Sel("setDirectoryURL:"), FileUrl(directory, true));
        if (hidden) Send(panel, Sel("setShowsHiddenFiles:"), 1);
        if (save)
        {
            if (filename != null) Send(panel, Sel("setNameFieldStringValue:"), Str(filename));
        }
        else
        {
            Send(panel, Sel("setCanChooseFiles:"), folders ? 0 : 1);
            Send(panel, Sel("setCanChooseDirectories:"), folders ? 1 : 0);
            Send(panel, Sel("setCanCreateDirectories:"), folders ? 1 : 0);
            Send(panel, Sel("setAllowsMultipleSelection:"), multi ? 1 : 0);
            if (folders) Send(panel, Sel("setPrompt:"), Str("Select"));
        }
        panelFilter = folders || save ? null : pattern;
        Send(panel, Sel("setDelegate:"), handler);
        try
        {
            if (Send(panel, Sel("runModal")) != 1) return [];   // NSModalResponseOK
            if (save) return Text(Send(Send(panel, Sel("URL")), Sel("path"))) is string one ? [one] : [];
            var urls = Send(panel, Sel("URLs"));
            var files = new List<string>();
            for (nint i = 0, n = Send(urls, Sel("count")); i < n; i++)
                if (Text(Send(Send(urls, Sel("objectAtIndex:"), i), Sel("path"))) is string path) files.Add(path);
            return files.ToArray();
        }
        finally
        {
            Send(panel, Sel("setDelegate:"), IntPtr.Zero);
            panelFilter = null;
        }
    }

    // which entries of an open panel can be picked: folders to walk through, and the files the pattern names
    byte PanelEnables(IntPtr self, IntPtr sel, IntPtr panel, IntPtr url)
    {
        try
        {
            if (panelFilter is not string pattern || Text(Send(url, Sel("path"))) is not string path) return 1;
            if (SendBool(url, Sel("hasDirectoryPath")) != 0)
                return (byte)(SendBool(Send(Cls("NSWorkspace"), Sel("sharedWorkspace")), Sel("isFilePackageAtPath:"), Str(path)) != 0 ? 0 : 1);
            return (byte)(Matches(Path.GetFileName(path), pattern) ? 1 : 0);
        }
        catch { return 1; }
    }

    // "*.ext", or a whole file name; letters of either case
    public static bool Matches(string name, string pattern) => pattern.StartsWith("*.")
        ? name.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase) && name.Length > pattern.Length - 1
        : name.Equals(pattern, StringComparison.OrdinalIgnoreCase);

    // ---- the menu bar: what a Mac app is expected to answer (Quit, Hide, copy and paste in the page's fields) ----
    static IntPtr MainMenu(IntPtr app)
    {
        const nuint Command = 1 << 20, Option = 1 << 19, Control = 1 << 18, Shift = 1 << 17;
        static IntPtr Menu(string title) => Send(Send(Cls("NSMenu"), Sel("alloc")), Sel("initWithTitle:"), Str(title));
        static void Item(IntPtr menu, string? title, string action = "", string key = "", nuint modifiers = Command)
        {
            if (title == null) { Send(menu, Sel("addItem:"), Send(Cls("NSMenuItem"), Sel("separatorItem"))); return; }
            var item = Send(menu, Sel("addItemWithTitle:action:keyEquivalent:"), Str(title), Sel(action), Str(key));
            if (key.Length > 0) Send(item, Sel("setKeyEquivalentModifierMask:"), (nint)modifiers);
        }
        static void Add(IntPtr bar, IntPtr menu)
        {
            var item = Send(bar, Sel("addItemWithTitle:action:keyEquivalent:"), Str(""), IntPtr.Zero, Str(""));
            Send(item, Sel("setSubmenu:"), menu);
        }
        var bar = Menu("");
        var own = Menu(App.Title);
        Item(own, "About " + App.Title, "orderFrontStandardAboutPanel:");
        Item(own, null);
        Item(own, "Hide " + App.Title, "hide:", "h");
        Item(own, "Hide Others", "hideOtherApplications:", "h", Command | Option);
        Item(own, "Show All", "unhideAllApplications:");
        Item(own, null);
        Item(own, "Quit " + App.Title, "terminate:", "q");
        Add(bar, own);
        var edit = Menu("Edit");
        Item(edit, "Undo", "undo:", "z");
        Item(edit, "Redo", "redo:", "z", Command | Shift);
        Item(edit, null);
        Item(edit, "Cut", "cut:", "x");
        Item(edit, "Copy", "copy:", "c");
        Item(edit, "Paste", "paste:", "v");
        Item(edit, "Select All", "selectAll:", "a");
        Add(bar, edit);
        var windows = Menu("Window");
        Item(windows, "Minimize", "performMiniaturize:", "m");
        Item(windows, "Zoom", "performZoom:");
        Item(windows, "Close", "performClose:", "w");
        Item(windows, null);
        Item(windows, "Enter Full Screen", "toggleFullScreen:", "f", Command | Control);
        Add(bar, windows);
        Send(app, Sel("setWindowsMenu:"), windows);
        return bar;
    }

    // ---- the Objective-C runtime ----
    [StructLayout(LayoutKind.Sequential)] struct CGRect(double x, double y, double width, double height) { public double X = x, Y = y, Width = width, Height = height; }
    [StructLayout(LayoutKind.Sequential)] struct CGSize(double width, double height) { public double Width = width, Height = height; }

    internal static IntPtr Cls(string name) => objc_getClass(name) is var c && c != IntPtr.Zero ? c
        : throw new InvalidOperationException($"This macOS has no {name}.");
    internal static IntPtr Sel(string name) => name.Length == 0 ? IntPtr.Zero : sel_registerName(name);
    internal static IntPtr New(string cls) => Send(Send(Cls(cls), Sel("alloc")), Sel("init"));
    // an autoreleased NSString
    internal static IntPtr Str(string text) => SendText(Cls("NSString"), Sel("stringWithUTF8String:"), text);
    internal static string? Text(IntPtr nsString) => nsString == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(nsString, Sel("UTF8String")));
    static IntPtr FileUrl(string path, bool directory) => Send(Cls("NSURL"), Sel("fileURLWithPath:isDirectory:"), Str(path), directory ? 1 : 0);

    const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC)] static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC)] static extern IntPtr objc_getProtocol(string name);
    [DllImport(ObjC)] static extern IntPtr objc_allocateClassPair(IntPtr superclass, string name, nint extraBytes);
    [DllImport(ObjC)] static extern void objc_registerClassPair(IntPtr cls);
    [DllImport(ObjC)] static extern byte class_addMethod(IntPtr cls, IntPtr sel, IntPtr imp, string types);
    [DllImport(ObjC)] static extern byte class_addProtocol(IntPtr cls, IntPtr protocol);
    // objc_msgSend is called as the method it reaches: one declaration per shape of arguments. Objects, selectors,
    // integers and BOOLs all travel as one register each, so they share the pointer-sized ones.
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern IntPtr Send(IntPtr self, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern IntPtr Send(IntPtr self, IntPtr sel, IntPtr a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern IntPtr Send(IntPtr self, IntPtr sel, IntPtr a, IntPtr b);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern IntPtr Send(IntPtr self, IntPtr sel, IntPtr a, IntPtr b, IntPtr c);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern byte SendBool(IntPtr self, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] internal static extern byte SendBool(IntPtr self, IntPtr sel, IntPtr a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr SendText(IntPtr self, IntPtr sel, string utf8);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr SendRect(IntPtr self, IntPtr sel, CGRect rect, nint a, nint b, nint c);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr SendRectObject(IntPtr self, IntPtr sel, CGRect rect, IntPtr a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void SendSize(IntPtr self, IntPtr sel, CGSize size);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr SendColor(IntPtr self, IntPtr sel, double r, double g, double b, double a);
}

// What the launcher asks of macOS apart from its window: the graphics card, memory, the processor, whether
// the game runs, and which Wine there is.
static class MacSystem
{
    // ---- the PC checks ----
    static (string name, long memory)? card;
    // Metal's default device: its name, and the memory Metal recommends a program stay within (a discrete card's
    // own memory; on Apple silicon the share of the unified memory the GPU may take). The "driver" is macOS itself.
    public static void Gpu(ref string name, ref string driver, ref long vram)
    {
        driver = "macOS " + Environment.OSVersion.Version.ToString(Environment.OSVersion.Version.Build > 0 ? 3 : 2);
        if (card == null)
        {
            var pool = MacHost.New("NSAutoreleasePool");
            try
            {
                var device = MTLCreateSystemDefaultDevice();
                if (device == IntPtr.Zero) return;
                card = ((MacHost.Text(MacHost.Send(device, MacHost.Sel("name"))) ?? "").Replace("AMD Radeon ", "Radeon ").Trim(),
                        MacHost.Send(device, MacHost.Sel("recommendedMaxWorkingSetSize")));
                MacHost.Send(device, MacHost.Sel("release"));
            }
            finally { MacHost.Send(pool, MacHost.Sel("drain")); }
        }
        (name, vram) = card.Value;
    }

    // installed memory, and what a program could have now: free, speculative, inactive and purgeable pages
    public static void Memory(ref long total, ref long free)
    {
        total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var text = Output("/usr/bin/vm_stat");
        long page = Regex.Match(text, @"page size of (\d+) bytes") is { Success: true } p ? long.Parse(p.Groups[1].Value) : 4096, pages = 0;
        foreach (Match m in Regex.Matches(text, @"^Pages (free|speculative|inactive|purgeable):\s+(\d+)\.", RegexOptions.Multiline))
            pages += long.Parse(m.Groups[2].Value);
        free = pages * page;
    }

    public static bool AppleSilicon => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 || Sysctl("sysctl.proc_translated") == 1;

    // The title is built for AVX2. An Intel Mac has it or not; on Apple silicon the title's code runs through
    // Rosetta, which translates AVX2 from macOS 15. Null when it can run, else what is missing (a few words:
    // the page shows them in its list of checks).
    public static string? CpuNote()
    {
        if (!AppleSilicon) return Sysctl("hw.optional.avx2_0") == 1 ? null : "no AVX2";
        if (!File.Exists("/Library/Apple/usr/libexec/oah/libRosettaRuntime")) return "Rosetta is not installed";
        return Environment.OSVersion.Version.Major >= 15 ? null : "needs macOS 15 or newer";
    }

    // ---- the game's process: victory.exe is Wine's guest, so its own name is not in the process list ----
    // Its command line is: any line of ps that names victory.exe. Not the launcher's own question to it
    // (warm --count, Launch.cs), which takes seconds through Wine and is no game or warm-up running.
    public static bool VictoryRunning()
    {
        try
        {
            return Output("/bin/ps", "-axww", "-o", "command=").Split('\n').Any(line => !line.Contains("warm --count")
                && Regex.IsMatch(line, @"(^|[\\/\s])victory\.exe(\s|$)", RegexOptions.IgnoreCase));
        }
        catch { return false; }
    }

    // ---- the Wine that starts victory.exe when Settings › General › Runner names none ----
    // Those that draw Direct3D 12 with Metal come first (Apple's Game Porting Toolkit and what carries it);
    // WineHQ's own builds draw it through Vulkan and MoltenVK.
    public static string? FindWine()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] known =
        [
            "/Applications/Game Porting Toolkit.app/Contents/Resources/wine/bin/wine64",
            "/usr/local/opt/game-porting-toolkit/bin/wine64",
            Path.Combine(home, "Library/Application Support/com.isaacmarovitz.Whisky/Libraries/Wine/bin/wine64"),
            "/Applications/CrossOver.app/Contents/SharedSupport/CrossOver/bin/wine",
            "/Applications/Wine Staging.app/Contents/Resources/wine/bin/wine",
            "/Applications/Wine Devel.app/Contents/Resources/wine/bin/wine",
            "/Applications/Wine Stable.app/Contents/Resources/wine/bin/wine",
        ];
        return known.FirstOrDefault(File.Exists) ?? Launch.OnPath("wine") ?? Launch.OnPath("wine64");
    }

    // Homebrew's folders (Apple silicon, Intel): an app opened from Finder has neither in its PATH
    public static readonly string[] BrewDirs = ["/opt/homebrew/bin", "/usr/local/bin"];

    static string Output(string file, params string[] args)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return text;
    }

    static int Sysctl(string name)
    {
        try { nint size = sizeof(int); return sysctlbyname(name, out var value, ref size, IntPtr.Zero, 0) == 0 ? value : -1; }
        catch { return -1; }
    }

    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")] static extern IntPtr MTLCreateSystemDefaultDevice();
    [DllImport("/usr/lib/libSystem.B.dylib")] static extern int sysctlbyname(string name, out int value, ref nint size, IntPtr newValue, nint newSize);
}
