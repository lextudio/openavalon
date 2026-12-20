module FSharpWpfHello.Program

open System
open System.Runtime.InteropServices
open System.Windows

[<STAThread; EntryPoint>]
let main _ =
    let app = Application()
    // MainWindow is generated from MainWindow.xaml; its x:Name fields are members.
    let window = MainWindow()
    window.Info.Text <- sprintf "%s (%O)" RuntimeInformation.OSDescription RuntimeInformation.ProcessArchitecture
    // A smoke run can ask the window to close itself once it has rendered.
    match Environment.GetEnvironmentVariable "FSHARPWPFHELLO_EXIT_AFTER_MS" with
    | null -> ()
    | delay ->
        window.ContentRendered.Add(fun _ ->
            printfn "FSHARPWPFHELLO rendered %gx%g" window.ActualWidth window.ActualHeight
            let timer = Threading.DispatcherTimer(Interval = TimeSpan.FromMilliseconds(float (int delay)))
            timer.Tick.Add(fun _ -> timer.Stop(); window.Close())
            timer.Start())
    app.Run window
