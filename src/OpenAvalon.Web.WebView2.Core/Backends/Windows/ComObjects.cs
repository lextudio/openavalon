using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenAvalon.Web.WebView2.Core.Backends.Windows;

/// <summary>
/// The COM interfaces of the WebView2 runtime by the slots of their methods, without COM interop of the runtime of .NET, so
/// that the assembly works trimmed and with NativeAOT. The interfaces are public and frozen: a new version of the runtime adds
/// interfaces and changes none. Only what the backend calls is here.
/// </summary>
internal static class Slot
{
    // ICoreWebView2Environment, ICoreWebView2Environment2
    internal const int EnvironmentCreateController = 3, EnvironmentCreateResponse = 4, Environment2CreateRequest = 8;

    // ICoreWebView2Controller
    internal const int ControllerPutIsVisible = 4, ControllerPutBounds = 6, ControllerGetZoomFactor = 7, ControllerPutZoomFactor = 8,
        ControllerAddZoomFactorChanged = 9, ControllerMoveFocus = 12,
        ControllerAddMoveFocusRequested = 13, ControllerAddGotFocus = 15, ControllerAddLostFocus = 17,
        ControllerNotifyParentMoved = 23, ControllerClose = 24, ControllerGetWebView = 25;

    // ICoreWebView2, ICoreWebView2_2, ICoreWebView2_4
    internal const int GetSettings = 3, GetSource = 4, Navigate = 5, NavigateToString = 6, AddNavigationStarting = 7,
        AddContentLoading = 9, AddSourceChanged = 11, AddHistoryChanged = 13, AddNavigationCompleted = 15, AddScriptDialogOpening = 21,
        AddDocumentCreatedScript = 27, RemoveDocumentCreatedScript = 28, ExecuteScript = 29, Reload = 31, PostWebMessageAsJson = 32,
        AddWebMessageReceived = 34, GetCanGoBack = 38, GetCanGoForward = 39, GoBack = 40, GoForward = 41, Stop = 43,
        AddNewWindowRequested = 44, AddDocumentTitleChanged = 46, GetDocumentTitle = 48, NavigateWithRequest = 63,
        AddPermissionRequested = 23, AddProcessFailed = 25, AddHostObject = 49, RemoveHostObject = 50, AddWebResourceRequested = 55,
        AddWebResourceRequestedFilter = 57, RemoveWebResourceRequestedFilter = 58, AddWindowCloseRequested = 59, GetCookieManager = 66,
        AddDownloadStarting = 75;

    // ICoreWebView2Settings, ICoreWebView2Settings2
    internal const int PutIsScriptEnabled = 4, PutIsWebMessageEnabled = 6, PutAreDefaultScriptDialogsEnabled = 8, PutAreDevToolsEnabled = 12,
        PutAreDefaultContextMenusEnabled = 14, PutAreHostObjectsAllowed = 16, PutIsZoomControlEnabled = 18, GetUserAgent = 21, PutUserAgent = 22;

    // The data of the events
    internal const int StartingGetUri = 3, StartingGetIsUserInitiated = 4, StartingGetIsRedirected = 5, StartingPutCancel = 8, StartingGetId = 9;
    internal const int CompletedGetIsSuccess = 3, CompletedGetError = 4, CompletedGetId = 5, Completed2GetHttpStatus = 6;
    internal const int SourceChangedGetIsNewDocument = 3;
    internal const int LoadingGetIsErrorPage = 3, LoadingGetId = 4;
    internal const int MessageGetSource = 3, MessageGetJson = 4;
    internal const int DialogGetUri = 3, DialogGetKind = 4, DialogGetMessage = 5, DialogAccept = 6, DialogGetDefaultText = 7, DialogPutResultText = 9;
    internal const int NewWindowGetUri = 3, NewWindowPutNewWindow = 4, NewWindowPutHandled = 6, NewWindowGetIsUserInitiated = 8,
        NewWindowGetDeferral = 9, NewWindowGetFeatures = 10;
    internal const int PermissionGetUri = 3, PermissionGetKind = 4, PermissionGetIsUserInitiated = 5, PermissionPutState = 7,
        PermissionGetDeferral = 8, Permission2PutHandled = 10, Permission3PutSavesInProfile = 12;
    internal const int DownloadGetOperation = 3, DownloadPutCancel = 5, DownloadGetPath = 6, DownloadPutPath = 7, DownloadPutHandled = 9,
        DownloadGetDeferral = 10;
    internal const int ResourceGetRequest = 3, ResourcePutResponse = 5, ResourceGetDeferral = 6, ResourceGetContext = 7;
    internal const int DeferralComplete = 3, ProcessFailedGetKind = 3;

