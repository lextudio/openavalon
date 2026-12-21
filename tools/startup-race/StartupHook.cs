using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

// A .NET startup hook that makes a startup race certain: another thread enters the module initializer of the assembly in
// STARTUP_RACE_ASSEMBLY first and stays in it while the main thread starts the application.
internal static class StartupHook
{
    public static void Initialize()
    {
        string name = Environment.GetEnvironmentVariable("STARTUP_RACE_ASSEMBLY") ?? "PresentationFramework";
        var inside = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            Assembly assembly = Assembly.Load(name);
            int self = Environment.CurrentManagedThreadId;
            // The initializer's first use of another assembly raises this event on its own thread.
            AppDomain.CurrentDomain.AssemblyLoad += (_, _) =>
            {
                if (Environment.CurrentManagedThreadId != self || inside.IsSet)
                    return;
                inside.Set(); // First: the lines below can load assemblies too.
                Console.WriteLine($"RACE {name} is initializing");
                Thread.Sleep(1500);
            };
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            Console.WriteLine($"RACE {name} is initialized");
        }) { IsBackground = true };
        thread.Start();
        if (!inside.Wait(TimeSpan.FromSeconds(10)))
            Console.WriteLine("RACE not reached");
    }
}
