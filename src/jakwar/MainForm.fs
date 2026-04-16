namespace Jakwar

open System
open System.Drawing
open System.IO
open System.Threading
open System.Threading.Tasks
open System.Windows.Forms

type MainForm(config: AppConfig, logger: Logger, resumeStore: ResumeStore, startupResumeFile: string option) as this =
    inherit Form()

    let mutable currentCts: CancellationTokenSource option = None

    let titleLabel = new Label()
    let subtitleLabel = new Label()
    let environmentLabel = new Label()
    let actionStatusLabel = new Label()
    let progressBar = new ProgressBar()
    let scanButton = new Button()
    let applyButton = new Button()
    let logsButton = new Button()
    let configButton = new Button()
    let stepsView = new ListView()
    let summaryBox = new RichTextBox()
    let diagnosticsBox = new RichTextBox()
    let devicesGrid = new DataGridView()
    let tabs = new TabControl()

    let invokeUi (action: unit -> unit) =
        if this.InvokeRequired then
            this.BeginInvoke(new MethodInvoker(action)) |> ignore
        else
            action ()

    let appendSummary (text: string) =
        invokeUi (fun () ->
            if summaryBox.TextLength > 0 then
                summaryBox.AppendText(Environment.NewLine + Environment.NewLine)

            summaryBox.AppendText(text)
            summaryBox.SelectionStart <- summaryBox.TextLength
            summaryBox.ScrollToCaret())

    let appendDiagnostics (text: string) =
        invokeUi (fun () ->
            if diagnosticsBox.TextLength > 0 then
                diagnosticsBox.AppendText(Environment.NewLine + Environment.NewLine)

            diagnosticsBox.AppendText(text)
            diagnosticsBox.SelectionStart <- diagnosticsBox.TextLength
            diagnosticsBox.ScrollToCaret())

    let setBusy (busy: bool) =
        invokeUi (fun () ->
            progressBar.Style <- if busy then ProgressBarStyle.Marquee else ProgressBarStyle.Blocks
            scanButton.Enabled <- not busy
            applyButton.Enabled <- not busy)

    let stepItems =
        [ WellKnown.StepOverview, "Environment overview"
          WellKnown.StepReadiness, "System readiness"
          WellKnown.StepFeatures, "Desktop and multimedia features"
          WellKnown.StepServices, "Service alignment"
          WellKnown.StepHardware, "Hardware mapping"
          WellKnown.StepDrivers, "Driver installation"
          WellKnown.StepSummary, "Final summary" ]
        |> dict

    let mutable listViewItems = Map.empty<string, ListViewItem>

    let initializeStepList () =
        stepsView.Clear()
        stepsView.View <- View.Details
        stepsView.FullRowSelect <- true
        stepsView.GridLines <- true
        stepsView.Columns.Add("Step", 190) |> ignore
        stepsView.Columns.Add("State", 90) |> ignore
        stepsView.Columns.Add("Details", 420) |> ignore

        let items =
            stepItems
            |> Seq.map (fun kvp ->
                let item = new ListViewItem(kvp.Value)
                item.Name <- kvp.Key
                item.SubItems.Add("Pending") |> ignore
                item.SubItems.Add("") |> ignore
                stepsView.Items.Add(item) |> ignore
                kvp.Key, item)
            |> Map.ofSeq

        listViewItems <- items

    let updateStep (stepId: string) (state: string) (details: string) =
        invokeUi (fun () ->
            match Map.tryFind stepId listViewItems with
            | Some item ->
                item.SubItems.[1].Text <- state
                item.SubItems.[2].Text <- details
            | None -> ())

    let populateEnvironment (environment: EnvironmentInfo) =
        invokeUi (fun () ->
            let rebootText =
                if environment.PendingReboot then
                    $"Pending restart: yes ({String.Join(", ", environment.PendingRebootReasons)})"
                else
                    "Pending restart: no"

            environmentLabel.Text <-
                $"{environment.ProductName} | Edition: {environment.EditionId} | Install type: {environment.InstallationType} | Build: {environment.BuildNumber} | Elevated: {environment.IsElevated} | Internet: {environment.HasInternet} | Free space: {environment.SystemDriveFreeGb} GB | {rebootText}")

    let populateDevices (devices: HardwareDevice array) =
        invokeUi (fun () ->
            devicesGrid.Rows.Clear()

            for device in devices do
                devicesGrid.Rows.Add(
                    device.Name,
                    device.PnpClass,
                    device.Manufacturer,
                    if device.ConfigManagerErrorCode = 0 then device.Status else $"Code {device.ConfigManagerErrorCode}",
                    device.DriverProviderName,
                    device.DriverInfName,
                    (if device.NeedsDriver then "Needs driver" elif device.IsProblem then "Problem" elif device.HasGenericDriverHint then "Generic Microsoft driver" else "Healthy")
                )
                |> ignore)

    let callbacks =
        { OnUserStatus =
            fun text ->
                invokeUi (fun () -> actionStatusLabel.Text <- text)
                appendSummary text
          OnDiagnostic =
            fun text ->
                appendDiagnostics text
          OnStepState =
            fun step state detail ->
                updateStep step state detail
                appendDiagnostics($"[{step}] {state}: {detail}")
          OnEnvironment = populateEnvironment
          OnDevices = populateDevices
          OnFinished =
            fun text ->
                appendSummary(text)
                invokeUi (fun () -> actionStatusLabel.Text <- text) }

    let context =
        { Config = config
          Logger = logger
          ResumeStore = resumeStore
          Callbacks = callbacks }

    let runWorkflowAsync (workflowName: string) =
        task {
            match currentCts with
            | Some cts -> cts.Cancel()
            | None -> ()

            let cts = new CancellationTokenSource()
            currentCts <- Some cts
            setBusy true
            appendDiagnostics($"Starting workflow: {workflowName}")
            appendDiagnostics($"Log file: {logger.CurrentLogFile}")

            try
                let! outcome =
                    if workflowName = WellKnown.WorkflowScan then
                        task {
                            let! result = Workflow.scanAsync context cts.Token
                            match result with
                            | Success(environment, devices) ->
                                let summary =
                                    if devices |> Array.exists (fun d -> d.IsProblem || d.NeedsDriver) then
                                        "Scan finished. Some devices still need attention before the server feels complete."
                                    else
                                        "Scan finished. No hardware problems were detected in the current inventory."
                                callbacks.OnFinished(summary)
                                return Completed summary
                            | Failure(message, _) ->
                                return Blocked message
                        }
                    else
                        Workflow.runRecommendedAsync context startupResumeFile cts.Token

                match outcome with
                | Completed summary ->
                    appendSummary(summary)
                | Blocked reason ->
                    appendSummary("jakwar stopped: " + reason)
                    MessageBox.Show(this, reason, "jakwar", MessageBoxButtons.OK, MessageBoxIcon.Warning) |> ignore
                | RelaunchRequested _ ->
                    appendSummary("jakwar requested administrative relaunch. This window will now close.")
                    this.BeginInvoke(new MethodInvoker(fun () -> this.Close())) |> ignore
            with ex ->
                let detail = $"Unhandled workflow error: {ex.Message}"
                appendDiagnostics(detail)
                MessageBox.Show(this, detail, "jakwar", MessageBoxButtons.OK, MessageBoxIcon.Error) |> ignore
            finally
                setBusy false
        }

    let startTask (workflowName: string) =
        runWorkflowAsync workflowName |> ignore

    let buildUi () =
        this.Text <- "jakwar"
        this.Width <- 1420
        this.Height <- 900
        this.StartPosition <- FormStartPosition.CenterScreen
        this.MinimumSize <- Size(1200, 760)
        this.BackColor <- Color.FromArgb(245, 247, 250)

        titleLabel.Text <- "jakwar"
        titleLabel.Font <- Font("Segoe UI", 22.0f, FontStyle.Bold)
        titleLabel.AutoSize <- true
        titleLabel.Margin <- Padding(0, 0, 0, 4)

        subtitleLabel.Text <- "Desktop-oriented Windows Server preparation, hardware mapping, and conservative driver remediation."
        subtitleLabel.Font <- Font("Segoe UI", 10.5f, FontStyle.Regular)
        subtitleLabel.AutoSize <- true
        subtitleLabel.ForeColor <- Color.FromArgb(80, 80, 80)

        environmentLabel.Text <- "Environment details appear here after the first scan."
        environmentLabel.AutoSize <- true
        environmentLabel.MaximumSize <- Size(1000, 0)
        environmentLabel.Font <- Font("Segoe UI", 9.25f, FontStyle.Regular)

        actionStatusLabel.Text <- "Ready."
        actionStatusLabel.AutoSize <- true
        actionStatusLabel.Font <- Font("Segoe UI", 9.5f, FontStyle.Bold)

        progressBar.Dock <- DockStyle.Top
        progressBar.Height <- 8
        progressBar.Style <- ProgressBarStyle.Blocks

        scanButton.Text <- "Scan server"
        scanButton.Width <- 130
        scanButton.Height <- 38
        scanButton.BackColor <- Color.White
        scanButton.FlatStyle <- FlatStyle.Flat
        scanButton.Click.Add(fun _ -> startTask WellKnown.WorkflowScan)

        applyButton.Text <- "Apply recommended plan"
        applyButton.Width <- 190
        applyButton.Height <- 38
        applyButton.BackColor <- Color.FromArgb(49, 104, 199)
        applyButton.ForeColor <- Color.White
        applyButton.FlatStyle <- FlatStyle.Flat
        applyButton.Click.Add(fun _ -> startTask WellKnown.WorkflowRunRecommended)

        logsButton.Text <- "Open logs folder"
        logsButton.Width <- 140
        logsButton.Height <- 38
        logsButton.FlatStyle <- FlatStyle.Flat
        logsButton.Click.Add(fun _ ->
            let psi = System.Diagnostics.ProcessStartInfo()
            psi.FileName <- logger.LogRoot
            psi.UseShellExecute <- true
            System.Diagnostics.Process.Start(psi) |> ignore)

        configButton.Text <- "Open config"
        configButton.Width <- 120
        configButton.Height <- 38
        configButton.FlatStyle <- FlatStyle.Flat
        configButton.Click.Add(fun _ ->
            let configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json")
            let psi = System.Diagnostics.ProcessStartInfo()
            psi.FileName <- configPath
            psi.UseShellExecute <- true
            System.Diagnostics.Process.Start(psi) |> ignore)

        stepsView.Dock <- DockStyle.Fill
        stepsView.Font <- Font("Segoe UI", 9.5f, FontStyle.Regular)
        initializeStepList ()

        summaryBox.ReadOnly <- true
        summaryBox.Dock <- DockStyle.Fill
        summaryBox.BackColor <- Color.White
        summaryBox.BorderStyle <- BorderStyle.None
        summaryBox.Font <- Font("Segoe UI", 10.0f, FontStyle.Regular)

        diagnosticsBox.ReadOnly <- true
        diagnosticsBox.Dock <- DockStyle.Fill
        diagnosticsBox.BackColor <- Color.White
        diagnosticsBox.BorderStyle <- BorderStyle.None
        diagnosticsBox.Font <- Font("Consolas", 9.0f, FontStyle.Regular)

        devicesGrid.Dock <- DockStyle.Fill
        devicesGrid.BackgroundColor <- Color.White
        devicesGrid.BorderStyle <- BorderStyle.None
        devicesGrid.ReadOnly <- true
        devicesGrid.AllowUserToAddRows <- false
        devicesGrid.AllowUserToDeleteRows <- false
        devicesGrid.RowHeadersVisible <- false
        devicesGrid.AutoSizeColumnsMode <- DataGridViewAutoSizeColumnsMode.Fill
        devicesGrid.Columns.Add("Name", "Device") |> ignore
        devicesGrid.Columns.Add("Class", "Class") |> ignore
        devicesGrid.Columns.Add("Manufacturer", "Manufacturer") |> ignore
        devicesGrid.Columns.Add("State", "State") |> ignore
        devicesGrid.Columns.Add("Provider", "Driver provider") |> ignore
        devicesGrid.Columns.Add("Inf", "INF") |> ignore
        devicesGrid.Columns.Add("Health", "Assessment") |> ignore

        let summaryTab = new TabPage("Summary")
        summaryTab.BackColor <- Color.White
        summaryTab.Controls.Add(summaryBox)

        let diagnosticsTab = new TabPage("Diagnostics")
        diagnosticsTab.BackColor <- Color.White
        diagnosticsTab.Controls.Add(diagnosticsBox)

        let devicesTab = new TabPage("Hardware")
        devicesTab.BackColor <- Color.White
        devicesTab.Controls.Add(devicesGrid)

        tabs.Dock <- DockStyle.Fill
        tabs.TabPages.Add(summaryTab)
        tabs.TabPages.Add(diagnosticsTab)
        tabs.TabPages.Add(devicesTab)

        let leftPanel = new Panel()
        leftPanel.Dock <- DockStyle.Fill
        leftPanel.BackColor <- Color.White
        leftPanel.Padding <- Padding(12)

        let rightPanel = new Panel()
        rightPanel.Dock <- DockStyle.Fill
        rightPanel.BackColor <- Color.White
        rightPanel.Padding <- Padding(16)
        let split = new SplitContainer()

        split.Dock <- DockStyle.Fill
        split.FixedPanel <- FixedPanel.Panel1
        split.SplitterDistance <- 370
        split.Panel1MinSize <- 300
        split.Panel1.BackColor <- Color.White
        split.Panel2.BackColor <- Color.White

        let leftTitle = new Label()
        leftTitle.Text <- "Guided workflow"
        leftTitle.AutoSize <- true
        leftTitle.Font <- Font("Segoe UI", 12.0f, FontStyle.Bold)
        leftTitle.Location <- Point(12, 12)

        stepsView.Location <- Point(12, 46)
        stepsView.Size <- Size(344, 760)

        leftPanel.Controls.Add(leftTitle)
        leftPanel.Controls.Add(stepsView)

        let headerPanel = new FlowLayoutPanel()
        headerPanel.Dock <- DockStyle.Top
        headerPanel.AutoSize <- true
        headerPanel.FlowDirection <- FlowDirection.TopDown
        headerPanel.WrapContents <- false
        headerPanel.Controls.Add(titleLabel)
        headerPanel.Controls.Add(subtitleLabel)
        headerPanel.Controls.Add(environmentLabel)

        let actions = new FlowLayoutPanel()
        actions.Dock <- DockStyle.Top
        actions.Height <- 52
        actions.Padding <- Padding(0, 12, 0, 12)
        actions.Controls.Add(scanButton)
        actions.Controls.Add(applyButton)
        actions.Controls.Add(logsButton)
        actions.Controls.Add(configButton)

        let statusPanel = new Panel()
        statusPanel.Dock <- DockStyle.Top
        statusPanel.Height <- 32
        actionStatusLabel.Location <- Point(0, 6)
        statusPanel.Controls.Add(actionStatusLabel)

        rightPanel.Controls.Add(tabs)
        rightPanel.Controls.Add(statusPanel)
        rightPanel.Controls.Add(actions)
        rightPanel.Controls.Add(headerPanel)

        split.Panel1.Controls.Add(leftPanel)
        split.Panel2.Controls.Add(rightPanel)

        this.Controls.Add(split)
        this.Controls.Add(progressBar)

    do
        buildUi ()

        this.Shown.Add(fun _ ->
            appendSummary("Welcome. Start with a scan to see what this server is missing, or apply the conservative recommended plan.")
            match startupResumeFile with
            | Some file when File.Exists(file) ->
                appendSummary("A saved elevated session was detected. jakwar is resuming the recommended plan.")
                startTask WellKnown.WorkflowRunRecommended
            | _ -> ())
