module OpenAvalonApp1.Program

open System
open System.Windows.Forms

[<STAThread; EntryPoint>]
let main _ =
    Application.EnableVisualStyles()
    Application.Run(new Form1())
    0
