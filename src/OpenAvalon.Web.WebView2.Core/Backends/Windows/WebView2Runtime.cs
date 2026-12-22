using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace OpenAvalon.Web.WebView2.Core.Backends.Windows;

/// <summary>
/// The share of a web view in an environment of the engine. Web views of one thread with the same options have one: only then can
/// one show the new window of another.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WebView2Environment
{
    private sealed class Shared
    {
        internal required Task<nint> Created { get; init; }

        internal int Users;
    }

    private static readonly Dictionary<(int Thread, string? Folder, string? Data, string? Arguments, string? Language), Shared> s_shared = [];

    private readonly (int, string?, string?, string?, string?) _key;
    private bool _released;

    private WebView2Environment((int, string?, string?, string?, string?) key, nint instance)
    {
        _key = key;
        Instance = instance;
    }

    /// <summary>The ICoreWebView2Environment, until <see cref="Release"/>.</summary>
    internal nint Instance { get; }

    internal static async Task<WebView2Environment> AcquireAsync(string? browserExecutableFolder, string? userDataFolder, string? arguments, string? language)
    {
        var key = (Environment.CurrentManagedThreadId, browserExecutableFolder, userDataFolder, arguments, language);
        Shared? shared;
        lock (s_shared)
        {
            if (!s_shared.TryGetValue(key, out shared))
            {
                shared = new Shared { Created = WebView2Runtime.CreateEnvironmentAsync(browserExecutableFolder, userDataFolder, arguments, language) };
                s_shared.Add(key, shared);
            }

            shared.Users++;
        }

        try
        {
            return new WebView2Environment(key, await shared.Created);
        }
        catch
        {
            Leave(key); // the next one tries again
            throw;
        }
    }

    internal void Release()
    {
        if (!_released)
        {
            _released = true;
            Leave(_key);
        }
    }

    private static void Leave((int, string?, string?, string?, string?) key)
    {
        lock (s_shared)
        {
            Shared shared = s_shared[key];
            if (--shared.Users == 0)
            {
                s_shared.Remove(key);
                if (shared.Created.IsCompletedSuccessfully)
                {
                    nint environment = shared.Created.Result;
                    Com.Release(ref environment);
                }
            }
        }
    }
}

/// <summary>
/// Finds the WebView2 runtime of the system (part of Windows 11, installed on most Windows 10) and starts it: what
/// Microsoft's WebView2Loader.dll does, so that no native library is shipped.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe class WebView2Runtime
{
    private const string ClientState = @"SOFTWARE\Microsoft\EdgeUpdate\ClientState\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    private const string Library = "EmbeddedBrowserWebView.dll";
    private const int Installed = 0, FixedVersion = 1;

    /// <summary>The folder of the runtime, and whether it is a fixed version the application brought.</summary>
    /// <exception cref="PlatformNotSupportedException">There is no runtime.</exception>
    internal static string Find(string? browserExecutableFolder, out bool isFixed)
    {
        // The variables are those of Microsoft's loader; they win over what the application asks for, as there.
        string? folder = Environment.GetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER");
        if (string.IsNullOrEmpty(folder))
        {
            folder = browserExecutableFolder;
        }

        isFixed = !string.IsNullOrEmpty(folder);
        if (isFixed)
        {
            folder = Path.GetFullPath(folder!, AppContext.BaseDirectory);
            return File.Exists(GetLibrary(folder)) ? folder : throw new PlatformNotSupportedException("There is no WebView2 runtime in " + folder + ".");
        }

        // One for all users, else one of this user. The updater writes its keys in the 32-bit view.
        foreach (RegistryHive hive in (ReadOnlySpan<RegistryHive>)[RegistryHive.LocalMachine, RegistryHive.CurrentUser])
        {
            using RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry32);
            using RegistryKey? key = root.OpenSubKey(ClientState);
            if (key?.GetValue("EBWebView") is string { Length: > 0 } installed && File.Exists(GetLibrary(installed)))
            {
                return installed;
            }
        }

        throw new PlatformNotSupportedException(
            "The WebView2 runtime is not installed. Windows 11 has it; for Windows 10 it is at https://developer.microsoft.com/microsoft-edge/webview2/.");
    }

    /// <summary>The version of the runtime in a folder.</summary>
    internal static string GetVersion(string folder)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        return Version.TryParse(name, out _)
            ? name
            : System.Diagnostics.FileVersionInfo.GetVersionInfo(GetLibrary(folder)).ProductVersion ?? string.Empty;
    }

    /// <summary>Starts the engine, or joins the one that runs with the same data; the environment comes to the task with a reference.</summary>
    internal static Task<nint> CreateEnvironmentAsync(string? browserExecutableFolder, string? userDataFolder, string? arguments, string? language)
    {
        string folder = Find(browserExecutableFolder, out bool isFixed);
        nint library = NativeLibrary.Load(GetLibrary(folder)); // stays loaded, as with Microsoft's loader
        var create = (delegate* unmanaged[Stdcall]<byte, int, char*, nint, nint, int>)NativeLibrary.GetExport(library, "CreateWebViewEnvironmentWithOptionsInternal");

        string? data = Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
        data = Path.GetFullPath(!string.IsNullOrEmpty(data) ? data : !string.IsNullOrEmpty(userDataFolder) ? userDataFolder : GetDefaultUserDataFolder());

        var created = new TaskCompletionSource<nint>(TaskCreationOptions.RunContinuationsAsynchronously);
        nint handler = ComCallback.Create(Iid.EnvironmentCompleted, (hr, environment) =>
        {
            Complete(created, (int)hr, environment);
            return Com.Ok;
        });
        nint options = ComEnvironmentOptions.Create(arguments, language, GetVersion(folder));
        try
        {
            fixed (char* path = data)
            {
                Com.Check(create(1, isFixed ? FixedVersion : Installed, path, options, handler));
            }
        }
        finally
        {
            Com.Release(ref options);
            Com.Release(ref handler);
        }

        return created.Task;
    }

    /// <summary>Ends a task with the object a handler got, or with its error.</summary>
    internal static void Complete(TaskCompletionSource<nint> source, int hr, nint result)
    {
        if (hr < 0 || result == 0)
        {
            source.TrySetException(Marshal.GetExceptionForHR(hr < 0 ? hr : Com.Fail, -1)!);
            return;
        }

        Com.AddRef(result);
        if (!source.TrySetResult(result))
        {
            Com.Release(ref result);
        }
    }

    private static string GetLibrary(string folder) => Path.Combine(folder, "EBWebView", RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => "x64",
        Architecture.X86 => "x86",
        Architecture.Arm64 => "arm64",
        _ => throw new PlatformNotSupportedException("WebView2 has no runtime for this processor."),
    }, Library);

    // Microsoft's loader takes a folder beside the executable, which cannot be written under Program Files, and is the folder
    // of dotnet for an application that dotnet runs. This one belongs to the user, and to the application by its place.
    private static string GetDefaultUserDataFolder()
    {
        string name = Assembly.GetEntryAssembly()?.GetName().Name ?? Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "Application";
        string place = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToUpperInvariant())), 0, 4);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAvalon", "WebView2", name + "-" + place);
    }
}