    // ICoreWebView2WebResourceRequest, ICoreWebView2HttpRequestHeaders, ICoreWebView2HttpHeadersCollectionIterator
    internal const int RequestGetUri = 3, RequestPutUri = 4, RequestGetMethod = 5, RequestPutMethod = 6, RequestGetContent = 7,
        RequestPutContent = 8, RequestGetHeaders = 9;
    internal const int RequestHeadersSet = 6, RequestHeadersRemove = 7, RequestHeadersGetIterator = 8;
    internal const int HeadersGetCurrent = 3, HeadersHasCurrent = 4, HeadersMoveNext = 5;

    // ICoreWebView2CookieManager, ICoreWebView2Cookie
    internal const int CookiesCreate = 3, CookiesGet = 5, CookiesSet = 6, CookiesDelete = 8, CookiesDeleteInPath = 9, CookiesDeleteAll = 10;
    internal const int CookieGetName = 3, CookieGetValue = 4, CookieGetDomain = 6, CookieGetPath = 7, CookieGetExpires = 8, CookiePutExpires = 9,
        CookieGetIsHttpOnly = 10, CookiePutIsHttpOnly = 11, CookieGetSameSite = 12, CookiePutSameSite = 13, CookieGetIsSecure = 14,
        CookiePutIsSecure = 15;
    internal const int MoveFocusGetReason = 3, MoveFocusPutHandled = 5;
}

/// <summary>Interface ids.</summary>
internal static class Iid
{
    internal static readonly Guid Unknown = new("00000000-0000-0000-c000-000000000046");
    internal static readonly Guid EnvironmentOptions = new("2fde08a8-1e9a-4766-8c05-95a9ceb9d1c5");
    internal static readonly Guid Environment2 = new("41f3632b-5ef4-404f-ad82-2d606c5a9a21");
    internal static readonly Guid WebView2 = new("9e8f0cf8-e670-4b5e-b2bc-73e061e3184c"); // ICoreWebView2_2
    internal static readonly Guid WebView4 = new("20d02d59-6df2-42dc-bd06-f98a694b1302"); // ICoreWebView2_4
    internal static readonly Guid Settings2 = new("ee9a0f68-f46c-4e32-ac23-ef8cac224d2a");
    internal static readonly Guid NavigationCompletedArgs2 = new("fdf8b738-ee1e-4db2-a329-8d7d7b74d792");
    internal static readonly Guid PermissionRequestedArgs3 = new("e61670bc-3dce-4177-86d2-c629ae3cb6ac");

