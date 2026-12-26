module OpenAvalonApp1.Program

open System
open System.Windows

[<STAThread; EntryPoint>]
let main _ =
    let app = Application()
    app.Run(MainWindowCode())
