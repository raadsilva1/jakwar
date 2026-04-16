namespace Jakwar

open System
open System.IO
open System.Windows.Forms

module Program =
    [<EntryPoint; STAThread>]
    let main argv =
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(false)

        let configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json")
        let config = AppConfigStore.loadOrCreate configPath
        let logger = Logger(config.Paths.LogRoot)
        let resumeStore = ResumeStore(config.Paths.StateRoot)

        let mutable resumeFile = None

        argv
        |> Array.pairwise
        |> Array.iter (fun (currentArg, nextArg) ->
            if currentArg.Equals("--resume-state", StringComparison.OrdinalIgnoreCase) then
                resumeFile <- Some nextArg)

        let form = new MainForm(config, logger, resumeStore, resumeFile)
        Application.Run(form)
        0
