namespace Host2VMRelay;

public sealed partial class MainForm
{
    private void Restore()
    {
        Show(); WindowState = FormWindowState.Normal; Activate();
        UiLayout.FitToScreen(this, UiLayout.MinimumWindow); UpdateShellLayout();
        Invalidate(true);
    }
    public void ExitForTest() { quitting = true; Close(); }

    internal void CheckStartup(string output)
    {
        int painted = 0, sample = 0;
        var samples = new List<object>();
        var failures = new List<string>();
        PageScrollPanel? scrollPage = null;
        Point scrollOrigin = Point.Empty;
        var pagePaints = new Dictionary<Control, int>();
        Dictionary<Control, int>? previousPaints = null;
        foreach (Control page in pages.Pages) TrackPaints(page);
        var observer = new System.Windows.Forms.Timer { Interval = 150 };
        Load += (_, _) => Observe("load-before-show");
        Shown += (_, _) => observer.Start();
        observer.Tick += (_, _) =>
        {
            Observe("idle-" + (++sample));
            if (sample < 4) return;
            if (sample == 4)
            {
                SelectPage(SettingsPage);
                scrollPage = pages.Pages[SettingsPage].Controls.Find("pageScroll", true).OfType<PageScrollPanel>().Single();
                scrollPage.ResetScroll();
                scrollOrigin = scrollPage.Controls[0].Location;
                if (!scrollPage.AutoScroll || !scrollPage.VerticalScroll.Visible)
                    failures.Add("Settings page must expose native vertical scrolling");
                scrollPage.AutoScrollPosition = new Point(0, 300);
                return;
            }
            if (sample == 5)
            {
                if (scrollPage!.AutoScrollPosition.Y >= 0)
                    failures.Add("Settings page did not scroll");
                if (scrollPage.Controls[0].Top != scrollOrigin.Y + scrollPage.AutoScrollPosition.Y)
                    failures.Add("Page content does not follow native scroll position");
                scrollPage.ResetScroll();
                return;
            }
            if (sample == 6)
            {
                if (scrollPage!.AutoScrollPosition != Point.Empty || scrollPage.Controls[0].Location != scrollOrigin)
                    failures.Add("Page geometry changed after scrolling back to the top");
                SwitchForPaintCheck(ConnectionPage); return;
            }
            // Observe natural WM_PAINT delivery on the next timer tick, without
            // Refresh or PrintWindow masking a stale page after navigation.
            var activePage = pages.Pages[pages.SelectedIndex];
            if (pages.Pages.Count(p => p.Visible) != 1) failures.Add("Page host must expose exactly one destination");
            foreach (var item in pagePaints.Where(p => p.Key.Visible && activePage.Contains(p.Key) && IsOnscreen(p.Key)))
                if (item.Value <= previousPaints!.GetValueOrDefault(item.Key))
                    failures.Add("Page switch did not repaint " + item.Key.GetType().Name + ": " + item.Key.Text);
            if (sample < 12) { SwitchForPaintCheck(pages.SelectedIndex == ConnectionPage ? SettingsPage : ConnectionPage); return; }
            observer.Stop(); observer.Dispose();
            if (painted == 0) failures.Add("No natural navigation paint observed");
            File.WriteAllText(output, System.Text.Json.JsonSerializer.Serialize(new { Status = failures.Count == 0 ? "PASS" : "FAIL", Dpi = DeviceDpi, NaturalNavigationPaints = painted, Samples = samples, Errors = failures }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            if (failures.Count > 0) Environment.ExitCode = 1;
            ExitForTest();
        };
        void Observe(string stage)
        {
            // Inspect the natural first layout. The full screenshot audit calls
            // PerformLayout repeatedly and can hide stale label-width caches.
            foreach (var label in pagePaints.Keys.OfType<Label>().Where(c => c.Visible && c.AutoSize && c.Dock == DockStyle.Top))
            {
                if (label.Parent is not TableLayoutPanel table) continue;
                int column = table.GetColumn(label);
                int available = table.GetColumnWidths().Skip(column).Take(table.GetColumnSpan(label)).Sum() - label.Margin.Horizontal;
                if (available > 30 && label.Width + 2 < available)
                    failures.Add($"{stage}: label leaves unused column width: {label.Text}; {label.Width}/{available}");
            }
            painted = navigationButtons.Sum(b => b.PaintCount);
            int expected = UiTheme.Px(this, SidebarWidth);
            float actual = shellBody!.ColumnStyles[0].Width;
            if (Math.Abs(actual - expected) > 1) failures.Add(stage + ": sidebar was scaled twice");
            if (navigationButtons.Any(b => b.Height < TextRenderer.MeasureText(b.Text, b.Font).Height)) failures.Add(stage + ": navigation text is clipped");
            samples.Add(new { Stage = stage, SidebarWidth = actual, ExpectedSidebarWidth = expected, Client = ClientSize.ToString(), NavigationPaints = painted,
                Page = pages.SelectedIndex, PagePaints = pagePaints.Values.Sum() });
        }
        void TrackPaints(Control control)
        {
            if (control is CardPanel or Label)
            {
                pagePaints[control] = 0;
                control.Paint += (_, _) => pagePaints[control]++;
            }
            foreach (Control child in control.Controls) TrackPaints(child);
        }
        void SwitchForPaintCheck(int page)
        {
            previousPaints = new Dictionary<Control, int>(pagePaints);
            SelectPage(page);
        }
        static bool IsOnscreen(Control control)
        {
            var clip = control.RectangleToScreen(control.ClientRectangle);
            for (Control? parent = control.Parent; parent is not null; parent = parent.Parent)
                clip = Rectangle.Intersect(clip, parent.RectangleToScreen(parent.ClientRectangle));
            return clip.Width > 0 && clip.Height > 0;
        }
    }

    public void CaptureTabs(string path, float layoutScale = 1F, bool requireNativeDpi = false)
    {
        var audit = new UiAcceptance(path, (int)Math.Round(layoutScale * 100), requireNativeDpi);
        try
        {
            if (!audit.CheckEnvironment(this)) return;
            audit.Check(pages.SelectedIndex == OverviewPage && pageTitle?.Text == "概览", "startup opens the overview");
            string savedUser = user.Text;
            user.Clear();
            RefreshOverview();
            quickConnect.PerformClick();
            UiAcceptance.Settle(this);
            audit.Check(pages.SelectedIndex == ConnectionPage && host.Visible, "incomplete profile opens configuration without dialing");
            string savedAddress = host.Text, savedSecret = secret.Text;
            int savedAuth = auth.SelectedIndex;
            host.Text = "192.0.2.8";
            user.Text = "demo";
            auth.SelectedIndex = 0;
            secret.Text = "test-secret";
            SelectPage(OverviewPage);
            audit.Check(quickConnect.Text == "连接虚拟机" && hostSummary.Text.Contains("demo@192.0.2.8") &&
                !hostSummary.Text.Contains(secret.Text), "ready profile offers connection without displaying credentials");
            host.Text = savedAddress;
            user.Text = savedUser;
            secret.Text = savedSecret;
            auth.SelectedIndex = savedAuth;
            RefreshOverview();
            foreach (int index in new[] { ConnectionPage, RulesPage, ClashPage, SettingsPage })
            {
                var action = pages.Pages[OverviewPage].Controls.Find("shortcut-" + index, true).OfType<Button>().Single();
                action.PerformClick();
                audit.Check(pages.SelectedIndex == index, "overview shortcut opens page " + index);
                SelectPage(OverviewPage);
            }
            Message keyboard = default;
            audit.Check(ProcessCmdKey(ref keyboard, Keys.Alt | Keys.D1) && pages.SelectedIndex == ConnectionPage,
                "Alt+1 still opens virtual machine configuration");
            bool originalUdp = enableUdp.Checked;
            enableUdp.Checked = !originalUdp;
            audit.Check(enableUdp.Checked != originalUdp && settings.EnableUdp == originalUdp, "toggling UDP only changes the draft");
            enableUdp.Checked = originalUdp;
            audit.Check(ProcessCmdKey(ref keyboard, Keys.Alt | Keys.D0) && pages.SelectedIndex == OverviewPage,
                "Alt+0 returns to overview");
            audit.Check(modeButton.Visible && modeButton.Text.Contains("切换") && modeButton.AccessibleName!.Contains(ModeName),
                "sidebar identifies the current mode and offers switching");
            VerifyPageTransition(audit);
            audit.Check(AutoScaleMode == AutoScaleMode.Dpi && Font.Unit == GraphicsUnit.Point, "readable DPI-aware form");
            host.Name = "host"; user.Name = "user"; secret.Name = "secret"; keyPath.Name = "keyPath";
            ruleText.Name = "rules"; port.Name = "sshPort"; socksPort.Name = "socksPort";
            wanted = true; SetConnectionControls(true);
            string oldFeedback = feed.Text;
            modeButton.PerformClick();
            audit.Check(!ReloadMode && feed.Text.Contains("断开"), "mode switch requires disconnection");
            feed.Text = oldFeedback;
            audit.Check(!quickConnect.Enabled && quickDisconnect.Enabled && !connect.Enabled && disconnect.Enabled,
                "both pages expose the same connected actions");
            SetConnectionControls(false);
            audit.Check(quickConnect.Enabled && connect.Enabled && host.Enabled, "manual reconnect controls recover after disconnection");
            audit.Check(auth.SelectedIndex != 0 || keyControls?.Enabled != true, "password mode disables private-key browse");
            wanted = false; SetConnectionControls(false);
            audit.Check(Math.Abs(UiLayout.BaseFontPoints - (float)settings.FontSizePoints) < .01F && Math.Abs(UiTheme.ContentScale - .8F * settings.UiScalePercent / 100F) < .01F, "saved content scale and independent font size are applied");
            SelectPage(SettingsPage); UiAcceptance.Settle(this);
            var sections = pages.Pages[SettingsPage].Controls.Find("settingsSections", true).Single();
            var jumps = sections.Controls.OfType<Button>().ToList();
            jumps.Last().PerformClick();
            UiAcceptance.Settle(this);
            var viewport = pages.Pages[SettingsPage].Controls.Find("pageScroll", true).OfType<PageScrollPanel>().Single();
            audit.Check(viewport.AutoScrollPosition.Y < 0 || !viewport.VerticalScroll.Visible,
                "settings shortcuts reveal the last section");
            viewport.ResetScroll();
            VerifyScheduleForTest(audit.Check);
            var folderField = pages.Pages[SettingsPage].Controls.Find("settingsFolder", true).OfType<TextBox>().Single();
            var capacityField = pages.Pages[SettingsPage].Controls.Find("concurrentConnectionLimit", true).OfType<NumericUpDown>().Single();
            audit.Check(capacityField.Minimum == 64 && capacityField.Maximum == 2048 && capacityField.Value == settings.ConcurrentConnectionLimit,
                "settings expose the saved concurrent connection limit within the supported range");
            audit.Check(folderField.ReadOnly && folderField.Text == Settings.Folder, "settings page displays the active configuration path");
            SelectPage(ConnectionPage);
            int originalAuth = auth.SelectedIndex;
            auth.SelectedIndex = 1; UiAcceptance.Settle(this);
            audit.Check(keyControls?.Enabled == true && keyPath.Visible, "private-key mode exposes the file picker");
            auth.SelectedIndex = 0; UiAcceptance.Settle(this);
            audit.Check(keyControls?.Enabled == false && !keyPath.Visible, "password mode hides the unused key field");
            auth.SelectedIndex = originalAuth;
            for (int i = 0; i < pages.PageCount; i++)
            {
                navigationButtons[i].PerformClick(); UiAcceptance.Settle(this);
                audit.Check(pages.SelectedIndex == i && navigationButtons.Count(b => b.Selected) == 1, "navigation selects exactly one page: " + i);
                audit.Check(pageTitle?.Text == PageTitles[i], "page heading follows navigation: " + i);
            }
            SelectPage(RulesPage);
            aboutButton!.PerformClick(); UiAcceptance.Settle(this);
            audit.Check(pages.SelectedIndex == AboutPageIndex && !installUpdate.Enabled, "about opens in the main window without offering an unchecked update");
            pages.Pages[AboutPageIndex].Controls.Find("backFromAbout", true).OfType<Button>().Single().PerformClick();
            audit.Check(pages.SelectedIndex == RulesPage, "about returns to the previous page");
            string originalRules = ruleText.Text, savedRules = settings.Rules;
            var ruleSummary = pages.Pages[RulesPage].Controls.Find("ruleSummary", true).OfType<Label>().Single();
            ruleText.Text = "# comment only\r\n";
            audit.Check(ruleSummary.Text.StartsWith("0 条规则"), "comment-only rules count as zero");
            ruleText.Text = "test.example\r\ntest.example\r\n# comment";
            audit.Check(rulesSummary.Text == ruleSummary.Text && ruleSummary.Text.StartsWith("1 条规则") && ruleSummary.Text.Contains("未保存"), "rule count uses normalized unique entries and marks unsaved changes");
            ruleText.Text = "https://invalid.example/path";
            audit.Check(ruleSummary.Text.Contains("格式待修正"), "invalid rule input gives inline feedback");
            audit.Check(settings.Rules == savedRules, "editing alone does not overwrite saved rules");
            VerifyRuleActions(audit);
            ruleText.Text = originalRules;
            SelectPage(LogPage);
            string previousHost = settings.Host;
            Log("diagnostic entry");
            refreshLog();
            var pauseLog = pages.Pages[LogPage].Controls.Find("pauseLog", true).OfType<Button>().Single();
            pauseLog.PerformClick();
            audit.Check(pauseLogDisplay && pauseLog.Text == "继续显示", "pause log display provides immediate reversible feedback");
            pauseLog.PerformClick();
            audit.Check(!pauseLogDisplay && pauseLog.Text == "暂停显示", "resume log display restores the action label");
            pages.Pages[LogPage].Controls.Find("clearLog", true).OfType<Button>().Single().PerformClick();
            audit.Check(journal.Snapshot().Length == 0 && settings.Host == previousHost && settings.Rules == savedRules, "clear log preserves connection and rule settings");
            VerifyLogActions(audit);
            audit.Check(logTimer.Enabled, "visible log view refreshes");
            SelectPage(OverviewPage);
            audit.Check(!logTimer.Enabled, "no log refresh timer while another page is selected");
            int startDpi = DeviceDpi; var fonts = UiAcceptance.FontBaseline(this);
            audit.ApplyDpi(this, audit.TargetDpi); audit.VerifyFontScaling(fonts, startDpi, audit.TargetDpi);
            if (Environment.GetCommandLineArgs().Contains("--compact"))
            {
                MinimumSize = Size.Empty;
                Size = new Size(1024, 728);
                MinimumSize = Size;
                UiAcceptance.Settle(this);
            }
            audit.Check(windowIcon?.Width == 32 * audit.TargetDpi / 96, "window icon has requested pixel size");
            audit.Check(trayIcon?.Width == 16 * audit.TargetDpi / 96, "tray icon has requested pixel size");
            var previousCaption = state.Text;
            var previousColor = state.ForeColor;
            var previousFeed = feed.Text;
            foreach (var health in new[] { new RelayHealth(true, true), new RelayHealth(true, false), new RelayHealth(false, false) })
            {
                SetConnectionControls(health.Tcp);
                connectionLoad.Visible = health.Tcp;
                connectionLoad.Text = "当前转发 3 / 512 · 本次连接累计过载拒绝 0 次";
                quickConnect.Text = "连接虚拟机";
                hostSummary.Text = "demo@192.0.2.8  ·  SSH 22  ·  SOCKS5 1080";
                var presentation = ConnectionPresentation.Create(health.Tcp, health, true, "虚拟机拒绝执行 UDP 辅助程序，请在虚拟机安全中心确认并允许该程序。");
                ShowConnectionState(presentation.Caption, presentation.Color, presentation.Details);
                audit.Check(overviewTitle.Text == presentation.Caption.TrimStart('●', ' ') && overviewDetail.Text == presentation.Details
                    && presentation.Caption.StartsWith(state.Text) && !feed.Visible, "overview and sidebar agree without duplicate feedback");
                audit.Inspect(this, health.Udp ? "connection-healthy" : health.Tcp ? "connection-udp-failed" : "connection-failed");
            }
            SetConnectionControls(false);
            connectionLoad.Visible = false;
            ShowConnectionState(previousCaption, previousColor, previousFeed);
            statusGlyph.ForeColor = UiTheme.Accent;
            RefreshOverview();
            for (int i = 0; i < pages.PageCount; i++)
            {
                if (i == LogPage) SeedPreviewLog();
                navigationButtons[i].PerformClick(); UiAcceptance.Settle(this); audit.Inspect(this, "page-" + i, pages.Pages[i]);
                if (i == LogPage) VerifyRecordViewport(audit, pages.Pages[i], "logRows");
                if (i == ConnectionPage)
                {
                    var scroll = pages.Pages[ConnectionPage].Controls.Find("pageScroll", true).OfType<PageScrollPanel>().Single();
                    pages.Pages[ConnectionPage].Controls.OfType<SlimScrollHost>().Single().VerifyScrolling(audit);
                    var buttonLocation = connect.PointToScreen(Point.Empty);
                    scroll.AutoScrollPosition = new Point(0, 250);
                    audit.Check(connect.PointToScreen(Point.Empty) == buttonLocation && !scroll.Contains(connect),
                        "connection actions stay in reach when tunnel preferences scroll");
                    host.Focus();
                    auth.SelectedIndex = 1;
                    scroll.ResetScroll();
                    UiAcceptance.Settle(this); audit.Inspect(this, "page-1-private-key", pages.Pages[ConnectionPage]); auth.SelectedIndex = originalAuth;
                }
                if (i == RulesPage)
                {
                    pages.Pages[i].Controls.Find("ruleSearch", true).Single().Focus();
                    ruleText.Text = "code.example.com\r\n*.internal.example\r\n10.20.0.0/16\r\n192.0.2.1";
                    ruleText.Text += string.Concat(Enumerable.Range(1, 32).Select(n => $"\r\nservice-{n}.example.com"));
                    audit.Inspect(this, "rules-list", pages.Pages[i]);
                    VerifyRecordViewport(audit, pages.Pages[i], "ruleRows");
                    var batch = pages.Pages[i].Controls.Find("bulkRules", true).OfType<Button>().Single();
                    batch.PerformClick();
                    ruleText.Text = string.Join("\r\n", Enumerable.Repeat("# " + new string('a', 260), 80));
                    UiAcceptance.Settle(this);
                    var editorHost = (SlimScrollHost)ruleText.Parent!.Parent!;
                    editorHost.VerifyScrolling(audit);
                    editorHost.VerifyScrolling(audit, horizontal: true);
                    ruleText.Text = originalRules;
                    batch.PerformClick();
                }
                if (i == ClashPage)
                {
                    var toggle = pages.Pages[i].Controls.Find("toggleTunGuide", true).OfType<Button>().Single();
                    var guide = pages.Pages[i].Controls.Find("tunInstructions", true).Single();
                    toggle.PerformClick(); UiAcceptance.Settle(this); audit.Check(guide.Visible, "TUN disclosure opens"); audit.Inspect(this, "page-3-expanded", pages.Pages[ClashPage]);
                    toggle.PerformClick(); audit.Check(!guide.Visible, "TUN disclosure closes");
                    var dnsToggle = pages.Pages[i].Controls.Find("toggleDnsExceptionGuide", true).OfType<Button>().Single();
                    var dnsGuide = pages.Pages[i].Controls.Find("dnsExceptionInstructions", true).Single();
                    audit.Check(!dnsGuide.Visible, "optional DNS guide starts collapsed");
                    dnsToggle.PerformClick(); UiAcceptance.Settle(this);
                    audit.Check(dnsGuide.Visible, "optional DNS guide opens");
                    audit.Inspect(this, "page-3-dns-guide", pages.Pages[ClashPage]);
                    dnsToggle.PerformClick(); audit.Check(!dnsGuide.Visible, "optional DNS guide closes");
                    pages.Pages[i].Controls.Find("openScriptWorkspace", true).OfType<Button>().Single().PerformClick();
                    UiAcceptance.Settle(this);
                    var workspace = pages.Pages[i].Controls.Find("pageScroll", true).OfType<PageScrollPanel>().Single().Controls.OfType<ScriptDialog>().Single();
                    // Synthetic parent DPI changes do not change the monitor
                    // DPI used by a subsequently created child form.
                    audit.ApplyDpi(workspace, audit.TargetDpi);
                    workspace.VerifyForTest(); workspace.VerifyLayoutForTest(audit);
                    audit.Inspect(this, "script-embedded", workspace);
                    workspace.Controls.Find("backToClash", true).OfType<Button>().Single().PerformClick();
                    audit.Check(!workspace.Visible, "script workspace returns to Clash in the same window");
                }
            }
            using (var dialog = new ScriptDialog(GenerateScript, ""))
            {
                // Input/composition actions were exercised in the embedded
                // workspace; this window adds independent sizing/DPI coverage.
                dialog.Show(this); UiAcceptance.Settle(dialog);
                int dialogDpi = dialog.DeviceDpi; var dialogFonts = UiAcceptance.FontBaseline(dialog);
                audit.ApplyDpi(dialog, audit.TargetDpi); audit.VerifyFontScaling(dialogFonts, dialogDpi, audit.TargetDpi);
                audit.Check(dialog.EditorViewportHeight >= UiTheme.Px(dialog, 90), "script viewport retains usable height");
                dialog.VerifyLayoutForTest(audit);
                audit.Inspect(dialog, "script-dialog");
                if (!requireNativeDpi && dialogDpi != audit.TargetDpi)
                {
                    audit.ApplyDpi(dialog, dialogDpi); audit.VerifyFontScaling(dialogFonts, dialogDpi, dialogDpi);
                    audit.ApplyDpi(dialog, audit.TargetDpi); audit.VerifyFontScaling(dialogFonts, dialogDpi, audit.TargetDpi);
                    audit.Check(dialog.EditorViewportHeight >= UiTheme.Px(dialog, 90), "script viewport survives DPI round trips");
                    dialog.VerifyLayoutForTest(audit);
                    audit.Inspect(dialog, "script-roundtrip");
                }
                dialog.Close();
            }
            audit.InspectTrayMenu(this, dark: true);
            audit.InspectTrayMenu(this, dark: false);
            var originalBounds = Bounds;
            Size = new Size(1, 1); UiAcceptance.Settle(this);
            audit.Check(Width >= MinimumSize.Width && Height >= MinimumSize.Height && sidebar!.Contains(navigation!) && sidebar.Visible,
                "minimum window size preserves the fixed sidebar");
            SelectPage(AboutPageIndex); audit.Inspect(this, "minimum-window");
            Bounds = originalBounds; UiAcceptance.Settle(this);
            if (!requireNativeDpi && startDpi != audit.TargetDpi)
            {
                SelectPage(ConnectionPage);
                audit.ApplyDpi(this, startDpi); audit.VerifyFontScaling(fonts, startDpi, startDpi);
                audit.ApplyDpi(this, audit.TargetDpi); audit.VerifyFontScaling(fonts, startDpi, audit.TargetDpi);
                audit.Inspect(this, "main-roundtrip");
            }
        }
        catch (Exception ex) { audit.Check(false, ex.ToString()); }
        finally { audit.Finish(path); }
    }

    private void VerifyPageTransition(UiAcceptance audit)
    {
        SelectPage(ConnectionPage); UiAcceptance.Settle(this);
        string savedHost = host.Text;
        host.Text = "animation-input-preserved";
        SelectPage(SettingsPage); UiAcceptance.Settle(this);
        var heading = pages.Pages[ConnectionPage].Controls.Find("pageScroll", true).Single()
            .Controls[0].Controls.OfType<CardPanel>().First().Controls.OfType<PageHeading>().First();
        var layer = pages.Motion.Layer!;
        var progress = new List<float>();
        void ObserveFrame() => progress.Add(layer.Progress);
        layer.Presented += ObserveFrame;
        SelectPage(ConnectionPage);
        var bounds = host.RectangleToScreen(host.ClientRectangle);
        bool animate = PageMotion.AnimationAllowed;
        audit.Check(pages.IsTransitioning == animate, "transition respects system motion and contrast preferences");
        audit.Check(host.Visible && heading.Visible && layer.Active == animate,
            "the live editor is present beneath the whole-pane transition");
        if (animate) audit.Check(layer.Bounds == contentArea!.Bounds && layer.Height > pages.Height,
            "the transition covers the title, content and bottom actions");
        UiAcceptance.Settle(this);
        layer.Presented -= ObserveFrame;
        if (animate) audit.Check(progress.Any(a => a > 0 && a < 1) && progress.SequenceEqual(progress.Order()),
            "the whole pane blends progressively without jumping back");
        audit.Check(!layer.Active && !pages.IsTransitioning && heading.ForeColor == UiTheme.Ink && navigationButtons[ConnectionPage].Highlight == 1,
            "the heading and navigation marker settle in place");
        audit.Check(host.RectangleToScreen(host.ClientRectangle) == bounds, "the SSH editor stays at its click position");
        SelectPage(SettingsPage);
        audit.RecordPageTransition(pages);
        SelectPage(ConnectionPage);
        var before = navigationButtons.Select(b => b.Highlight).ToArray();
        SelectPage(SettingsPage);
        if (animate) audit.Check(navigationButtons.Select(b => b.Highlight).SequenceEqual(before),
            "an interrupted transition keeps the current navigation colours");
        for (int i = 0; i < 10; i++) SelectPage(i % pages.PageCount);
        SelectPage(ConnectionPage); UiAcceptance.Settle(this);
        audit.Check(pages.SelectedIndex == ConnectionPage && pages.Pages.Count(page => page.Visible) == 1,
            "rapid navigation keeps only the latest destination");
        audit.Check(navigationButtons.All(b => b.Highlight == (b.Selected ? 1 : 0)),
            "only the final destination stays highlighted");
        audit.Check(host.Text == "animation-input-preserved", "animation preserves live input controls");
        SelectPage(SettingsPage);
        SelectPage(ConnectionPage);
        var wheel = Message.Create(host.Handle, 0x20A, 0, 0);
        audit.Check(!layer.PreFilterMessage(ref wheel) && !layer.Active, "wheel input reveals the page and reaches the scroll handler");
        SelectPage(SettingsPage);
        SelectPage(ConnectionPage);
        var key = Message.Create(host.Handle, 0x100, (nint)Keys.Tab, 0);
        audit.Check(!layer.PreFilterMessage(ref key) && !layer.Active, "first keystroke reveals the live destination without swallowing input");
        audit.Check(host.Focus() && host.Focused, "the first focus request reaches the live SSH editor during motion");
        Size previous = pages.Size;
        pages.Size = new Size(previous.Width - 1, previous.Height);
        audit.Check(!pages.IsTransitioning, "resizing cancels a stale animation frame");
        pages.Size = previous;
        SelectPage(SettingsPage); pages.Hide();
        audit.Check(!pages.IsTransitioning, "hiding the window cancels the transition");
        pages.Show(); SelectPage(ConnectionPage); UiAcceptance.Settle(this);
        int savedAuth = auth.SelectedIndex;
        SelectPage(SettingsPage);
        auth.SelectedIndex = 1;
        SelectPage(ConnectionPage); UiAcceptance.Settle(this);
        audit.Check(keyPath.Visible && keyPath.IsHandleCreated && keyPath.Width > 0 && keyPath.Height > 0,
            "hidden credential changes invalidate the cached layout and create the editor");
        auth.SelectedIndex = savedAuth;
        host.Text = savedHost;
    }
}
