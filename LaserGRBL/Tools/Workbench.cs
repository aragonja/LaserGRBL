using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace LaserGRBL
{
	// Orca-slicer / Cricut-style shell: top action bar, object list on the left, canvas in the middle,
	// settings on the right. The classic LaserGRBL controls (jog, console, speed/power bars) live in a bottom drawer.
	internal static class Workbench
	{
		private static Form form;
		private static GrblCore core;
		private static Panel topBar, progress, progressFill, left, center, centerHead, centerBody, right, rightBody, rightTabs, drawer;
		private static Control split, status, menu, conn, jog, preview;
		private static Button btnMenu, btnOpen, btnText, btnGo, btnConn, btnTheme, btnDrawer;
		private static Button btnPlate, btn3d, btnReset, tabDesign, tabMachine;
		private static Button btnFocus, btnTrace, btnRecall;
		private static ListBox objects;
		private static Panel side;
		private static ToolStrip machine;
		private static System.Windows.Forms.Timer tick;
		private static string signature = "";
		private static List<string> kinds = new List<string>();
		private static bool lastAbort, lastGo = true, lastConnected, built;

		internal static void Attach(Form f, GrblCore c)
		{
			try
			{
				form = f; core = c;
				split = Find("splitContainer1"); status = Find("StatusBar"); menu = Find("MMn");
				conn = Find("ConnectionForm"); jog = Find("JogForm"); preview = Find("PreviewForm");
				if (split == null || conn == null || jog == null || preview == null || PlatePanel.Instance == null) return;   // anything missing: keep the classic window

				form.SuspendLayout();
				BuildTop(); BuildLeft(); BuildCenter(); BuildRight(); BuildDrawer();

				split.Visible = false;
				if (menu != null) menu.Visible = false;
				form.Controls.AddRange(new Control[] { topBar, drawer, left, right, center });
				List<Control> order = new List<Control>();   // front -> back (Fill must be first, the outermost docks last)
				order.Add(center); order.Add(right); order.Add(left); order.Add(drawer);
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
				PlatePanel.StateChanged += delegate { SyncSeg(); };
				Refresh();
			}
			catch (Exception ex)
			{
				try { MessageBox.Show("The new layout could not be built, the classic window is used.\r\n" + ex.Message, "Layout"); } catch { }
				try { if (split != null) split.Visible = true; if (menu != null) menu.Visible = true; if (topBar != null) topBar.Visible = false; if (left != null) left.Visible = false; if (right != null) right.Visible = false; if (center != null) center.Visible = false; if (drawer != null) drawer.Visible = false; } catch { }
			}
		}

		private static Control Find(string name)
		{
			Control[] r = form.Controls.Find(name, true);
			return r.Length > 0 ? r[0] : null;
		}

		private static Button Btn(string text, string tag, int w, EventHandler click)
		{
			Button b = new Button(); b.Text = text; b.Tag = tag; b.Size = new Size(w, 32); b.Margin = new Padding(0, 0, 6, 0);
			b.TextAlign = ContentAlignment.MiddleCenter; if (click != null) b.Click += click; return b;
		}

		// ------------------------------------------------------------------ top bar
		private static void BuildTop()
		{
			topBar = new Panel(); topBar.Dock = DockStyle.Top; topBar.Height = 54; topBar.Tag = "window";
			progress = new Panel(); progress.Dock = DockStyle.Bottom; progress.Height = 3; progress.Tag = "line";
			progressFill = new Panel(); progressFill.Dock = DockStyle.Left; progressFill.Width = 0; progressFill.Tag = "canvas"; progress.Controls.Add(progressFill);
			topBar.Controls.Add(progress);

			FlowLayoutPanel l = new FlowLayoutPanel(); l.Dock = DockStyle.Left; l.AutoSize = true; l.WrapContents = false; l.Padding = new Padding(10, 11, 0, 0); l.Tag = "window";
			btnMenu = Btn("☰", "flat", 36, delegate { if (menu != null) menu.Visible = !menu.Visible; });
			btnOpen = Btn("Open image / file", null, 130, delegate { core.OpenFile(); });
			btnText = Btn("Add text", null, 84, delegate { TextForm.Open(form, core); });
			l.Controls.AddRange(new Control[] { btnMenu, btnOpen, btnText });

			FlowLayoutPanel r = new FlowLayoutPanel(); r.Dock = DockStyle.Right; r.AutoSize = true; r.WrapContents = false; r.FlowDirection = FlowDirection.RightToLeft; r.Padding = new Padding(0, 11, 10, 0); r.Tag = "window";
			btnGo = Btn("▶  Start engraving", "primary", 170, delegate { OnGo(); });
			btnConn = Btn("○ Connect", null, 150, delegate { OnConnect(); });
			btnTheme = Btn("", "flat", 84, delegate { Theme.Toggle(); });
			btnDrawer = Btn("Classic controls", null, 120, delegate { drawer.Visible = !drawer.Visible; Refresh(); });
			r.Controls.AddRange(new Control[] { btnGo, btnConn, btnDrawer, btnTheme });

			topBar.Controls.Add(l); topBar.Controls.Add(r);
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

		// ------------------------------------------------------------------ left: object list
		private static void BuildLeft()
		{
			left = new Panel(); left.Dock = DockStyle.Left; left.Width = 260; left.Padding = new Padding(12, 12, 12, 12);

			Label h = new Label(); h.Text = "OBJECTS"; h.Tag = "h"; h.Dock = DockStyle.Top; h.Height = 24;

			objects = new ListBox(); objects.Dock = DockStyle.Top; objects.Height = 170; objects.DrawMode = DrawMode.OwnerDrawFixed; objects.ItemHeight = 46; objects.IntegralHeight = false;
			objects.DrawItem += DrawObject; objects.MouseDown += ObjectsMouse;

			FlowLayoutPanel add = new FlowLayoutPanel(); add.Dock = DockStyle.Top; add.Height = 44; add.WrapContents = true; add.Padding = new Padding(0, 10, 0, 0);
			Button bi = Btn("+ Image", null, 76, delegate { core.OpenFile(); });
			Button bt = Btn("+ Text", null, 70, delegate { TextForm.Open(form, core); });
			Button bm = Btn("+ Material ▾", null, 94, null);
			ContextMenuStrip mm = new ContextMenuStrip();
			mm.Items.Add("Rectangle...", null, delegate { PlatePanel.MaterialRectangle(); });
			mm.Items.Add("Outline with the laser head", null, delegate { PlatePanel.MaterialOutline(); });
			bm.Click += delegate { mm.Show(bm, new Point(0, bm.Height)); };
			add.Controls.AddRange(new Control[] { bi, bt, bm });

			Label h2 = new Label(); h2.Text = "WORKSPACE"; h2.Tag = "h"; h2.Dock = DockStyle.Top; h2.Height = 30; h2.TextAlign = ContentAlignment.BottomLeft;
			FlowLayoutPanel ws = new FlowLayoutPanel(); ws.Dock = DockStyle.Top; ws.Height = 44; ws.Padding = new Padding(0, 6, 0, 0);
			ws.Controls.Add(Btn("Save...", null, 76, delegate { PlatePanel.SaveWorkspace(); }));
			ws.Controls.Add(Btn("Open...", null, 76, delegate { PlatePanel.OpenWorkspace(); }));

			Label h3 = new Label(); h3.Text = "QUICK"; h3.Tag = "h"; h3.Dock = DockStyle.Top; h3.Height = 30; h3.TextAlign = ContentAlignment.BottomLeft;
			FlowLayoutPanel q = new FlowLayoutPanel(); q.Dock = DockStyle.Top; q.Height = 96; q.Padding = new Padding(0, 6, 0, 0);
			btnFocus = Btn("Focus beam: off", null, 232, delegate { LaserExtras.ToggleFocus(); Refresh(); });
			btnTrace = Btn("Trace material outline", null, 232, delegate { LaserExtras.TraceMaterial(); });
			btnRecall = Btn("Recall work area", null, 232, delegate { LaserExtras.RecallSavedArea(); });
			btnRecall.Margin = new Padding(0, 0, 6, 0);
			q.Controls.AddRange(new Control[] { btnFocus, btnTrace });
			Panel q2 = new Panel(); q2.Dock = DockStyle.Top; q2.Height = 40; btnRecall.Location = new Point(0, 4); q2.Controls.Add(btnRecall);

			// Dock.Top: last added is the topmost, so add in reverse
			left.Controls.Add(q2); left.Controls.Add(q); left.Controls.Add(h3); left.Controls.Add(ws); left.Controls.Add(h2); left.Controls.Add(add); left.Controls.Add(objects); left.Controls.Add(h);
		}

		private static void DrawObject(object sender, DrawItemEventArgs e)
		{
			if (e.Index < 0 || e.Index >= kinds.Count) return;
			string kind = kinds[e.Index]; bool sel = PlatePanel.SelectedKind == kind || (kind == "plate" && PlatePanel.SelectedKind == "");
			Rectangle r = e.Bounds; r.Inflate(-2, -2);
			using (Brush bg = new SolidBrush(sel ? Theme.Card : Theme.Panel)) e.Graphics.FillRectangle(bg, r);
			if (sel) using (Brush ac = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(ac, r.X, r.Y, 3, r.Height);
			string title, sub;
			if (kind == "plate") { title = "Plate"; sub = WorkArea.HasSaved ? "Calibrated work area" : "Not calibrated yet"; }
			else if (kind == "design") { title = PlatePanel.DesignTitle(); sub = PlatePanel.DesignSummary(); }
			else
			{
				title = "Work material";
				PointF[] pts = WorkMaterial.MachinePoints();
				float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
				foreach (PointF p in pts) { x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X); y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y); }
				sub = pts.Length == 0 ? "" : string.Format(CultureInfo.InvariantCulture, "{0} points, {1:0.#} x {2:0.#} mm", pts.Length, x1 - x0, y1 - y0);
			}
			using (Brush tb = new SolidBrush(Theme.Text)) e.Graphics.DrawString(title, Theme.Bold, tb, r.X + 12, r.Y + 5);
			using (Brush db = new SolidBrush(Theme.Dim)) e.Graphics.DrawString(sub, Theme.Small, db, r.X + 12, r.Y + 24);
			if (kind != "plate") using (Brush db = new SolidBrush(Theme.Dim)) e.Graphics.DrawString("✕", Theme.UI, db, r.Right - 24, r.Y + 12);
		}

		private static void ObjectsMouse(object sender, MouseEventArgs e)
		{
			int i = objects.IndexFromPoint(e.Location);
			if (i < 0 || i >= kinds.Count) return;
			string k = kinds[i];
			PlatePanel.SelectKind(k == "plate" ? "" : k);
			if (k != "plate" && e.X > objects.Width - 36) PlatePanel.DeleteSelected();
			if (!PlatePanel.IsOn) PlatePanel.Toggle();
			Refresh();
		}

		// ------------------------------------------------------------------ center: canvas
		private static void BuildCenter()
		{
			center = new Panel(); center.Dock = DockStyle.Fill; center.Tag = "window";
			centerHead = new Panel(); centerHead.Dock = DockStyle.Top; centerHead.Height = 44; centerHead.Tag = "window";
			btnPlate = Btn("Plate", null, 90, delegate { if (!PlatePanel.IsOn) PlatePanel.Toggle(); }); btnPlate.Location = new Point(12, 6);
			btn3d = Btn("3D preview", null, 100, delegate { if (PlatePanel.IsOn) PlatePanel.Toggle(); }); btn3d.Location = new Point(102, 6);
			btnReset = Btn("Reset zoom", "flat", 100, delegate { PlatePanel.ResetZoom(); }); btnReset.Location = new Point(220, 6);
			centerHead.Controls.AddRange(new Control[] { btnPlate, btn3d, btnReset });
			centerBody = new Panel(); centerBody.Dock = DockStyle.Fill; centerBody.Tag = "canvas";
			center.Controls.Add(centerBody); center.Controls.Add(centerHead);
			preview.Parent.Controls.Remove(preview);
			Control plate = PlatePanel.Instance; plate.Parent.Controls.Remove(plate);
			preview.Dock = DockStyle.Fill; plate.Dock = DockStyle.Fill;
			centerBody.Controls.Add(preview); centerBody.Controls.Add(plate);
			plate.BringToFront();
		}

		private static void SyncSeg()
		{
			if (btnPlate == null) return;
			bool on = PlatePanel.IsOn;
			Mark(btnPlate, on); Mark(btn3d, !on); btnReset.Visible = on;
		}

		private static void Mark(Button b, bool active)
		{
			b.BackColor = active ? Theme.Accent : Theme.Card; b.ForeColor = active ? Theme.AccentText : Theme.Text;
			b.FlatAppearance.BorderColor = active ? Theme.Accent : Theme.Border;
		}

		// ------------------------------------------------------------------ right: settings
		private static void BuildRight()
		{
			right = new Panel(); right.Dock = DockStyle.Right; right.Width = 322;
			rightTabs = new Panel(); rightTabs.Dock = DockStyle.Top; rightTabs.Height = 44;
			tabDesign = Btn("Design", null, 150, delegate { ShowTab(true); }); tabDesign.Location = new Point(10, 6);
			tabMachine = Btn("Machine", null, 150, delegate { ShowTab(false); }); tabMachine.Location = new Point(164, 6);
			rightTabs.Controls.AddRange(new Control[] { tabDesign, tabMachine });
			rightBody = new Panel(); rightBody.Dock = DockStyle.Fill; rightBody.Padding = new Padding(6, 0, 0, 0);
			right.Controls.Add(rightBody); right.Controls.Add(rightTabs);

			side = PlatePanel.DetachSide();
			machine = LaserExtras.ReleaseBar();
			if (side != null) { side.Dock = DockStyle.Fill; rightBody.Controls.Add(side); }
			if (machine != null) { machine.Dock = DockStyle.Fill; machine.Visible = false; rightBody.Controls.Add(machine); }
		}

		private static bool designTab = true;
		private static void ShowTab(bool design)
		{
			designTab = design;
			if (side != null) side.Visible = design;
			if (machine != null) machine.Visible = !design;
			Mark(tabDesign, design); Mark(tabMachine, !design);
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
			foreach (Control c in new Control[] { topBar, left, center, right })
			{
				Panel p = c as Panel; Theme.Style(c);
				if (c == left || c == right) c.BackColor = Theme.Panel;
			}
			centerBody.BackColor = Theme.Canvas;
			progressFill.BackColor = Theme.Accent;
			if (status != null) { status.BackColor = Theme.Window; status.ForeColor = Theme.Text; }
			if (menu != null) { Theme.Style(menu); }
			btnTheme.Text = Theme.Dark ? "☀ Light" : "☾ Dark";
			ShowTab(designTab); SyncSeg();
			lastGo = !lastGo; lastAbort = !lastAbort; lastConnected = !lastConnected;
			signature = "";
			Refresh();
		}

		private static void SetTag(Button b, string tag) { b.Tag = tag; Theme.Style(b); }

		private static void Refresh()
		{
			if (!built && topBar == null) return;
			try
			{
				bool abort = core.CanAbortProgram, go = core.CanSendFile;
				if (abort != lastAbort || go != lastGo)
				{
					lastAbort = abort; lastGo = go;
					if (abort) { btnGo.Text = "■  Stop"; SetTag(btnGo, "danger"); btnGo.Enabled = true; }
					else { btnGo.Text = "▶  Start engraving"; SetTag(btnGo, "primary"); btnGo.Enabled = go; }
				}
				bool cn = core.IsConnected;
				btnConn.Text = cn ? "● " + core.MachineStatus : "○ Connect";
				btnConn.ForeColor = cn ? Theme.Accent : Theme.Text;
				lastConnected = cn;

				int target = 0, done = 0;
				try { target = core.ProgramTarget; done = core.ProgramExecuted; } catch { }
				int w = (core.InProgram && target > 0) ? (int)((long)progress.Width * Math.Min(done, target) / target) : 0;
				if (progressFill.Width != w) progressFill.Width = w;

				btnFocus.Text = LaserExtras.FocusIsOn ? "Focus beam: ON" : "Focus beam: off";
				btnTrace.Enabled = WorkMaterial.Has;

				// object list
				bool des = PlatePanel.HasDesign, mat = WorkMaterial.Has;
				string sig = (des ? "d:" + PlatePanel.DesignTitle() + PlatePanel.DesignSummary() : "") + "|" + (mat ? "m:" + WorkMaterial.Count : "") + "|" + PlatePanel.SelectedKind + "|" + WorkArea.HasSaved;
				if (sig != signature)
				{
					signature = sig; kinds.Clear(); kinds.Add("plate"); if (des) kinds.Add("design"); if (mat) kinds.Add("material");
					objects.BeginUpdate(); objects.Items.Clear(); foreach (string k in kinds) objects.Items.Add(k); objects.EndUpdate();
					objects.Invalidate();
				}
				btnDrawer.Text = drawer.Visible ? "Hide classic" : "Classic controls";
				SyncSeg(); Mark(tabDesign, designTab); Mark(tabMachine, !designTab);
			}
			catch { }
		}
	}
}
