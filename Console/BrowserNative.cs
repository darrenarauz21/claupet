namespace Claupet;

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

/// <summary>
/// Lo que el Navegador le pide al motor de macOS y de Linux más allá de lo que da NativeWebView: el zoom de la página (para
/// que un tamaño de pantalla quepa en el panel sin que la página deje de ver su ancho) y un script que corre al empezar
/// cada página (el que lee su consola, BrowserConsoleEvents.CaptureScript). Si algo no está (un macOS viejo, otra
/// biblioteca), devuelve false y el Navegador sigue sin eso.
/// </summary>
static class BrowserNative
{
    /// <summary>WKWebView de macOS, por el runtime de Objective-C, en el hilo principal (el de Avalonia).</summary>
    [SupportedOSPlatform("macos")]
    public static class Mac
    {
        const string Lib = "/usr/lib/libobjc.A.dylib";
        [DllImport(Lib, EntryPoint = "sel_registerName")] static extern IntPtr Selector(string name);
        [DllImport(Lib, EntryPoint = "objc_getClass")] static extern IntPtr Class(string name);
        [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr receiver, IntPtr selector);
        [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr value);
        [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern void SendDouble(IntPtr receiver, IntPtr selector, double value);
        [DllImport(Lib, EntryPoint = "objc_msgSend")]
        [return: MarshalAs(UnmanagedType.I1)]
        static extern bool SendBool(IntPtr receiver, IntPtr selector, IntPtr value);
        [DllImport(Lib, EntryPoint = "objc_msgSend")]
        static extern IntPtr SendScript(IntPtr receiver, IntPtr selector, IntPtr source, nint injectionTime, [MarshalAs(UnmanagedType.I1)] bool mainFrameOnly);

        static bool Responds(IntPtr target, string selector) =>
            target != IntPtr.Zero && SendBool(target, Selector("respondsToSelector:"), Selector(selector));

        /// <summary>Si este macOS tiene el zoom de la página (pageZoom, desde macOS 11).</summary>
        public static bool CanZoom(IntPtr web) => Responds(web, "setPageZoom:");

        /// <summary>El zoom de la página (como Cmd y Cmd −): la página ve su ancho dividido por el zoom.</summary>
        public static bool SetZoom(IntPtr web, double zoom)
        {
            if (!CanZoom(web)) return false;
            SendDouble(web, Selector("setPageZoom:"), zoom);
            return true;
        }

        /// <summary>
        /// Un script que corre al empezar cada página (WKUserScript, al principio del documento y solo en el marco
        /// principal), en las páginas que se abran desde ahora.
        /// </summary>
        public static bool AddStartScript(IntPtr web, string source)
        {
            if (!Responds(web, "configuration")) return false;
            var configuration = Send(web, Selector("configuration"));
            if (!Responds(configuration, "userContentController")) return false;
            var controller = Send(configuration, Selector("userContentController"));
            if (!Responds(controller, "addUserScript:")) return false;
            var utf8 = Marshal.StringToCoTaskMemUTF8(source);
            try
            {
                var text = Send(Send(Class("NSString"), Selector("alloc")), Selector("initWithUTF8String:"), utf8);
                if (text == IntPtr.Zero) return false;
                try
                {
                    var script = SendScript(Send(Class("WKUserScript"), Selector("alloc")), Selector("initWithSource:injectionTime:forMainFrameOnly:"), text, 0, true);
                    if (script == IntPtr.Zero) return false;
                    Send(controller, Selector("addUserScript:"), script);
                    Send(script, Selector("release"));
                    return true;
                }
                finally { Send(text, Selector("release")); }
            }
            finally { Marshal.FreeCoTaskMem(utf8); }
        }
    }

