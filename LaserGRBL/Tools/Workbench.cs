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
		private static TileButton btnMenu, btnGo, btnConn, btnTheme, btnDrawer;
		private static TileButton btnPlate, btn3d, btnReset, tabDesign, tabMachine;
		private static TileButton btnFocus, btnTrace;
		private static Label lblTitle, lblLayers;
		private static ListBox objects;
		private static Panel side;
		private static ToolStrip machine;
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

				tick = new System.Windows.Forms.Timer(); tick.Interval = 300; tick.Tick += delegate { Refresh(); }; tick.Start();
				form.KeyPreview = true;
				form.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.F10 && menu != null) { menu.Visible = !menu.Visible; e.Handled = true; } };
				PlatePanel.StateChanged += delegate { Refresh(); };
				Refresh();
			}
			catch (Exception ex)
			{
				try { MessageBox.Show("The new layout could not be built, the classic window is used.\r\n" + ex.Message, "Layout"); } catch { }
				try { if (split != null) split.Visible = true; if (menu != null) menu.Visible = true; if (topBar != null) topBar.Visible = false; if (rail != null) rail.Visible = false; if (right != null) right.Visible = false; if (center != null) center.Visible = false; if (drawer != null) drawer.Visible = false; } catch { }
			}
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
			lblTitle = new Label(); lblTitle.Tag = "title"; lblTitle.AutoSize = false; lblTitle.Location = new Point(74, 10); lblTitle.Size = new Size(420, 46); lblTitle.TextAlign = ContentAlignment.MiddleLeft;
			topBar.Controls.Add(btnMenu); topBar.Controls.Add(lblTitle);

			FlowLayoutPanel r = new FlowLayoutPanel(); r.Dock = DockStyle.Right; r.AutoSize = true; r.WrapContents = false; r.FlowDirection = FlowDirection.RightToLeft; r.Padding = new Padding(0, 10, 12, 0); r.Tag = "window";
			btnGo = IB("play", "Start engraving", 220, 46, false, delegate { OnGo(); }, "Send the design to the laser and start engraving");
			btnConn = IB("plug", "Connect", 170, 46, false, delegate { OnConnect(); }, "Connect to or disconnect from the laser");
			btnDrawer = IB("gear", "Classic controls", 180, 46, false, delegate { drawer.Visible = !drawer.Visible; Refresh(); }, "Jog arrows, console, speed and power bars");
			btnTheme = IB("sun", "Light", 120, 46, false, delegate { Theme.Toggle(); }, "Switch between the dark and the light look");
			r.Controls.AddRange(new Control[] { btnGo, btnConn, btnDrawer, btnTheme });
			topBar.Controls.Add(r);
		}

		private static void OnGo()
		{
			try
			{
				if (core.CanAbortProgram) { if (MessageBox.Show(form, "Stop the job?", "Stop", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) core.AbortProgram(); }
				else if (core.CanSendFile) core.RunProgram(form);
			}
			catch (Exception ex) { MessageBox.Show(form, ex.Message, "Engraving"); }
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
			Tool("image", "Image", delegate { core.OpenFile(); }, "Open a picture or a laser file and place it on the plate");
			Tool("text", "Text", delegate { TextForm.Open(form, core); }, "Add text with a font of your choice");
			TileButton bm = Tool("board", "Material", null, "Draw the piece of wood or material you are engraving on");
			ContextMenuStrip mm = new ContextMenuStrip(); mm.Font = new Font("Segoe UI", 11f);
			mm.Items.Add("Rectangle (type the size)...", null, delegate { PlatePanel.MaterialRectangle(); });
			mm.Items.Add("Outline it with the laser head", null, delegate { PlatePanel.MaterialOutline(); });
			bm.Click += delegate { mm.Show(bm, new Point(bm.Width, 0)); };

			RailLine("PROJECT");
			Tool("save", "Save", delegate { PlatePanel.SaveWorkspace(); }, "Save everything on the plate as a workspace file");
			Tool("folder", "Open", delegate { PlatePanel.OpenWorkspace(); }, "Open a saved workspace");

			RailLine("LASER");
			btnFocus = Tool("focus", "Focus beam", delegate { LaserExtras.ToggleFocus(); Refresh(); }, "Turn on a weak beam so you can see where the laser will burn");
			btnTrace = Tool("trace", "Trace edge", delegate { LaserExtras.TraceMaterial(); }, "Move the weak beam around the edge of your material");
			Tool("home", "Recall area", delegate { LaserExtras.RecallSavedArea(); }, "After a restart: put the head on the bottom-left corner and restore the saved work area");
		}

		// ------------------------------------------------------------------ center: canvas
		private static void BuildCenter()
		{
			center = new Panel(); center.Dock = DockStyle.Fill; center.Tag = "window";
			centerHead = new Panel(); centerHead.Dock = DockStyle.Top; centerHead.Height = 56; centerHead.Tag = "window";
			btnPlate = IB("grid", "Plate", 120, 42, false, delegate { if (!PlatePanel.IsOn) PlatePanel.Toggle(); }, "Place and move your design on the plate"); btnPlate.Location = new Point(12, 7);
			btn3d = IB("cube", "3D preview", 150, 42, false, delegate { if (PlatePanel.IsOn) PlatePanel.Toggle(); }, "See the toolpath in 3D"); btn3d.Location = new Point(140, 7);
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
			tabDesign = IB("pen", "Design", 158, 44, false, delegate { ShowTab(true); }, "Size, position, rotation and job options"); tabDesign.Location = new Point(10, 8);
			tabMachine = IB("gear", "Machine", 158, 44, false, delegate { ShowTab(false); }, "Focus beam, power, work area and gamepad"); tabMachine.Location = new Point(176, 8);
			rightTabs.Controls.AddRange(new Control[] { tabDesign, tabMachine });
			rightBody = new Panel(); rightBody.Dock = DockStyle.Fill; rightBody.Padding = new Padding(6, 0, 0, 0);

			right.Controls.Add(rightBody); right.Controls.Add(rightTabs); right.Controls.Add(objects); right.Controls.Add(lblLayers);

			side = PlatePanel.DetachSide();
			machine = LaserExtras.ReleaseBar();
			if (side != null) { side.Dock = DockStyle.Fill; rightBody.Controls.Add(side); }
			if (machine != null) { machine.Dock = DockStyle.Fill; machine.Visible = false; rightBody.Controls.Add(machine); }
		}

		private static void ShowTab(bool design)
		{
			designTab = design;
			if (side != null) side.Visible = design;
			if (machine != null) machine.Visible = !design;
			if (tabDesign != null) { tabDesign.Active = design; tabMachine.Active = !design; tabDesign.Invalidate(); tabMachine.Invalidate(); }
		}

		private static void DrawObject(object sender, DrawItemEventArgs e)
		{
			if (e.Index < 0 || e.Index >= kinds.Count) return;
			string kind = kinds[e.Index]; bool sel = PlatePanel.SelectedKind == kind || (kind == "plate" && PlatePanel.SelectedKind == "");
			Rectangle r = e.Bounds; r.Inflate(-6, -3);
			using (Brush bg = new SolidBrush(sel ? Theme.Card : Theme.Panel)) e.Graphics.FillRectangle(bg, r);
			if (sel) using (Brush ac = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(ac, r.X, r.Y, 4, r.Height);
			string title, sub, icon;
			if (kind == "plate") { title = "Plate"; sub = WorkArea.HasSaved ? "Work area calibrated" : "Work area not calibrated yet"; icon = "grid"; }
			else if (kind == "design") { title = PlatePanel.DesignTitle(); sub = PlatePanel.DesignSummary(); icon = "image"; }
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
			PlatePanel.SelectKind(k == "plate" ? "" : k);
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
				btnDrawer.Set("gear", drawer.Visible ? "Hide classic" : "Classic controls", "", drawer.Visible);

				int target = 0, done = 0;
				try { target = core.ProgramTarget; done = core.ProgramExecuted; } catch { }
				int w = (core.InProgram && target > 0) ? (int)((long)progress.Width * Math.Min(done, target) / target) : 0;
				if (progressFill.Width != w) progressFill.Width = w;

				btnFocus.Active = LaserExtras.FocusIsOn; btnFocus.Invalidate();
				btnTrace.Enabled = WorkMaterial.Has;

				bool des = PlatePanel.HasDesign, mat = WorkMaterial.Has;
				string title = des ? PlatePanel.DesignTitle() : "New project";
				if (lblTitle.Text != title) lblTitle.Text = title;

				string sig = (des ? "d:" + PlatePanel.DesignTitle() + PlatePanel.DesignSummary() : "") + "|" + (mat ? "m:" + WorkMaterial.Count : "") + "|" + PlatePanel.SelectedKind + "|" + WorkArea.HasSaved;
				if (sig != signature)
				{
					signature = sig; kinds.Clear(); kinds.Add("plate"); if (des) kinds.Add("design"); if (mat) kinds.Add("material");
					objects.BeginUpdate(); objects.Items.Clear(); foreach (string k in kinds) objects.Items.Add(k); objects.EndUpdate();
					objects.Invalidate();
				}
				bool on = PlatePanel.IsOn;
				if (btnPlate.Active != on || btn3d.Active == on) { btnPlate.Active = on; btn3d.Active = !on; btnPlate.Invalidate(); btn3d.Invalidate(); }
				btnReset.Visible = on;
			}
			catch { }
		}
	}
}
