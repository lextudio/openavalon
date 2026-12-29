namespace OpenAvalonApp1

open System.Drawing
open System.Windows.Forms

type Form1() as this =
    inherit Form()

    do
        this.SuspendLayout()
        this.AutoScaleMode <- AutoScaleMode.Font
        this.ClientSize <- Size(800, 450)
        this.Text <- "Form1"
        this.ResumeLayout(false)