    /// <summary>
    /// WebKitGTK de Linux. Sus funciones van en el hilo de GLib (donde Avalonia corre GTK y la vista), no en el de la
    /// ventana: se mandan ahí con g_idle_add, como hace Avalonia, con la vista retenida hasta que corren.
    /// </summary>
    [SupportedOSPlatform("linux")]
    public static class Gtk
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int SourceFunc(IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint IdleAdd(IntPtr function, IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr ObjectRef(IntPtr target);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void ObjectUnref(IntPtr target);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void SetZoomLevel(IntPtr web, double level);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr GetContentManager(IntPtr web);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr UserScriptNew(IntPtr source, int frames, int time, IntPtr allow, IntPtr block);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void AddScript(IntPtr manager, IntPtr script);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void UserScriptUnref(IntPtr script);

        /// <summary>Lo que corre en el hilo de GLib (se guarda para que el recolector no lo suelte mientras GLib lo usa).</summary>
        static readonly SourceFunc s_run = Run;
        static bool? _loaded;
        static IdleAdd? _idleAdd;
        static ObjectRef? _ref;
        static ObjectUnref? _unref;
        static SetZoomLevel? _setZoom;
        static GetContentManager? _manager;
        static UserScriptNew? _scriptNew;
        static AddScript? _addScript;
        static UserScriptUnref? _scriptUnref;

        /// <summary>Las mismas bibliotecas que carga Avalonia (ya están cargadas: solo se buscan sus funciones).</summary>
        static bool Load()
        {
            if (_loaded is { } done) return done;
            try
            {
                var glib = First("libglib-2.0.so.0", "libglib-2.0.so");
                var gobject = First("libgobject-2.0.so.0", "libgobject-2.0.so");
                var webkit = First("libwebkit2gtk-4.1.so.0", "libwebkit2gtk-4.1.so", "libwebkit2gtk-4.0.so.37", "libwebkit2gtk-4.0.so");
                if (glib == IntPtr.Zero || gobject == IntPtr.Zero || webkit == IntPtr.Zero)
                {
                    _loaded = false;
                    return false;
                }
                _idleAdd = Export<IdleAdd>(glib, "g_idle_add");
                _ref = Export<ObjectRef>(gobject, "g_object_ref");
                _unref = Export<ObjectUnref>(gobject, "g_object_unref");
                _setZoom = Export<SetZoomLevel>(webkit, "webkit_web_view_set_zoom_level");
                _manager = Export<GetContentManager>(webkit, "webkit_web_view_get_user_content_manager");
                _scriptNew = Export<UserScriptNew>(webkit, "webkit_user_script_new");
                _addScript = Export<AddScript>(webkit, "webkit_user_content_manager_add_script");
                _scriptUnref = Export<UserScriptUnref>(webkit, "webkit_user_script_unref");
                _loaded = _idleAdd is not null && _ref is not null && _unref is not null;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or MarshalDirectiveException)
            {
                ErrorLog.Write(ex);
                _loaded = false;
            }
            return _loaded.Value;

            static IntPtr First(params string[] names)
            {
                foreach (var name in names)
                    if (NativeLibrary.TryLoad(name, out var handle)) return handle;
                return IntPtr.Zero;
            }

            static T? Export<T>(IntPtr library, string name) where T : Delegate =>
                NativeLibrary.TryGetExport(library, name, out var address) ? Marshal.GetDelegateForFunctionPointer<T>(address) : null;
        }

        /// <summary>Si se puede cambiar el zoom de la página.</summary>
        public static bool CanZoom => Load() && _setZoom is not null;

        /// <summary>El zoom de la página entera (no solo del texto): la página ve su ancho dividido por el zoom.</summary>
        public static bool SetZoom(IntPtr web, double zoom)
        {
            if (web == IntPtr.Zero || !CanZoom) return false;
            var set = _setZoom!;
            return OnGlib(web, () => set(web, zoom));
        }

        /// <summary>Un script que corre al empezar cada página (al principio del documento, solo en el marco principal).</summary>
        public static bool AddStartScript(IntPtr web, string source)
        {
            if (web == IntPtr.Zero || !Load() || _manager is null || _scriptNew is null || _addScript is null || _scriptUnref is null) return false;
            var (manager, scriptNew, add, unref) = (_manager, _scriptNew, _addScript, _scriptUnref);
            return OnGlib(web, () =>
            {
                var utf8 = Marshal.StringToCoTaskMemUTF8(source);
                try
                {
                    var contents = manager(web);
                    if (contents == IntPtr.Zero) return;
                    // WEBKIT_USER_CONTENT_INJECT_TOP_FRAME (1), WEBKIT_USER_SCRIPT_INJECT_AT_DOCUMENT_START (0).
                    var script = scriptNew(utf8, 1, 0, IntPtr.Zero, IntPtr.Zero);
                    if (script == IntPtr.Zero) return;
                    add(contents, script);
                    unref(script);
                }
                finally { Marshal.FreeCoTaskMem(utf8); }
            });
        }

        /// <summary>Corre action en el hilo de GLib, con la vista retenida (no se destruye antes de que corra).</summary>
        static bool OnGlib(IntPtr web, Action action)
        {
            var (idleAdd, objectRef, objectUnref) = (_idleAdd!, _ref!, _unref!);
            objectRef(web);
            var handle = GCHandle.Alloc((Action)(() =>
            {
                try { action(); }
                finally { objectUnref(web); }
            }));
            if (idleAdd(Marshal.GetFunctionPointerForDelegate(s_run), GCHandle.ToIntPtr(handle)) != 0) return true;
            handle.Free();
            objectUnref(web);
            return false;
        }

        static int Run(IntPtr data)
        {
            var handle = GCHandle.FromIntPtr(data);
            var action = handle.Target as Action;
            handle.Free();
            // Nada sale de aquí hacia GLib: una excepción que cruzara al código nativo cerraría la app.
            try { action?.Invoke(); }
            catch (Exception ex) { ErrorLog.Write(ex); }
            return 0; // G_SOURCE_REMOVE: corre una sola vez
        }
    }
}
