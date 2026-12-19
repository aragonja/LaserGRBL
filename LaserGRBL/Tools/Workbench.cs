using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace LaserGRBL
{
	// Cricut-style shell: big labelled icon tools on the left, canvas in the middle, layers + settings on the right,
	// one big Start button on top. The classic LaserGRBL controls (jog, console, speed/power bars) live in a bottom drawer.
	internal static class Workbench
	{
		private static Form form;
		private static GrblCore core;
		private static Panel topBar, progress, progressFill, rail, center, centerHead, centerBody, right, rightBody, rightTabs, drawer;
		private static Control split, status, menu, conn, jog, preview;
		private static TileButton btnMenu, btnGo, btnConn, btnTheme, btnDrawer, btnSave, btnOpen, btnHelp;
		private static string lastKind = "?"; private static bool lastHas;
		private static TileButton btnPlate, btn3d, btnReset, tabDesign, tabMachine;
		private static TileButton btnFocus, btnTrace, btnGroup;
		private static Label lblTitle, lblLayers;
		private static ListBox objects;
		private static Panel side;
		private static Control machine;
		private static System.Windows.Forms.Timer tick;
		private static readonly ToolTip tips = new ToolTip();
		private static string signature = "";
		private static List<string> kinds = new List<string>();
		private static bool built, designTab = true;

		internal static void Attach(Form f, GrblCore c)
		{
			try
			{
				form = f; core = c;
				tips.InitialDelay = 400; tips.ReshowDelay = 200;
				split = Find("splitContainer1"); status = Find("StatusBar"); menu = Find("MMn");
				conn = Find("ConnectionForm"); jog = Find("JogForm"); preview = Find("PreviewForm");
				if (split == null || conn == null || jog == null || preview == null || PlatePanel.Instance == null) return;   // anything missing: keep the classic window

				form.SuspendLayout();
				BuildTop(); BuildRail(); BuildCenter(); BuildRight(); BuildDrawer();

				split.Visible = false;
				if (menu != null) menu.Visible = false;
				form.Controls.AddRange(new Control[] { topBar, drawer, rail, right, center });
				List<Control> order = new List<Control>();   // front -> back (Fill must be first, the outermost docks last)
				order.Add(center); order.Add(right); order.Add(rail); order.Add(drawer);
				if (status != null) order.Add(status);
				order.Add(topBar); if (menu != null) order.Add(menu); order.Add(split);
				for (int i = 0; i < order.Count; i++) form.Controls.SetChildIndex(order[i], i);

				Theme.Changed += delegate { Restyle(); };
				Restyle();
				built = true;
				form.ResumeLayout(true);

				tick = new System.Windows.Forms.Timer(); tick.Interval = 300; tick.Tick += delegate { if (!Starting) Refresh(); }; tick.Start();
				form.KeyPreview = true;
				form.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.F10 && menu != null) { menu.Visible = !menu.Visible; e.Handled = true; } };
				PlatePanel.StateChanged += delegate { Refresh(); };
				Refresh();
				form.Shown += delegate { try { if (Settings.GetObject<bool>("TTS5S.GuideAuto", true)) GuideForm.Open(form, core); } catch { } };
			}
			catch (Exception ex)
			{
				try { MessageBox.Show("The new layout could not be built, the classic window is used.\r\n" + ex.Message, "Layout"); } catch { }
				try { if (split != null) split.Visible = true; if (menu != null) menu.Visible = true; if (topBar != null) topBar.Visible = false; if (rail != null) rail.Visible = false; if (right != null) right.Visible = false; if (center != null) center.Visible = false; if (drawer != null) drawer.Visible = false; } catch { }
			}
		}

		// ---- called by the set-up guide and the tool tiles
		internal static Form Main { get { return form; } }
		internal static void DoConnect() { OnConnect(); }
		internal static void ToggleDrawer(bool show) { if (drawer != null) { drawer.Visible = show; Refresh(); } }
		internal static void ShowMachineTab() { ShowTab(false); }
		internal static void ShowGuide() { GuideForm.Open(form, core); }
		internal static void ShowDesignTab(string section)
		{
			ShowTab(true);
			PlatePanel.ShowSection(section);
			if (!PlatePanel.IsOn) PlatePanel.Toggle();
		}

		private static Control Find(string name)
		{
			Control[] r = form.Controls.Find(name, true);
			return r.Length > 0 ? r[0] : null;
		}

		private static TileButton IB(string icon, string text, int w, int h, bool stacked, EventHandler click, string tip)
		{
			TileButton b = new TileButton(); b.Icon = icon; b.Text = text; b.Stacked = stacked; b.Size = new Size(w, h); b.Margin = new Padding(0, 0, 8, 0);
			if (click != null) b.Click += click;
			if (tip != null) tips.SetToolTip(b, tip);
			return b;
		}

		// ------------------------------------------------------------------ top bar
		private static void BuildTop()
		{
			topBar = new Panel(); topBar.Dock = DockStyle.Top; topBar.Height = 66; topBar.Tag = "window";
			progress = new Panel(); progress.Dock = DockStyle.Bottom; progress.Height = 4; progress.Tag = "line";
			progressFill = new Panel(); progressFill.Dock = DockStyle.Left; progressFill.Width = 0; progressFill.Tag = "canvas"; progress.Controls.Add(progressFill);
			topBar.Controls.Add(progress);

			btnMenu = IB("menu", "", 48, 46, false, delegate { if (menu != null) menu.Visible = !menu.Visible; }, "Show or hide the classic menu bar (F10)");
			btnMenu.Location = new Point(12, 10);
			btnSave = IB("save", "Save", 108, 46, false, delegate { PlatePanel.SaveWorkspace(); }, "Save everything on the plate (design, material, positions) as a workspace file");
			btnSave.Location = new Point(70, 10);
			btnOpen = IB("folder", "Open", 108, 46, false, delegate { PlatePanel.OpenWorkspace(); }, "Open a saved workspace");
			btnOpen.Location = new Point(186, 10);
			lblTitle = new Label(); lblTitle.Tag = "title"; lblTitle.AutoSize = false; lblTitle.Location = new Point(312, 10); lblTitle.Size = new Size(330, 46); lblTitle.TextAlign = ContentAlignment.MiddleLeft;
			topBar.Controls.Add(btnMenu); topBar.Controls.Add(btnSave); topBar.Controls.Add(btnOpen); topBar.Controls.Add(lblTitle);

			FlowLayoutPanel r = new FlowLayoutPanel(); r.Dock = DockStyle.Right; r.AutoSize = true; r.WrapContents = false; r.FlowDirection = FlowDirection.RightToLeft; r.Padding = new Padding(0, 10, 12, 0); r.Tag = "window";
			btnGo = IB("play", "Start engraving", 220, 46, false, delegate { OnGo(); }, "Send the design to the laser and start engraving");
			btnConn = IB("plug", "Connect", 168, 46, false, delegate { OnConnect(); }, "Connect to or disconnect from the laser");
			btnDrawer = IB("gear", "Classic", 130, 46, false, delegate { drawer.Visible = !drawer.Visible; Refresh(); }, "Jog arrows, console, speed and power bars");
			btnTheme = IB("sun", "Light", 110, 46, false, delegate { Theme.Toggle(); }, "Switch between the dark and the light look");
			btnHelp = IB("help", "Help", 100, 46, false, delegate { ShowGuide(); }, "Step-by-step guide: connect, set the work area, add material and a design, start");
			r.Controls.AddRange(new Control[] { btnGo, btnConn, btnDrawer, btnTheme, btnHelp });
			topBar.Controls.Add(r);
		}

		private static readonly string[] StartLogPaths = { @"D:\Dev\LaserGRBL\tts5s_start.log", System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tts5s_start.log") };
		private static void StartLog(string msg)
		{
			foreach (string pth in StartLogPaths)
				try { System.IO.File.AppendAllText(pth, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + "\r\n"); } catch { }
		}
		private static string CoreState()
		{
			try { return "status=" + core.MachineStatus + " connected=" + core.IsConnected + " canSendFile=" + core.CanSendFile + " inProgram=" + core.InProgram + " lines=" + (core.LoadedFile == null ? -1 : core.LoadedFile.Count) + " ovS=" + core.OverrideS + "/" + core.TOverrideS + " ovF=" + core.OverrideG1 + "/" + core.TOverrideG1 + " focus=" + LaserExtras.FocusIsOn; }
			catch (Exception ex) { return "state error " + ex.Message; }
		}
		private static void LogJobHead()
		{
			try
			{
				int n = 0, m3 = 0, m5 = 0; string firstLines = "";
				foreach (GrblCommand c in core.LoadedFile) { if (n < 25) firstLines += "    " + c.Command + "\r\n"; string u = (c.Command ?? "").ToUpperInvariant(); if (u.Contains("M3") || u.Contains("M4")) m3++; if (u.Contains("M5")) m5++; n++; }
				StartLog("job file: " + n + " lines, laser-on words " + m3 + ", M5 " + m5 + "\r\n" + firstLines);
			}
			catch (Exception ex) { StartLog("could not dump job: " + ex.Message); }
		}

		private static void OnGo()
		{
			try
			{
				StartLog("Start/Stop clicked  " + CoreState());
				if (core.CanAbortProgram) { if (MessageBox.Show(form, "Stop the job?", "Stop", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) core.AbortProgram(); }
				else if (core.CanSendFile)
				{
					if (PlatePanel.PendingApply)
					{ MessageBox.Show(form, "Your latest changes are still being added to the job. Wait a moment, then click Start engraving again.", "Start engraving", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
					if (PlatePanel.StopLiveForStart())
					{ MessageBox.Show(form, "The live laser head was following your design. It has been switched off and the head is going back to the work origin.\r\n\r\nWhen it has stopped moving, click Start engraving again.", "Start engraving", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
					LogJobHead();
					if (!AskPower()) { StartLog("cancelled in power dialog"); return; }
					StartLog("power dialog done  " + CoreState());
					if (LaserExtras.FocusIsOn)
					{
						// switch the focus beam off first and give the controller time to take M5 / $32=1: starting a job clears the send queue, which would drop them
						LaserExtras.FocusOff();
						System.Windows.Forms.Timer st = new System.Windows.Forms.Timer(); st.Interval = 1500;
						st.Tick += delegate { st.Stop(); st.Dispose(); try { StartLog("running after focus-off  " + CoreState()); if (core.CanSendFile) StartJob(); } catch (Exception ex2) { StartLog("EXCEPTION " + ex2); MessageBox.Show(form, ex2.Message, "Engraving"); } };
						st.Start();
						return;
					}
					StartJob();
				}
			}
			catch (Exception ex) { StartLog("EXCEPTION " + ex); MessageBox.Show(form, ex.Message, "Engraving"); }
		}

		// when the job power is at 100% (full strength), ask before engraving so a test does not burn at full power by mistake
		private static bool AskPower()
		{
			bool ask = true;
			try { ask = Settings.GetObject<bool>("TTS5S.AskPower", true); } catch { }
			if (!ask || LaserExtras.JobPower != 100) return true;
			using (Form f = new Form())
			{
				f.Text = "Set the laser power and speed"; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.StartPosition = FormStartPosition.CenterParent; f.MaximizeBox = false; f.MinimizeBox = false; f.ShowInTaskbar = false;
				f.ClientSize = new Size(440, 448); f.Name = "roomy"; f.Font = Theme.RUI; f.BackColor = Theme.Panel; f.ForeColor = Theme.Text;
				Label h = new Label(); h.Text = "Power is at 100%"; h.Tag = "title"; h.Location = new Point(16, 14); h.Size = new Size(408, 30);
				Label t = new Label(); t.Tag = "dim"; t.Text = "The job will engrave at full programmed power. Pick a power and a speed for this job (percent of what the file asks for), or keep 100%."; t.Location = new Point(16, 48); t.Size = new Size(408, 52);
				f.Controls.AddRange(new Control[] { h, t });
				NumericUpDown nPow = PowerRow(f, "Power", 106, new[] { 10, 25, 50, 75, 100 }, 100);
				NumericUpDown nSpd = PowerRow(f, "Speed", 226, new[] { 25, 50, 75, 100, 150 }, Math.Max(10, Math.Min(200, LaserExtras.JobSpeed)));
				CheckBox again = new CheckBox(); again.Text = "Do not ask me again"; again.Location = new Point(16, 342); again.Size = new Size(300, 28);
				TileButton ok = new TileButton(); ok.Text = "Start engraving"; ok.Icon = "play"; ok.Kind = "primary"; ok.Size = new Size(200, 46); ok.Location = new Point(16, 384);
				TileButton no = new TileButton(); no.Text = "Cancel"; no.Size = new Size(120, 46); no.Location = new Point(224, 384);
				ok.Click += delegate { f.DialogResult = DialogResult.OK; f.Close(); };
				no.Click += delegate { f.DialogResult = DialogResult.Cancel; f.Close(); };
				f.Controls.AddRange(new Control[] { again, ok, no });
				f.AcceptButton = null; f.CancelButton = null;
				Theme.Style(f); f.BackColor = Theme.Panel;
				if (f.ShowDialog(form) != DialogResult.OK) return false;
				if (again.Checked) { try { Settings.SetObject("TTS5S.AskPower", false); } catch { } }
				LaserExtras.JobPower = (int)nPow.Value;
				LaserExtras.JobSpeed = (int)nSpd.Value;
				return true;
			}
		}

		private static NumericUpDown PowerRow(Form f, string label, int y, int[] presets, int initial)
		{
			Label l = new Label(); l.Text = label; l.Tag = "h"; l.Location = new Point(16, y); l.Size = new Size(200, 24);
			NumericUpDown n = new NumericUpDown(); n.Minimum = 10; n.Maximum = 200; n.Value = initial; n.Increment = 5; n.Location = new Point(16, y + 82); n.Size = new Size(90, 30);
			Label pc = new Label(); pc.Text = "% of the file"; pc.Location = new Point(112, y + 86); pc.Size = new Size(200, 24);
			f.Controls.AddRange(new Control[] { l, n, pc });
			for (int i = 0; i < presets.Length; i++)
			{
				int pv = presets[i];
				TileButton pb = new TileButton(); pb.Text = pv + "%"; pb.Size = new Size(76, 40); pb.Location = new Point(16 + i * 82, y + 30);
				pb.Click += delegate { n.Value = pv; };
				f.Controls.Add(pb);
			}
			return n;
		}

		internal static bool Starting;
		private static readonly System.Collections.Generic.List<System.Threading.Timer> dogs = new System.Collections.Generic.List<System.Threading.Timer>();

		private static void StartJob()
		{
			// the countdown beep is loaded from a relative path ("Sound\\beep.wav"): make sure the program folder is the current folder
			try { Environment.CurrentDirectory = AppDomain.CurrentDomain.BaseDirectory; } catch { }
			Starting = true;   // pause our timers while LaserGRBL's countdown dialog pumps messages
			try
			{
				StartLog("calling RunProgram, cwd=" + Environment.CurrentDirectory);
				foreach (int sc in new[] { 3, 8, 20 })
				{
					int s2 = sc;
					dogs.Add(new System.Threading.Timer(delegate
					{
						bool ok = false;
						try { form.BeginInvoke(new Action(delegate { ok = true; })); } catch { }
						System.Threading.Thread.Sleep(1000);
						string forms = "";
						try { foreach (Form fm in Application.OpenForms) forms += "[" + fm.GetType().Name + ": " + fm.Text + "] "; } catch { }
						StartLog("watchdog +" + s2 + "s uiResponsive=" + ok + " forms=" + forms);
					}, null, s2 * 1000, System.Threading.Timeout.Infinite));
				}
				core.RunProgram(form);
				StartLog("RunProgram returned  " + CoreState());
				LogLater();
			}
			finally { Starting = false; }
		}

		private static void LogLater()
		{
			int[] secs = { 2, 5, 10 };
			foreach (int sc in secs)
			{
				int s2 = sc; System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer(); tm.Interval = s2 * 1000;
				tm.Tick += delegate { tm.Stop(); tm.Dispose(); StartLog("+" + s2 + "s  " + CoreState()); };
				tm.Start();
			}
		}

		private static void OnConnect()
		{
			try
			{
				if (core.IsConnected)
				{
					if (core.InProgram && MessageBox.Show(form, "A job is running. Disconnect anyway?", "Disconnect", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
					core.CloseCom(true);
				}
				else core.OpenCom();
			}
			catch (Exception ex) { MessageBox.Show(form, ex.Message, "Connection"); }
		}

		// ------------------------------------------------------------------ left: tool rail
		private static int ry;
		private static TileButton Tool(string icon, string text, EventHandler click, string tip)
		{
			TileButton b = IB(icon, text, 96, 84, true, click, tip); b.Location = new Point(8, ry); rail.Controls.Add(b); ry += 90; return b;
		}
		private static void RailLine(string title)
		{
			ry += 4;
			Panel ln = new Panel(); ln.Tag = "line"; ln.Location = new Point(14, ry); ln.Size = new Size(84, 1); rail.Controls.Add(ln);
			ry += 6;
			if (title != null) { Label l = new Label(); l.Text = title; l.Tag = "dim"; l.Location = new Point(8, ry); l.Size = new Size(96, 18); l.TextAlign = ContentAlignment.MiddleCenter; rail.Controls.Add(l); ry += 22; }
		}

		private static void BuildRail()
		{
			rail = new Panel(); rail.Dock = DockStyle.Left; rail.Width = 112; rail.AutoScroll = true;
			ry = 8;
			Label h = new Label(); h.Text = "ADD"; h.Tag = "h"; h.Location = new Point(8, ry); h.Size = new Size(96, 20); h.TextAlign = ContentAlignment.MiddleCenter; rail.Controls.Add(h); ry += 24;
			Tool("image", "Image", delegate { PlatePanel.BeginAdd(); core.OpenFile(); }, "Add a picture or a laser file to the plate (your other designs stay)");
			Tool("text", "Text", delegate { TextForm.Open(form, core); }, "Add text with a font of your choice");
			TileButton bm = Tool("board", "Material", null, "Draw the piece of wood or material you are engraving on");
			ContextMenuStrip mm = new ContextMenuStrip(); mm.Font = new Font("Segoe UI", 11f);
			mm.Items.Add("Rectangle (type the size)...", null, delegate { ShowDesignTab("material"); PlatePanel.MaterialRectangle(); });
			mm.Items.Add("Outline it with the laser head", null, delegate { ShowDesignTab("material"); PlatePanel.MaterialOutline(); });
			bm.Click += delegate { mm.Show(bm, new Point(bm.Width, 0)); };

			RailLine("EDIT");
			Tool("copy", "Duplicate", delegate { PlatePanel.Duplicate(); }, "Make copies of the design in a row (also: right-click the design)");
			btnGroup = Tool("layers", "Group", delegate { PlatePanel.ToggleGroup(); Refresh(); }, "Group the images, text and work material so they move together (click again to ungroup)");
			Tool("lines", "Line spacing", delegate { ShowDesignTab("spacing"); }, "Preview the engraving as scan lines");

			RailLine("LASER");
			btnFocus = Tool("focus", "Focus beam", delegate { ShowTab(false); LaserExtras.ToggleFocus(); Refresh(); }, "Turn a weak beam on or off so you can see where the laser will burn. Its power is on the Machine tab.");
			btnTrace = Tool("trace", "Trace edge", delegate { LaserExtras.TraceMaterial(); }, "Move the weak beam around the edge of your material");
			Tool("home", "Recall area", delegate { LaserExtras.RecallSavedArea(); }, "After a restart: put the head on the bottom-left corner and restore the saved work area");
		}

		// ------------------------------------------------------------------ center: canvas
		private static void BuildCenter()
		{
			center = new Panel(); center.Dock = DockStyle.Fill; center.Tag = "window";
			centerHead = new Panel(); centerHead.Dock = DockStyle.Top; centerHead.Height = 56; centerHead.Tag = "window";
			btnPlate = IB("grid", "Plate", 120, 42, false, delegate { if (!PlatePanel.IsOn) PlatePanel.Toggle(); }, "Place and move your design on the plate"); btnPlate.Location = new Point(12, 7);
			btn3d = IB("cube", "2D View", 150, 42, false, delegate { if (PlatePanel.IsOn) PlatePanel.Toggle(); }, "See the toolpath the laser will follow"); btn3d.Location = new Point(140, 7);
			btnReset = IB("zoom", "Fit to screen", 160, 42, false, delegate { PlatePanel.ResetZoom(); }, "Zoom back out so the whole plate is visible (scroll wheel zooms)"); btnReset.Location = new Point(310, 7);
			centerHead.Controls.AddRange(new Control[] { btnPlate, btn3d, btnReset });
			centerBody = new Panel(); centerBody.Dock = DockStyle.Fill; centerBody.Tag = "canvas";
			center.Controls.Add(centerBody); center.Controls.Add(centerHead);
			preview.Parent.Controls.Remove(preview);
			Control plate = PlatePanel.Instance; plate.Parent.Controls.Remove(plate);
			preview.Dock = DockStyle.Fill; plate.Dock = DockStyle.Fill;
			centerBody.Controls.Add(preview); centerBody.Controls.Add(plate);
			plate.BringToFront();
		}

		// ------------------------------------------------------------------ right: layers + settings
		private static void BuildRight()
		{
			right = new Panel(); right.Dock = DockStyle.Right; right.Width = 344;

			lblLayers = new Label(); lblLayers.Text = "LAYERS"; lblLayers.Tag = "h"; lblLayers.Dock = DockStyle.Top; lblLayers.Height = 34; lblLayers.TextAlign = ContentAlignment.BottomLeft; lblLayers.Padding = new Padding(12, 0, 0, 4);
			objects = new ListBox(); objects.Dock = DockStyle.Top; objects.Height = 184; objects.DrawMode = DrawMode.OwnerDrawFixed; objects.ItemHeight = 58; objects.IntegralHeight = false;
			objects.DrawItem += DrawObject; objects.MouseDown += ObjectsMouse;
			rightTabs = new Panel(); rightTabs.Dock = DockStyle.Top; rightTabs.Height = 58;
			tabDesign = IB("pen", "Design", 158, 44, false, delegate { ShowTab(true); RestoreSection(); }, "Size, position, rotation and job options"); tabDesign.Location = new Point(10, 8);
			tabMachine = IB("gear", "Machine", 158, 44, false, delegate { ShowTab(false); }, "Focus beam, power, work area and gamepad"); tabMachine.Location = new Point(176, 8);
			rightTabs.Controls.AddRange(new Control[] { tabDesign, tabMachine });
			rightBody = new Panel(); rightBody.Dock = DockStyle.Fill; rightBody.Padding = new Padding(6, 0, 0, 0);

			right.Controls.Add(rightBody); right.Controls.Add(rightTabs); right.Controls.Add(objects); right.Controls.Add(lblLayers);

			side = PlatePanel.DetachSide();
			machine = LaserExtras.BuildMachinePanel();
			if (side != null) { side.Dock = DockStyle.Fill; rightBody.Controls.Add(side); }
			if (machine != null) { machine.Dock = DockStyle.Fill; machine.Visible = false; rightBody.Controls.Add(machine); }
		}

		// back to the normal settings for whatever is selected (undoes a single-section view such as Line spacing)
		private static void RestoreSection()
		{
			string k = PlatePanel.SelectedKind;
			PlatePanel.ShowSection(k == "material" ? "material" : (PlatePanel.HasDesign ? "design" : "intro"));
		}

		private static void ShowTab(bool design)
		{
			designTab = design;
			if (side != null) side.Visible = design;
			if (machine != null) { machine.Visible = !design; if (!design) { Panel mp = machine as Panel; if (mp != null) mp.AutoScrollPosition = new Point(0, 0); } }
			if (tabDesign != null) { tabDesign.Active = design; tabMachine.Active = !design; tabDesign.Invalidate(); tabMachine.Invalidate(); }
		}

		private static void DrawObject(object sender, DrawItemEventArgs e)
		{
			if (e.Index < 0 || e.Index >= kinds.Count) return;
			string kind = kinds[e.Index]; int di = -1;
			if (kind.StartsWith("design:")) { int.TryParse(kind.Substring(7), out di); kind = "design"; }
			bool sel = kind == "design" ? (PlatePanel.SelectedKind == "design" && PlatePanel.ActiveIndex == di) : (PlatePanel.SelectedKind == kind || (kind == "plate" && PlatePanel.SelectedKind == ""));
			Rectangle r = e.Bounds; r.Inflate(-6, -3);
			using (Brush bg = new SolidBrush(sel ? Theme.Card : Theme.Panel)) e.Graphics.FillRectangle(bg, r);
			if (sel) using (Brush ac = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(ac, r.X, r.Y, 4, r.Height);
			string title, sub, icon;
			if (kind == "plate") { title = "Plate"; sub = WorkArea.HasSaved ? "Work area calibrated" : "Work area not calibrated yet"; icon = "grid"; }
			else if (kind == "design") { title = PlatePanel.ItemName(di); sub = PlatePanel.ItemSummary(di); icon = "image"; }
			else
			{
				title = "Work material"; icon = "board";
				PointF[] pts = WorkMaterial.MachinePoints();
				float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
				foreach (PointF p in pts) { x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X); y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y); }
				sub = pts.Length == 0 ? "" : string.Format(CultureInfo.InvariantCulture, "{0:0.#} x {1:0.#} mm", x1 - x0, y1 - y0);
			}
			UiIcons.Draw(e.Graphics, icon, new RectangleF(r.X + 14, r.Y + (r.Height - 28) / 2f, 28, 28), sel ? Theme.Accent : Theme.Text, 1.9f);
			Rectangle tr = new Rectangle(r.X + 52, r.Y + 6, r.Width - (kind == "plate" ? 62 : 104), 22);
			TextRenderer.DrawText(e.Graphics, title, Theme.Big, tr, Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
			TextRenderer.DrawText(e.Graphics, sub, Theme.Small, new Rectangle(tr.X, r.Y + 29, tr.Width, 18), Theme.Dim, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
			if (kind != "plate") UiIcons.Draw(e.Graphics, "trash", new RectangleF(r.Right - 42, r.Y + (r.Height - 26) / 2f, 26, 26), Theme.Danger, 1.9f);
		}

		private static void ObjectsMouse(object sender, MouseEventArgs e)
		{
			int i = objects.IndexFromPoint(e.Location);
			if (i < 0 || i >= kinds.Count) return;
			string k = kinds[i];
			if (k.StartsWith("design:"))
			{
				int di; int.TryParse(k.Substring(7), out di);
				PlatePanel.SelectKind("design"); PlatePanel.SelectItem(di); ShowTab(true); RestoreSection();
				if (e.X > objects.Width - 56) PlatePanel.DeleteSelected();
				if (!PlatePanel.IsOn) PlatePanel.Toggle();
				Refresh(); return;
			}
			PlatePanel.SelectKind(k == "plate" ? "" : k); ShowTab(true); RestoreSection();
			if (k != "plate" && e.X > objects.Width - 56) PlatePanel.DeleteSelected();
			if (!PlatePanel.IsOn) PlatePanel.Toggle();
			Refresh();
		}

		// ------------------------------------------------------------------ bottom drawer: classic controls
		private static void BuildDrawer()
		{
			drawer = new Panel(); drawer.Dock = DockStyle.Bottom; drawer.Height = 320; drawer.Visible = false;
			drawer.BackColor = ColorScheme.FormBackColor;
			conn.Parent.Controls.Remove(conn); jog.Parent.Controls.Remove(jog);
			conn.Dock = DockStyle.Fill; jog.Dock = DockStyle.Left;
			drawer.Controls.Add(conn); drawer.Controls.Add(jog);
		}

		// ------------------------------------------------------------------ theme + refresh
		private static void Restyle()
		{
			form.BackColor = Theme.Window; form.ForeColor = Theme.Text;
			foreach (Control c in new Control[] { topBar, rail, center, right }) { Theme.Style(c); if (c == rail || c == right) c.BackColor = Theme.Panel; }
			centerBody.BackColor = Theme.Canvas;
			progressFill.BackColor = Theme.Accent;
			if (status != null) { status.BackColor = Theme.Window; status.ForeColor = Theme.Text; }
			if (menu != null) Theme.Style(menu);
			ShowTab(designTab);
			if (machine != null) machine.Invalidate();
			signature = "";
			Refresh();
		}

		private static void Refresh()
		{
			if (!built && topBar == null) return;
			try
			{
				bool abort = core.CanAbortProgram, go = core.CanSendFile;
				if (abort) { btnGo.Set("stop", "Stop", "danger", false); btnGo.Enabled = true; }
				else { btnGo.Set("play", "Start engraving", "primary", false); btnGo.Enabled = go; }

				bool cn = core.IsConnected;
				btnConn.Set("plug", cn ? "Connected: " + core.MachineStatus : "Connect", "", cn);

				btnTheme.Set(Theme.Dark ? "sun" : "moon", Theme.Dark ? "Light" : "Dark", "", false);
				btnDrawer.Set("gear", drawer.Visible ? "Hide classic" : "Classic", "", drawer.Visible);

				int target = 0, done = 0;
				try { target = core.ProgramTarget; done = core.ProgramExecuted; } catch { }
				int w = (core.InProgram && target > 0) ? (int)((long)progress.Width * Math.Min(done, target) / target) : 0;
				if (progressFill.Width != w) progressFill.Width = w;

				btnGroup.Set("layers", PlatePanel.Grouped ? "Ungroup" : "Group", "", PlatePanel.Grouped);
				btnFocus.Set("focus", LaserExtras.FocusIsOn ? "Beam ON" : "Focus beam", "", LaserExtras.FocusIsOn);
				btnTrace.Enabled = WorkMaterial.Has;

				bool des = PlatePanel.HasDesign, mat = WorkMaterial.Has;
				string title = des ? PlatePanel.DesignTitle() : "New project";
				if (lblTitle.Text != title) lblTitle.Text = title;

				string sig = (des ? "d:" + PlatePanel.ItemCount + ":" + PlatePanel.ActiveIndex + ":" + PlatePanel.DesignTitle() + PlatePanel.DesignSummary() : "") + "|" + (mat ? "m:" + WorkMaterial.Count : "") + "|" + PlatePanel.SelectedKind + "|" + WorkArea.HasSaved;
				if (sig != signature)
				{
					signature = sig; kinds.Clear(); kinds.Add("plate"); if (des) for (int di = 0; di < Math.Max(1, PlatePanel.ItemCount); di++) kinds.Add("design:" + di); if (mat) kinds.Add("material");
					objects.BeginUpdate(); objects.Items.Clear(); foreach (string k in kinds) objects.Items.Add(k); objects.EndUpdate();
					objects.Invalidate();
				}
				string kindNow = PlatePanel.SelectedKind;
				if (kindNow != lastKind || des != lastHas)
				{
					lastKind = kindNow; lastHas = des;   // the settings column follows what is selected on the plate
					PlatePanel.ShowSection(kindNow == "material" ? "material" : (des ? "design" : "intro"));
				}
				bool on = PlatePanel.IsOn;
				if (btnPlate.Active != on || btn3d.Active == on) { btnPlate.Active = on; btn3d.Active = !on; btnPlate.Invalidate(); btn3d.Invalidate(); }
				btnReset.Visible = on;
			}
			catch { }
		}
	}

	// Draws the Machine tab (a classic ToolStrip) in the current theme: readable text, themed background and hover
	internal class ThemedStripRenderer : ToolStripProfessionalRenderer
	{
		private class Colors : ProfessionalColorTable
		{
			public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
			public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
			public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
			public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
			public override Color MenuItemSelected { get { return Theme.Hover; } }
			public override Color MenuItemBorder { get { return Theme.Border; } }
			public override Color MenuBorder { get { return Theme.Border; } }
			public override Color SeparatorDark { get { return Theme.Border; } }
			public override Color SeparatorLight { get { return Theme.Card; } }
		}

		public ThemedStripRenderer() : base(new Colors()) { RoundedEdges = false; }

		protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
		{
			using (Brush b = new SolidBrush(e.ToolStrip.IsDropDown ? Theme.Card : Theme.Panel)) e.Graphics.FillRectangle(b, e.AffectedBounds);
		}
		protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
		{
			if (e.ToolStrip.IsDropDown) using (Pen p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
		}
		protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
		{
			bool heading = e.Item is ToolStripLabel && e.Item.Font.Bold;
			e.TextColor = !e.Item.Enabled ? Theme.Dim : (heading ? Theme.Accent : Theme.Text);
			base.OnRenderItemText(e);
		}
		protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Theme.Text; base.OnRenderArrow(e); }
		protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
		{
			using (Pen p = new Pen(Theme.Border)) { int y = e.Item.Height / 2; e.Graphics.DrawLine(p, 6, y, e.Item.Width - 6, y); }
		}
		protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) { Hover(e); }
		protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) { Hover(e); }
		private static void Hover(ToolStripItemRenderEventArgs e)
		{
			if (!(e.Item.Selected || e.Item.Pressed || (e.Item is ToolStripButton && ((ToolStripButton)e.Item).Checked))) return;
			Rectangle r = new Rectangle(1, 1, e.Item.Width - 3, e.Item.Height - 3);
			using (Brush b = new SolidBrush(Theme.Hover)) e.Graphics.FillRectangle(b, r);
			using (Pen p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, r);
		}
	}
}