    internal static readonly Guid EnvironmentCompleted = new("4e8a3389-c9d8-4bd2-b6b5-124fee6cc14d");
    internal static readonly Guid ControllerCompleted = new("6c4819f3-c9b7-4260-8127-c9f5bde7f68c");
    internal static readonly Guid ExecuteScriptCompleted = new("49511172-cc67-4bca-9923-137112f4c4cc");
    internal static readonly Guid AddScriptCompleted = new("b99369f3-9b11-47b5-bc6f-8e7895fcea17");
    internal static readonly Guid NavigationStarting = new("9adbe429-f36d-432b-9ddc-f8881fbd76e3");
    internal static readonly Guid NavigationCompleted = new("d33a35bf-1c49-4f98-93ab-006e0533fe1c");
    internal static readonly Guid SourceChanged = new("3c067f9f-5388-4772-8b48-79f7ef1ab37c");
    internal static readonly Guid ContentLoading = new("364471e7-f2be-4910-bdba-d72077d51c4b");
    internal static readonly Guid HistoryChanged = new("c79a420c-efd9-4058-9295-3e8b4bcab645");
    internal static readonly Guid DocumentTitleChanged = new("f5f2b923-953e-4042-9f95-f3a118e1afd4");
    internal static readonly Guid WebMessageReceived = new("57213f19-00e6-49fa-8e07-898ea01ecbd2");
    internal static readonly Guid ScriptDialogOpening = new("ef381bf9-afa8-4e37-91c4-8ac48524bdfb");
    internal static readonly Guid NewWindowRequested = new("d4c185fe-c81c-4989-97af-2d3fa7ab5651");
    internal static readonly Guid PermissionRequested = new("15e1c6a3-c72a-4df3-91d7-d097fbec6bfd");
    internal static readonly Guid ProcessFailed = new("79e0aea4-990b-42d9-aa1d-0fcc2e5bc7f1");
    internal static readonly Guid WindowCloseRequested = new("5c19e9e0-092f-486b-affa-ca8231913039");
    internal static readonly Guid WebResourceRequested = new("ab00b74c-15f1-4646-80e8-e76341d25d71");
    internal static readonly Guid DownloadStarting = new("efedc989-c396-41ca-83f7-07f845a55724");
    internal static readonly Guid BytesReceivedChanged = new("828e8ab6-d94c-4264-9cef-5217170d6251");
    internal static readonly Guid EstimatedEndTimeChanged = new("28f0d425-93fe-4e63-9f8d-2aeec6d3ba1e");
    internal static readonly Guid StateChanged = new("81336594-7ede-4ba9-bf71-acf0a95b58dd");
    internal static readonly Guid GetCookiesCompleted = new("5a4f5069-5c15-47c3-8646-f4de1c116670");
    internal static readonly Guid ZoomFactorChanged = new("b52d71d6-c4df-4543-a90c-64a3e60f38cb");
    internal static readonly Guid FocusChanged = new("05ea24bd-6452-4926-9014-4b82b498135d");
    internal static readonly Guid MoveFocusRequested = new("69035451-6dc7-4cb8-9bce-b2bd70ad289f");
}

/// <summary>Calls of COM methods by their slot.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe class Com
{
    internal const int Ok = 0, NoInterface = unchecked((int)0x80004002), Pointer = unchecked((int)0x80004003), Fail = unchecked((int)0x80004005),
        NotImplemented = unchecked((int)0x80004001);

    internal static void* Method(nint instance, int slot) => (*(void***)instance)[slot];

    internal static void AddRef(nint instance) => ((delegate* unmanaged[Stdcall]<nint, uint>)Method(instance, 1))(instance);

    internal static void Release(ref nint instance)
    {
        nint released = instance;
        instance = 0;
        if (released != 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, uint>)Method(released, 2))(released);
        }
    }

    /// <summary>Another interface of the object, to release; 0 where it has none (an older runtime).</summary>
    internal static nint Query(nint instance, in Guid iid)
    {
        nint result = 0;
        fixed (Guid* id = &iid)
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Method(instance, 0))(instance, id, &result);
            return hr < 0 ? 0 : result;
        }
    }

    internal static void Check(int hr)
    {
        if (hr < 0)
        {
            Marshal.ThrowExceptionForHR(hr, -1); // -1: not the COM error of an earlier call on this thread
        }
    }

    /// <summary>
    /// The same for what a host does whenever its layout or its focus changes: when the process of the engine has ended, that is no
    /// error of the host, which would end with it.
    /// </summary>
    internal static void CheckPlacement(int hr)
    {
        const int InvalidState = unchecked((int)0x8007139F);
        if (hr != InvalidState)
        {
            Check(hr);
        }
    }

    internal static void Call(nint instance, int slot) => Check(((delegate* unmanaged[Stdcall]<nint, int>)Method(instance, slot))(instance));

    internal static int TryCall(nint instance, int slot) => ((delegate* unmanaged[Stdcall]<nint, int>)Method(instance, slot))(instance);

    internal static void Put(nint instance, int slot, int value) =>
        Check(((delegate* unmanaged[Stdcall]<nint, int, int>)Method(instance, slot))(instance, value));

    internal static void Put(nint instance, int slot, bool value) => Put(instance, slot, value ? 1 : 0);

    internal static void Put(nint instance, int slot, string value)
    {
        fixed (char* text = value)
        {
            Check(((delegate* unmanaged[Stdcall]<nint, char*, int>)Method(instance, slot))(instance, text));
        }
    }

    internal static int GetInt(nint instance, int slot)
    {
        int value = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Method(instance, slot))(instance, &value));
        return value;
    }

    internal static bool GetBool(nint instance, int slot) => GetInt(instance, slot) != 0;

    internal static ulong GetULong(nint instance, int slot)
    {
        ulong value = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, ulong*, int>)Method(instance, slot))(instance, &value));
        return value;
    }

    internal static double GetDouble(nint instance, int slot)
    {
        double value = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, double*, int>)Method(instance, slot))(instance, &value));
        return value;
    }

    internal static void PutObject(nint instance, int slot, nint value) =>
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(instance, slot))(instance, value));

    internal static nint GetObject(nint instance, int slot)
    {
        nint value = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(instance, slot))(instance, &value));
        return value;
    }

    internal static string GetString(nint instance, int slot)
    {
        return TakeString(GetObject(instance, slot));
    }

    /// <summary>A text the engine gave away.</summary>
    internal static string TakeString(nint text)
    {
        string value = Marshal.PtrToStringUni(text) ?? string.Empty;
        Marshal.FreeCoTaskMem(text);
        return value;
    }

    /// <summary>Registers for an event. The registration ends with the object: nothing is taken back one by one.</summary>
    internal static void AddHandler(nint instance, int slot, in Guid iid, Func<nint, nint, int> invoke)
    {
        long token;
        nint handler = ComCallback.Create(iid, invoke);
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)Method(instance, slot))(instance, handler, &token));
        }
        finally
        {
            Release(ref handler);
        }
    }

    /// <summary>A call with a text whose result comes to a handler.</summary>
    internal static void CallWithHandler(nint instance, int slot, string text, in Guid iid, Func<nint, nint, int> completed)
    {
        nint handler = ComCallback.Create(iid, completed);
        try
        {
            fixed (char* chars = text)
            {
                Check(((delegate* unmanaged[Stdcall]<nint, char*, nint, int>)Method(instance, slot))(instance, chars, handler));
            }
        }
        finally
        {
            Release(ref handler);
        }
    }
}

/// <summary>
/// A handler the WebView2 runtime calls. Each has an interface of its own, and all have the one method <c>Invoke</c> with two
/// arguments of at most the size of a pointer and an HRESULT, so one implementation answers for each of them.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe class ComCallback
{
    private struct Instance
    {
        internal void** Methods;
        internal int References;
        internal nint Target; // GCHandle of the delegate
        internal Guid Iid;
    }

    private static readonly void** s_methods = CreateMethods();

    private static void** CreateMethods()
    {
        void** methods = (void**)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(ComCallback), 4 * sizeof(void*));
        methods[0] = (delegate* unmanaged[Stdcall]<Instance*, Guid*, nint*, int>)&QueryInterface;
        methods[1] = (delegate* unmanaged[Stdcall]<Instance*, uint>)&AddRef;
        methods[2] = (delegate* unmanaged[Stdcall]<Instance*, uint>)&Release;
        methods[3] = (delegate* unmanaged[Stdcall]<Instance*, nint, nint, int>)&Invoke;
        return methods;
    }

    /// <summary>The handler with one reference, which the caller releases.</summary>
    internal static nint Create(in Guid iid, Func<nint, nint, int> invoke)
    {
        Instance* instance = (Instance*)NativeMemory.Alloc((nuint)sizeof(Instance));
        *instance = new Instance { Methods = s_methods, References = 1, Iid = iid, Target = GCHandle.ToIntPtr(GCHandle.Alloc(invoke)) };
        return (nint)instance;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(Instance* self, Guid* iid, nint* result)
    {
        if (result == null)
        {
            return Com.Pointer;
        }

        if (*iid == Iid.Unknown || *iid == self->Iid)
        {
            Interlocked.Increment(ref self->References);
            *result = (nint)self;
            return Com.Ok;
        }

        *result = 0;
        return Com.NoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Instance* self) => (uint)Interlocked.Increment(ref self->References);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(Instance* self)
    {
        int references = Interlocked.Decrement(ref self->References);
        if (references == 0)
        {
            GCHandle.FromIntPtr(self->Target).Free();
            NativeMemory.Free(self);
        }

        return (uint)references;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Invoke(Instance* self, nint first, nint second)
    {
        try
        {
            return ((Func<nint, nint, int>)GCHandle.FromIntPtr(self->Target).Target!)(first, second);
        }
        catch (Exception e)
        {
            Rethrow(e);
            return Com.Fail;
        }
    }

    /// <summary>
    /// An exception cannot pass through the engine. It goes on where the host sees those of its own event handlers: in its
    /// message loop.
    /// </summary>
    private static void Rethrow(Exception e)
    {
        var captured = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
        if (SynchronizationContext.Current is { } context)
        {
            context.Post(static state => ((System.Runtime.ExceptionServices.ExceptionDispatchInfo)state!).Throw(), captured);
        }
        else
        {
            ThreadPool.UnsafeQueueUserWorkItem(static state => ((System.Runtime.ExceptionServices.ExceptionDispatchInfo)state!).Throw(), captured);
        }
    }
}

/// <summary>ICoreWebView2EnvironmentOptions: what the engine is started with.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe class ComEnvironmentOptions
{
    private struct Instance
    {
        internal void** Methods;
        internal int References;
        internal nint Arguments, Language, TargetVersion; // task memory
    }

    private static readonly void** s_methods = CreateMethods();

    private static void** CreateMethods()
    {
        void** methods = (void**)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(ComEnvironmentOptions), 11 * sizeof(void*));
        methods[0] = (delegate* unmanaged[Stdcall]<Instance*, Guid*, nint*, int>)&QueryInterface;
        methods[1] = (delegate* unmanaged[Stdcall]<Instance*, uint>)&AddRef;
        methods[2] = (delegate* unmanaged[Stdcall]<Instance*, uint>)&Release;
        methods[3] = (delegate* unmanaged[Stdcall]<Instance*, nint*, int>)&GetArguments;
        methods[4] = (delegate* unmanaged[Stdcall]<Instance*, nint, int>)&Put;
        methods[5] = (delegate* unmanaged[Stdcall]<Instance*, nint*, int>)&GetLanguage;
        methods[6] = (delegate* unmanaged[Stdcall]<Instance*, nint, int>)&Put;
        methods[7] = (delegate* unmanaged[Stdcall]<Instance*, nint*, int>)&GetTargetVersion;
        methods[8] = (delegate* unmanaged[Stdcall]<Instance*, nint, int>)&Put;
        methods[9] = (delegate* unmanaged[Stdcall]<Instance*, nint*, int>)&GetSingleSignOn;
        methods[10] = (delegate* unmanaged[Stdcall]<Instance*, int, int>)&PutFlag;
        return methods;
    }

    /// <summary>The options with one reference, which the caller releases.</summary>
    internal static nint Create(string? arguments, string? language, string targetVersion)
    {
        Instance* instance = (Instance*)NativeMemory.Alloc((nuint)sizeof(Instance));
        *instance = new Instance
        {
            Methods = s_methods,
            References = 1,
            Arguments = Marshal.StringToCoTaskMemUni(arguments),
            Language = Marshal.StringToCoTaskMemUni(language),
            TargetVersion = Marshal.StringToCoTaskMemUni(targetVersion),
        };
        return (nint)instance;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(Instance* self, Guid* iid, nint* result)
    {
        if (result == null)
        {
            return Com.Pointer;
        }

        if (*iid == Iid.Unknown || *iid == Iid.EnvironmentOptions)
        {
            Interlocked.Increment(ref self->References);
            *result = (nint)self;
            return Com.Ok;
        }

        *result = 0;
        return Com.NoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Instance* self) => (uint)Interlocked.Increment(ref self->References);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(Instance* self)
    {
        int references = Interlocked.Decrement(ref self->References);
        if (references == 0)
        {
            Marshal.FreeCoTaskMem(self->Arguments);
            Marshal.FreeCoTaskMem(self->Language);
            Marshal.FreeCoTaskMem(self->TargetVersion);
            NativeMemory.Free(self);
        }

        return (uint)references;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetArguments(Instance* self, nint* value) => Copy(self->Arguments, value);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetLanguage(Instance* self, nint* value) => Copy(self->Language, value);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetTargetVersion(Instance* self, nint* value) => Copy(self->TargetVersion, value);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetSingleSignOn(Instance* self, nint* value)
    {
        if (value == null)
        {
            return Com.Pointer;
        }

        *(int*)value = 0;
        return Com.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Put(Instance* self, nint value) => Com.NotImplemented; // the engine reads only

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int PutFlag(Instance* self, int value) => Com.NotImplemented;

    // The caller frees what it gets.
    private static int Copy(nint text, nint* value)
    {
        if (value == null)
        {
            return Com.Pointer;
        }

        *value = text == 0 ? 0 : Marshal.StringToCoTaskMemUni(Marshal.PtrToStringUni(text));
        return Com.Ok;
    }
}
